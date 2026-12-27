using Microsoft.AspNetCore.Mvc.Routing;
using System.Security.Claims;
using System.Text;
using DataGateMonitor.Configurations;
using DataGateMonitor.Controllers;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;
using S = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.IngestStatuses;

namespace DataGateMonitor.Tests.ClientDiagnostics;

public class ClientDiagnosticsControllerTests
{
    private sealed class Harness
    {
        public Mock<IClientDiagnosticsIngestService> Ingest { get; } = new();
        public ClientDiagnosticsOptions Options { get; }
        public ClientDiagnosticsController Controller { get; }
        public DefaultHttpContext Http { get; } = new();

        public Harness(Action<ClientDiagnosticsOptions>? configure = null, IClientDiagnosticsRateLimiter? limiter = null)
        {
            Options = ClientDiagnosticsTestData.Options(configure);
            var settings = Settings(Options);
            Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<JToken> r, ClientDiagnosticsIngestContext _, CancellationToken _) =>
                    new ClientDiagnosticBatchResponse
                    {
                        Accepted = r.Count,
                        Results = r.Select(_ => new ClientDiagnosticIngestResponse { Status = S.Accepted }).ToList()
                    });
            Controller = new ClientDiagnosticsController(Ingest.Object, new ClientDiagnosticsPolicyService(settings), settings,
                limiter ?? new ClientDiagnosticsRateLimiter(new MemoryCache(new MemoryCacheOptions())),
                Mock.Of<IClientDiagnosticsMetrics>(), NullLogger<ClientDiagnosticsController>.Instance);
            Http.Request.Scheme = "https";
            Http.Request.ContentType = "application/json";
            Controller.ControllerContext = new ControllerContext { HttpContext = Http };
        }

        public Harness Body(string json)
        {
            Http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return this;
        }

        public Harness Body(JToken token) => Body(token.ToString());

        public Harness Auth(int? userId, string role = "VpnUser")
        {
            var claims = new List<Claim> { new(ClaimTypes.Role, role) };
            if (userId is { } id) claims.Add(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
            Http.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer", ClaimTypes.Name, ClaimTypes.Role));
            return this;
        }
    }

    private static T Value<T>(IActionResult r, int expectedStatus) where T : class
    {
        var o = Assert.IsAssignableFrom<ObjectResult>(r);
        Assert.Equal(expectedStatus, o.StatusCode ?? 200);
        return Assert.IsType<T>(o.Value);
    }

    // ---- single ingest ----

    [Fact]
    public async Task Ingest_Valid_Returns200Accepted()
    {
        var h = new Harness().Body(Report());
        var res = Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 200);
        Assert.Equal(S.Accepted, res.Status);
    }

    [Fact]
    public async Task Ingest_Duplicate_Returns200()
    {
        var h = new Harness().Body(Report());
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse { Duplicates = 1, Results = [new() { Status = S.Duplicate }] });
        Assert.Equal(S.Duplicate, Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 200).Status);
    }

    [Fact]
    public async Task Ingest_Disabled_Returns200Disabled_WithoutTouchingBodyOrStorage()
    {
        var h = new Harness(o => o.Enabled = false);
        var res = Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 200);
        Assert.Equal(S.Disabled, res.Status);
        h.Ingest.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Ingest_InvalidJson_Returns400()
    {
        var res = await new Harness().Body("{not json").Controller.Ingest(default);
        Value<ClientDiagnosticIngestResponse>(res, 400);
    }

    [Fact]
    public async Task Ingest_EmptyBody_Returns400()
    {
        Value<ClientDiagnosticIngestResponse>(await new Harness().Body("").Controller.Ingest(default), 400);
    }

    private sealed class ThrowingStream(Exception ex) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw ex;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => throw ex;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Ingest_BodyReadFailure_Returns400_NotUnhandled()
    {
        var h = new Harness();
        h.Http.Request.Body = new ThrowingStream(new IOException("client aborted"));
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 400);

        h = new Harness();
        h.Http.Request.Body = new ThrowingStream(new Microsoft.AspNetCore.Http.BadHttpRequestException("bad framing"));
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Batch(default), 400);
    }

    [Fact]
    public async Task Ingest_TooDeeplyNestedJson_Returns400()
    {
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 30)) + "1" + new string('}', 30);
        Value<ClientDiagnosticIngestResponse>(await new Harness().Body(deep).Controller.Ingest(default), 400);
    }

    [Fact]
    public async Task Ingest_OversizedBody_Returns413()
    {
        var h = new Harness(o => o.MaxRequestBytes = 2048).Body(new string(' ', 5000) + "{}");
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 413);
    }

    [Fact]
    public async Task Ingest_OversizedContentLength_Returns413_BeforeReading()
    {
        var h = new Harness(o => o.MaxRequestBytes = 2048).Body("{}");
        h.Http.Request.ContentLength = 10_000_000;
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 413);
    }

    [Fact]
    public async Task Ingest_RejectedReport_Returns400_WithCode_AndTooLargeReport413()
    {
        var h = new Harness().Body(Report());
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse { Rejected = 1, Results = [new() { Status = S.Rejected, Code = ClientDiagnosticWire.RejectCodes.UnsupportedSchemaVersion }] });
        Assert.Equal(ClientDiagnosticWire.RejectCodes.UnsupportedSchemaVersion, Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 400).Code);

        h = new Harness().Body(Report());
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse { Rejected = 1, Results = [new() { Status = S.Rejected, Code = ClientDiagnosticWire.RejectCodes.TooLarge }] });
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 413);
    }

    [Fact]
    public async Task Ingest_StorageFailure_Returns503_WithRetryAfter_NotAnException()
    {
        var h = new Harness { }.Body(Report());
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));
        var res = await h.Controller.Ingest(default);
        Value<ClientDiagnosticIngestResponse>(res, 503);
        Assert.Equal("120", h.Http.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    public async Task Ingest_RetryLaterResult_Returns503_WithItsRetryAfter()
    {
        var h = new Harness().Body(Report());
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse { RetryLater = 1, Results = [new() { Status = S.RetryLater, RetryAfterSeconds = 77 }] });
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 503);
        Assert.Equal("77", h.Http.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    public async Task Ingest_HttpRequired_ButPlainHttp_Returns400()
    {
        var h = new Harness().Body(Report());
        h.Http.Request.Scheme = "http";
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 400);
    }

    // ---- rate limiting ----

    [Fact]
    public async Task RateLimit_Anonymous_Returns429_WithRetryAfter_AndSeparateFromAuthenticated()
    {
        var limiter = new ClientDiagnosticsRateLimiter(new MemoryCache(new MemoryCacheOptions()));
        var o = (Action<ClientDiagnosticsOptions>)(x => { x.AnonymousRateLimitRequests = 2; x.AuthenticatedRateLimitRequests = 5; x.RateLimitWindowSeconds = 60; });

        for (var i = 0; i < 2; i++)
            Value<ClientDiagnosticIngestResponse>(await new Harness(o, limiter).Body(Report()).Controller.Ingest(default), 200);

        var blocked = new Harness(o, limiter).Body(Report());
        Value<ClientDiagnosticIngestResponse>(await blocked.Controller.Ingest(default), 429);
        var retry = int.Parse(blocked.Http.Response.Headers.RetryAfter.ToString());
        Assert.InRange(retry, 1, 60);

        // An authenticated user has its own bucket and a higher limit.
        var user = new Harness(o, limiter).Auth(7).Body(Report());
        Value<ClientDiagnosticIngestResponse>(await user.Controller.Ingest(default), 200);
    }

    [Fact]
    public void RateLimiter_WindowExpires_AndKeysAreIndependent()
    {
        var limiter = new ClientDiagnosticsRateLimiter(new MemoryCache(new MemoryCacheOptions()));
        Assert.True(limiter.TryConsume("a", 1, 1, out _));
        Assert.False(limiter.TryConsume("a", 1, 1, out var retry));
        Assert.True(retry >= 1);
        Assert.True(limiter.TryConsume("b", 1, 1, out _));
        Thread.Sleep(1100);
        Assert.True(limiter.TryConsume("a", 1, 1, out _));
    }

    // ---- identity ----

    [Fact]
    public async Task AuthenticatedUser_IdComesFromClaim_AnonymousAndAppTokensHaveNone()
    {
        ClientDiagnosticsIngestContext? seen = null;
        Harness Make(Action<Harness> auth)
        {
            var h = new Harness().Body(Report());
            auth(h);
            h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
                .Callback<IReadOnlyList<JToken>, ClientDiagnosticsIngestContext, CancellationToken>((_, c, _) => seen = c)
                .ReturnsAsync(new ClientDiagnosticBatchResponse { Accepted = 1, Results = [new() { Status = S.Accepted }] });
            return h;
        }

        await Make(h => h.Auth(42)).Controller.Ingest(default);
        Assert.Equal(42, seen!.UserId);
        await Make(_ => { }).Controller.Ingest(default);
        Assert.Null(seen!.UserId);
        await Make(h => h.Auth(null, "App")).Controller.Ingest(default);
        Assert.Null(seen!.UserId);
        await Make(h => h.Auth(5, "App")).Controller.Ingest(default);   // service token: never attributed to a user
        Assert.Null(seen!.UserId);
    }

    // ---- batch ----

    [Fact]
    public async Task Batch_Valid_ReturnsPerReportResults()
    {
        var body = new JObject { ["schemaVersion"] = 1, ["reports"] = new JArray(Report(), Report(), Report()) };
        var res = Value<ClientDiagnosticBatchResponse>(await new Harness().Body(body).Controller.Batch(default), 200);
        Assert.Equal(3, res.Results.Count);
        Assert.Equal(3, res.Accepted);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task Batch_WrongSize_Returns400(int count)
    {
        var body = new JObject { ["schemaVersion"] = 1, ["reports"] = new JArray(Enumerable.Range(0, count).Select(_ => (object)Report())) };
        Value<ClientDiagnosticIngestResponse>(await new Harness().Body(body).Controller.Batch(default), 400);
    }

    [Fact]
    public async Task Batch_FiftyReports_IsAccepted()
    {
        var body = new JObject { ["schemaVersion"] = 1, ["reports"] = new JArray(Enumerable.Range(0, 50).Select(_ => (object)Report())) };
        Assert.Equal(50, Value<ClientDiagnosticBatchResponse>(await new Harness().Body(body).Controller.Batch(default), 200).Accepted);
    }

    [Fact]
    public async Task Batch_BodyWithoutReportsArray_Returns400()
    {
        Value<ClientDiagnosticIngestResponse>(await new Harness().Body("{\"schemaVersion\":1}").Controller.Batch(default), 400);
        Value<ClientDiagnosticIngestResponse>(await new Harness().Body("[]").Controller.Batch(default), 400);
    }

    [Fact]
    public async Task Batch_Disabled_Returns200WithDisabledFlag()
    {
        var res = Value<ClientDiagnosticBatchResponse>(await new Harness(o => o.Enabled = false).Controller.Batch(default), 200);
        Assert.True(res.Disabled);
        Assert.Empty(res.Results);
    }

    [Fact]
    public async Task Batch_AllRetryLater_Returns503_Mixed_Returns200()
    {
        var body = new JObject { ["schemaVersion"] = 1, ["reports"] = new JArray(Report(), Report()) };
        var h = new Harness().Body(body);
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse { RetryLater = 2, Results = [new() { Status = S.RetryLater, RetryAfterSeconds = 30 }, new() { Status = S.RetryLater, RetryAfterSeconds = 30 }] });
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Batch(default), 503);
        Assert.Equal("30", h.Http.Response.Headers.RetryAfter.ToString());

        h = new Harness().Body(body);
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse { Accepted = 1, RetryLater = 1, Results = [new() { Status = S.Accepted }, new() { Status = S.RetryLater }] });
        Value<ClientDiagnosticBatchResponse>(await h.Controller.Batch(default), 200);
    }

    [Fact]
    public async Task Batch_FullyRetryable_UsesTheLongestDelay_AndNeverExceedsTheDocumentedLimit()
    {
        var body = new JObject { ["schemaVersion"] = 1, ["reports"] = new JArray(Report(), Report(), Report()) };
        var h = new Harness().Body(body);
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse
            {
                RetryLater = 3,
                Results = [new() { Status = S.RetryLater, RetryAfterSeconds = 30 }, new() { Status = S.RetryLater, RetryAfterSeconds = 90 }, new() { Status = S.RetryLater, RetryAfterSeconds = 5 }]
            });
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Batch(default), 503);
        Assert.Equal("90", h.Http.Response.Headers.RetryAfter.ToString());

        h = new Harness().Body(body);
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse { RetryLater = 1, Results = [new() { Status = S.RetryLater, RetryAfterSeconds = 999_999 }] });
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Batch(default), 503);
        Assert.Equal(ClientDiagnosticLimits.MaxRetryAfterSeconds.ToString(), h.Http.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    public async Task Batch_Mixed_KeepsEachItemsOwnRetryDelay_AndOrder()
    {
        var body = new JObject { ["schemaVersion"] = 1, ["reports"] = new JArray(Report(), Report(), Report(), Report()) };
        var h = new Harness().Body(body);
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        h.Ingest.Setup(i => i.IngestAsync(It.IsAny<IReadOnlyList<JToken>>(), It.IsAny<ClientDiagnosticsIngestContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientDiagnosticBatchResponse
            {
                Accepted = 1, Duplicates = 1, RetryLater = 2,
                Results =
                [
                    new() { ReportId = ids[0], Status = S.RetryLater, RetryAfterSeconds = 45 },
                    new() { ReportId = ids[1], Status = S.Accepted },
                    new() { ReportId = ids[2], Status = S.RetryLater, RetryAfterSeconds = 600 },
                    new() { ReportId = ids[3], Status = S.Duplicate }
                ]
            });
        var response = Value<ClientDiagnosticBatchResponse>(await h.Controller.Batch(default), 200);
        Assert.Equal(ids, response.Results.Select(r => r.ReportId!.Value));
        Assert.Equal([45, null, 600, null], response.Results.Select(r => r.RetryAfterSeconds));
    }

    [Fact]
    public async Task RateLimited_RetryAfter_IsPositive_AndBounded()
    {
        var limiter = new Mock<IClientDiagnosticsRateLimiter>();
        int retry = 99_999;
        limiter.Setup(l => l.TryConsume(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), out retry)).Returns(false);
        var h = new Harness(limiter: limiter.Object).Body(Report());
        Value<ClientDiagnosticIngestResponse>(await h.Controller.Ingest(default), 429);
        Assert.Equal(ClientDiagnosticLimits.MaxRetryAfterSeconds.ToString(), h.Http.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    public void Policy_IsIndependentPerFlag_AndNeverAllowsReplacingImportedProfiles()
    {
        foreach (var (auto, manual) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            var h = new Harness(o => { o.Policy.AutomaticFailoverEnabled = auto; o.Policy.ManualSelectionFailoverEnabled = manual; });
            var p = Value<ClientDiagnosticPolicyResponse>(h.Controller.Policy(), 200);
            Assert.Equal(auto, p.AutomaticFailoverEnabled);
            Assert.Equal(manual, p.ManualSelectionFailoverEnabled);
            Assert.False(p.ImportedProfilesAutoReplacementAllowed);
        }
    }

    // ---- policy ----

    [Fact]
    public void Policy_ReturnsDefaults_WithoutAnyHeadersOrAuth_AndCacheHeader()
    {
        var h = new Harness();
        var policy = Value<ClientDiagnosticPolicyResponse>(h.Controller.Policy(), 200);
        Assert.True(policy.DiagnosticsEnabled);
        Assert.False(policy.AutomaticFailoverEnabled);
        Assert.Equal("private, max-age=3600", h.Http.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public void Policy_UsesClientIdentityHeaders_ForPlatformRollout()
    {
        var h = new Harness(o => { o.Policy.AutomaticFailoverEnabled = true; o.Platforms["Android"] = new() { MinClientVersion = "1.0.18" }; });
        h.Http.Request.Headers["X-Client-Name"] = "android";
        h.Http.Request.Headers["X-Client-Version"] = "1.0.17";
        var old = Value<ClientDiagnosticPolicyResponse>(h.Controller.Policy(), 200);
        Assert.False(old.AutomaticFailoverEnabled);

        h.Http.Request.Headers["X-Client-Version"] = "1.0.18";
        Assert.True(Value<ClientDiagnosticPolicyResponse>(h.Controller.Policy(), 200).AutomaticFailoverEnabled);
    }

    // ---- wiring / compatibility ----

    [Fact]
    public void Routes_AreTheDocumentedOnes()
    {
        string Route(Type t, string action) =>
            ((RouteAttribute)t.GetCustomAttributes(typeof(RouteAttribute), true)[0]).Template + "/" +
            (t.GetMethod(action)!.GetCustomAttributes(typeof(HttpMethodAttribute), true).Cast<HttpMethodAttribute>().First().Template ?? "");

        Assert.Equal("api/v1/client-diagnostics/ingest", Route(typeof(ClientDiagnosticsController), nameof(ClientDiagnosticsController.Ingest)));
        Assert.Equal("api/v1/client-diagnostics/batch", Route(typeof(ClientDiagnosticsController), nameof(ClientDiagnosticsController.Batch)));
        Assert.Equal("api/v1/client-diagnostics/policy", Route(typeof(ClientDiagnosticsController), nameof(ClientDiagnosticsController.Policy)));
    }

    [Fact]
    public void AdminController_RequiresAdminRole_OnEveryAction()
    {
        var t = typeof(ClientDiagnosticsAdminController);
        var auth = (Microsoft.AspNetCore.Authorization.AuthorizeAttribute)t.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true).Single();
        Assert.Equal("Admin", auth.Roles);
        Assert.Empty(t.GetMethods().Where(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true).Any()));
        var routes = t.GetMethods().SelectMany(m => m.GetCustomAttributes(typeof(HttpGetAttribute), true).Cast<HttpGetAttribute>().Select(a => a.Template)).ToHashSet();
        Assert.Superset(new HashSet<string?> { "summary", "reports", "reports/{reportId:long}", "sessions/{connectionSessionId:guid}", "servers", "servers/{serverId:int}",
            "failures", "failover", "versions", "network-availability", "timeseries" }, routes);
    }

    [Fact]
    public async Task AdminController_BadRange_Returns400_NotException()
    {
        var analytics = new Mock<IClientDiagnosticsAnalyticsService>();
        analytics.Setup(a => a.GetSummaryAsync(It.IsAny<ClientDiagnosticQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ClientDiagnosticsRangeException("too wide"));
        var res = await new ClientDiagnosticsAdminController(analytics.Object).Summary(new ClientDiagnosticQuery(), default);
        Assert.IsType<BadRequestObjectResult>(res);
    }

    [Fact]
    public void AdminController_UnknownReport_Returns404()
    {
        var analytics = new Mock<IClientDiagnosticsAnalyticsService>();
        analytics.Setup(a => a.GetReportAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync((ClientDiagnosticReportDto?)null);
        Assert.IsType<NotFoundResult>(new ClientDiagnosticsAdminController(analytics.Object).Report(1, default).Result);
    }

    [Fact]
    public async Task Settings_AreReloadedAndNormalized_NeverThrowOnGarbage()
    {
        var o = new ClientDiagnosticsOptions { Enabled = true, MaxBatchReports = -4, RateLimitWindowSeconds = int.MaxValue };
        var monitor = new Mock<Microsoft.Extensions.Options.IOptionsMonitor<ClientDiagnosticsOptions>>();
        monitor.Setup(m => m.CurrentValue).Returns(o);
        var s = new ClientDiagnosticsSettings(monitor.Object, NullLogger<ClientDiagnosticsSettings>.Instance);
        Assert.Equal(1, s.Current.MaxBatchReports);
        Assert.Equal(3600, s.Current.RateLimitWindowSeconds);
        Assert.Equal(-4, o.MaxBatchReports); // bound options object untouched
        await Task.CompletedTask;
    }
}
