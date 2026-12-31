using System.Net;
using DataGateMonitor.Services.Cache;
using DataGateMonitor.Services.ClientApps;
using DataGateMonitor.Services.VpnManagerReleases;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;

namespace DataGateMonitor.Tests.Services.ClientApps;

public class DataGateClientReleaseServiceTests
{
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            var path = request.RequestUri!.AbsolutePath;
            var (status, body) =
                path.Contains("DataGateAndroid/") ? (HttpStatusCode.OK, """{"tag_name":"1.0.19"}""")
                : path.Contains("DataGateMac/") ? (HttpStatusCode.OK, """{"tag_name":"v1.0.3"}""")
                : path.Contains("DataGateWin/") ? (HttpStatusCode.InternalServerError, "")
                : (HttpStatusCode.NotFound, "");

            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Returns_Released_Versions_Skips_Missing_Or_Failed_And_Caches()
    {
        var github = new FakeGitHub();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(VpnManagerReleaseLatestService.HttpClientName))
            .Returns(() => new HttpClient(github, false) { BaseAddress = new Uri("https://api.github.com/") });
        var sut = new DataGateClientReleaseService(
            factory.Object, new MemoryCache(new MemoryCacheOptions()),
            Mock.Of<IRedisDatabaseProvider>(), // no Redis: memory only
            NullLogger<DataGateClientReleaseService>.Instance);

        var first = await sut.GetLatestVersionsAsync(CancellationToken.None);
        var second = await sut.GetLatestVersionsAsync(CancellationToken.None);

        Assert.Equal(["android", "mac"], first.Keys.Order());
        Assert.Equal(new Version(1, 0, 19), first["android"]);
        Assert.Equal(new Version(1, 0, 3), first["mac"]);
        Assert.Equal(first, second);
        Assert.Equal(5, github.Calls);
    }

    [Fact]
    public async Task Takes_Versions_From_Redis_Without_Calling_GitHub()
    {
        var db = new Mock<IDatabase>();
        db.Setup(d => d.StringGetWithExpiryAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync((RedisKey key, CommandFlags _) => new RedisValueWithExpiry(
                key.ToString().EndsWith("DataGateAndroid") ? "1.0.19" : "", TimeSpan.FromHours(1)));
        var redis = new Mock<IRedisDatabaseProvider>();
        redis.Setup(r => r.GetDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(db.Object);
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        var sut = new DataGateClientReleaseService(
            factory.Object, new MemoryCache(new MemoryCacheOptions()), redis.Object,
            NullLogger<DataGateClientReleaseService>.Instance);

        var versions = await sut.GetLatestVersionsAsync(CancellationToken.None);

        Assert.Equal(new Version(1, 0, 19), Assert.Single(versions).Value);
    }
}
