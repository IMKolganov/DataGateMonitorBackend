using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;
using S = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.IngestStatuses;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>Ingest behaviour on in-memory SQLite (always runs). Concurrency/analytics/retention run on PostgreSQL elsewhere.</summary>
public class ClientDiagnosticsIngestTests : IAsyncLifetime
{
    private Microsoft.Data.Sqlite.SqliteConnection _conn = null!;
    private ApplicationDbContext _db = null!;

    public async Task InitializeAsync() => (_conn, _db) = await ClientDiagnosticsDb.CreateSqliteAsync();

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _conn.DisposeAsync();
    }

    private static readonly ClientDiagnosticsIngestContext Anon = new(null, "198.51.100.9");

    private Task<ClientDiagnosticBatchResponse> Send(ClientDiagnosticsIngestContext ctx, params JObject[] reports) =>
        ClientDiagnosticsDb.Ingest(_db).IngestAsync(reports, ctx, CancellationToken.None);

    [Fact]
    public async Task AnonymousReport_IsStored_WithServerReceiptTime_AndNoUser()
    {
        var res = await Send(Anon, Report());
        Assert.Equal(1, res.Accepted);
        var row = await _db.ClientDiagnosticReports.AsNoTracking().SingleAsync();
        Assert.Null(row.UserId);
        Assert.Equal(Now, row.ReceivedAtUtc);
        Assert.Equal("DE", row.CountryCode);
        Assert.Equal("UploadAddressGeoLite", row.NetworkAttributionSource);
        Assert.Equal("Low", row.NetworkAttributionConfidence);
    }

    [Fact]
    public async Task AuthenticatedReport_UsesClaimUserId_NotBodyUserId()
    {
        var report = Report(edit: o => { o["userId"] = 999; o["client"]!["userId"] = 999; });
        await Send(new ClientDiagnosticsIngestContext(42, "198.51.100.9"), report);
        Assert.Equal(42, (await _db.ClientDiagnosticReports.AsNoTracking().SingleAsync()).UserId);
    }

    [Fact]
    public async Task RemoteIp_IsNeverStored()
    {
        await Send(Anon, Report());
        var row = await _db.ClientDiagnosticReports.AsNoTracking().SingleAsync();
        var all = string.Join('|', typeof(Models.ClientDiagnosticReport).GetProperties().Select(p => p.GetValue(row)?.ToString()));
        Assert.DoesNotContain("198.51.100.9", all);
    }

    [Fact]
    public async Task UploadedThroughVpn_SkipsCountryAttribution()
    {
        await Send(Anon, Report(edit: o => o["network"] = new JObject { ["type"] = "WiFi", ["uploadedThroughVpn"] = true }));
        var row = await _db.ClientDiagnosticReports.AsNoTracking().SingleAsync();
        Assert.Null(row.CountryCode);
        Assert.Equal(ClientNetworkAttribution.SourceSkippedVpn, row.NetworkAttributionSource);
    }

    [Fact]
    public async Task SameReportTwice_IsIdempotent_SecondIsDuplicate()
    {
        var report = Report();
        var first = await Send(Anon, report);
        var second = await Send(Anon, report);
        Assert.Equal(S.Accepted, first.Results[0].Status);
        Assert.Equal(S.Duplicate, second.Results[0].Status);
        Assert.Equal(1, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task DuplicateInsideOneBatch_IsCountedOnce()
    {
        var id = Guid.NewGuid();
        var res = await Send(Anon, Report(id), Report(id));
        Assert.Equal(1, res.Accepted);
        Assert.Equal(1, res.Duplicates);
        Assert.Equal(1, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task PartialBatch_ValidReportsAreStored_InvalidAreRejected_PerReport()
    {
        var bad1 = Report(edit: o => o["schemaVersion"] = 9);
        var good1 = Report();
        var bad2 = Report(edit: o => o["client"]!["password"] = "x");
        var good2 = Report(eventType: "NetworkLost");
        var res = await Send(Anon, bad1, good1, bad2, good2);

        Assert.Equal(2, res.Accepted);
        Assert.Equal(2, res.Rejected);
        Assert.Equal(new[] { S.Rejected, S.Accepted, S.Rejected, S.Accepted }, res.Results.Select(r => r.Status).ToArray());
        Assert.Equal(ClientDiagnosticWire.RejectCodes.UnsupportedSchemaVersion, res.Results[0].Code);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.SensitiveField, res.Results[2].Code);
        Assert.Equal(2, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task ReportsWithoutServerOrSession_AreAccepted()
    {
        await Send(Anon, Report(eventType: "ApplicationStarted"), Report(eventType: "ServerSelectionFailed"));
        Assert.All(await _db.ClientDiagnosticReports.AsNoTracking().ToListAsync(), r => { Assert.Null(r.ServerId); Assert.Null(r.ConnectionSessionId); });
    }

    [Fact]
    public async Task ReferenceToMissingOrDeletedServer_IsStoredWithoutError()
    {
        var res = await Send(Anon, Report(edit: o => o["connection"] = new JObject { ["serverId"] = 2_000_000_000 }));
        Assert.Equal(1, res.Accepted);
        Assert.Equal(2_000_000_000, (await _db.ClientDiagnosticReports.AsNoTracking().SingleAsync()).ServerId);
    }

    [Fact]
    public async Task DelayedAndOutOfOrderReports_KeepClientTime_AndOwnReceiptTime()
    {
        var session = Guid.NewGuid();
        var time = new FixedTime(Now);
        var svc = ClientDiagnosticsDb.Ingest(_db, time: time);
        // Delivered 3 days late and in reverse sequence.
        time.Current = Now;
        await svc.IngestAsync([Report(session: session, sequence: 3, eventType: "ConnectionEstablished", occurred: Now.AddDays(-3).AddMinutes(2)),
                               Report(session: session, sequence: 1, eventType: "ConnectionRequested", occurred: Now.AddDays(-3))], Anon, default);
        var rows = await _db.ClientDiagnosticReports.AsNoTracking().OrderBy(r => r.SequenceNumber).ToListAsync();
        Assert.Equal(new int?[] { 1, 3 }, rows.Select(r => r.SequenceNumber).ToArray());
        Assert.All(rows, r => Assert.Equal(Now, r.ReceivedAtUtc));
        Assert.True(rows[0].OccurredAtUtc < rows[1].OccurredAtUtc);
    }

    [Fact]
    public async Task AttemptIdReReportedInLaterReport_IsStoredOnce()
    {
        var attempt = Guid.NewGuid();
        JObject WithAttempt(string type) => Report(eventType: type, edit: o =>
        {
            o["attemptId"] = attempt.ToString();
            o["connection"] = new JObject { ["serverId"] = 5 };
            o["attempts"] = new JArray(new JObject { ["attemptId"] = attempt.ToString(), ["serverId"] = 5, ["result"] = "Failed", ["reason"] = "TcpTimeout" });
        });
        await Send(Anon, WithAttempt("ConnectionAttemptFailed"));
        await Send(Anon, WithAttempt("ConnectionFailed"));
        Assert.Equal(2, await _db.ClientDiagnosticReports.CountAsync());
        Assert.Equal(1, await _db.ClientConnectionAttempts.CountAsync());
    }

    [Fact]
    public async Task DisabledIngestion_StoresNothing_AndSaysDisabled()
    {
        var svc = ClientDiagnosticsDb.Ingest(_db, Options(o => o.Enabled = false));
        var res = await svc.IngestAsync([Report(), Report()], Anon, default);
        Assert.All(res.Results, r => Assert.Equal(S.Disabled, r.Status));
        Assert.Equal(0, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task ConnectionReportsDisabled_RejectsOnlySuccessEvents()
    {
        var svc = ClientDiagnosticsDb.Ingest(_db, Options(o => o.ConnectionReportsEnabled = false));
        var res = await svc.IngestAsync([Report(eventType: "ConnectionEstablished"), Report(eventType: "ConnectionFailed")], Anon, default);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.ConnectionReportsDisabled, res.Results[0].Code);
        Assert.Equal(S.Accepted, res.Results[1].Status);
    }

    [Fact]
    public async Task FailureReportsDisabled_RejectsFailuresOnly()
    {
        var svc = ClientDiagnosticsDb.Ingest(_db, Options(o => o.FailureReportsEnabled = false));
        var res = await svc.IngestAsync([Report(eventType: "ConnectionFailed"), Report(eventType: "ApplicationStarted")], Anon, default);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.FailureReportsDisabled, res.Results[0].Code);
        Assert.Equal(S.Accepted, res.Results[1].Status);
    }

    [Fact]
    public async Task PlatformRollout_RejectsDisabledPlatformAndOldVersions()
    {
        var o = Options(x => x.Platforms["Android"] = new() { MinClientVersion = "1.0.18" });
        var res = await ClientDiagnosticsDb.Ingest(_db, o).IngestAsync([Report()], Anon, default);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.PlatformDisabled, res.Results[0].Code);
    }

    [Fact]
    public async Task StorageFailure_BecomesRetryLater_NeverThrows()
    {
        await _db.Database.ExecuteSqlRawAsync("DROP TABLE \"ClientConnectionAttempts\"");
        await _db.Database.ExecuteSqlRawAsync("DROP TABLE \"ClientDiagnosticReports\"");
        var res = await Send(Anon, Report());
        Assert.Equal(1, res.RetryLater);
        Assert.Equal(S.RetryLater, res.Results[0].Status);
        Assert.NotNull(res.Results[0].RetryAfterSeconds);
    }

    [Fact]
    public void UniqueViolationDetection_RecognizesSqlite()
    {
        _db.ClientDiagnosticReports.Add(new Models.ClientDiagnosticReport { ReportId = Guid.Empty, Platform = "a", ClientVersion = "1", EventType = "x", Severity = "Info", OccurredAtUtc = Now, ReceivedAtUtc = Now });
        _db.SaveChanges();
        using var second = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options, ClientDiagnosticsDb.Config());
        second.ClientDiagnosticReports.Add(new Models.ClientDiagnosticReport { ReportId = Guid.Empty, Platform = "a", ClientVersion = "1", EventType = "x", Severity = "Info", OccurredAtUtc = Now, ReceivedAtUtc = Now });
        var ex = Assert.Throws<DbUpdateException>(() => second.SaveChanges());
        Assert.True(ClientDiagnosticsIngestService_IsUnique(ex));
    }

    private static bool ClientDiagnosticsIngestService_IsUnique(DbUpdateException ex) =>
        (bool)typeof(ClientDiagnosticsIngestService).GetMethod("IsUniqueViolation",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [ex])!;
}
