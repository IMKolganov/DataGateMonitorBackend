using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>Shared helpers for PostgreSQL tests on a disposable database (skipped when none is configured).</summary>
public abstract class ClientDiagnosticsPgTestBase(PgDatabaseFixture pg) : IAsyncLifetime
{
    protected static readonly ClientDiagnosticsIngestContext Anon = new(null, "198.51.100.9");
    protected static string Q(string table) => $"\"{ClientDiagnosticsDb.Schema}\".\"{table}\"";

    public virtual async Task InitializeAsync()
    {
        Skip.IfNot(pg.Available, "Set DATAGATE_TEST_PG_ADMIN_CONNECTION to run PostgreSQL integration tests.");
        await using var db = NewDb();
        await db.Database.ExecuteSqlRawAsync($"TRUNCATE {Q("ClientConnectionAttempts")}, {Q("ClientDiagnosticReports")}, {Q("ClientDiagnosticServerAvailabilitySnapshots")} RESTART IDENTITY");
        await db.Database.ExecuteSqlRawAsync($"DELETE FROM {Q("VpnServers")}");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    protected ApplicationDbContext NewDb() => ClientDiagnosticsDb.NewPgContext(pg.ConnectionString!);

    protected ApplicationDbContext NewCountingDb(CommandCounter counter)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(pg.ConnectionString!).AddInterceptors(counter)
            .ConfigureWarnings(b => b.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)).Options;
        return new ApplicationDbContext(options, ClientDiagnosticsDb.Config());
    }

    protected ClientDiagnosticsAnalyticsService Analytics(ApplicationDbContext db, ClientDiagnosticsOptions? o = null, DateTimeOffset? now = null) =>
        new(db, Settings(o ?? Options()), new FixedTime(now ?? Now));

    protected async Task SqlAsync(string sql)
    {
        await using var db = NewDb();
        await db.Database.ExecuteSqlRawAsync(sql.Replace("{", "{{").Replace("}", "}}"));
    }

    protected Task AddServerAsync(int id, bool online = true, bool probeAvailable = true, bool monitoring = true, bool deleted = false,
        DateTimeOffset? probeCheckedAt = null) =>
        SqlAsync($"INSERT INTO {Q("VpnServers")} (\"Id\",\"ServerName\",\"IsOnline\",\"IsAvailableByExternalProbe\",\"IsAvailabilityCheckEnabled\",\"IsDeleted\",\"ExternalProbeCheckedAtUtc\") " +
                 $"VALUES ({id}, 'srv-{id}', {B(online)}, {B(probeAvailable)}, {B(monitoring)}, {B(deleted)}, {(probeCheckedAt is { } c ? $"'{c.UtcDateTime:O}'" : "NULL")})");

    protected Task SnapshotAsync(int server, DateTimeOffset at, bool online = true, bool monitoring = true, bool probe = true,
        DateTimeOffset? probeCheckedAt = null, bool deleted = false) =>
        SqlAsync($"INSERT INTO {Q("ClientDiagnosticServerAvailabilitySnapshots")} (\"VpnServerId\",\"ObservedAtUtc\",\"IsOnline\",\"MonitoringEnabled\",\"ProbeAvailable\",\"ProbeCheckedAtUtc\",\"IsDeleted\") " +
                 $"VALUES ({server}, '{at.UtcDateTime:O}', {B(online)}, {B(monitoring)}, {B(probe)}, {(probeCheckedAt is { } c ? $"'{c.UtcDateTime:O}'" : "NULL")}, {B(deleted)})");

    private static string B(bool v) => v ? "true" : "false";

    protected static JObject Ev(string type, Guid? session = null, int? seq = null, int? server = null, Action<JObject>? edit = null,
        DateTimeOffset? at = null) =>
        Report(eventType: type, session: session, sequence: seq, occurred: at ?? Now.AddHours(-1), edit: o =>
        {
            if (server is { } s) o["connection"] = new JObject { ["serverId"] = s };
            edit?.Invoke(o);
        });

    protected async Task SeedAsync(IEnumerable<JObject> reports, string? installation = null, ClientDiagnosticsOptions? options = null)
    {
        await using var db = NewDb();
        var batch = reports.Select(r => { if (installation is not null) r["installationId"] = installation; return (JToken)r; }).ToList();
        foreach (var chunk in batch.Chunk(50))
        {
            var res = await ClientDiagnosticsDb.Ingest(db, options).IngestAsync(chunk, Anon, default);
            Assert.Equal(0, res.Rejected + res.RetryLater);
        }
    }

    /// <summary>One attempt per report: <paramref name="ok"/> succeeded + <paramref name="fail"/> failed, spread over 12 installations.</summary>
    protected async Task SeedAttemptsAsync(int server, int ok, int fail, DateTimeOffset at, string prefix = "inst")
    {
        for (var i = 0; i < ok + fail; i++)
        {
            var good = i < ok;
            await SeedAsync([Ev(good ? "ConnectionEstablished" : "ConnectionAttemptFailed", Guid.NewGuid(), 1, server, o =>
            {
                o["attemptId"] = Guid.NewGuid().ToString();
                if (!good) o["failure"] = new JObject { ["stage"] = "TLS", ["reason"] = "TlsHandshakeFailed" };
            }, at)], installation: $"{prefix}-{i % 12:D2}-install");
        }
    }

    /// <summary>Raw insert of a failed attempt with explicit ASN/country (ingest cannot set an ASN without an ASN database).</summary>
    protected Task RawFailedAttemptAsync(int server, int? asn, string? country, string installation, DateTimeOffset at) =>
        SqlAsync($@"WITH r AS (
 INSERT INTO {Q("ClientDiagnosticReports")} (""ReportId"",""ConnectionSessionId"",""InstallationId"",""ServerId"",""Platform"",""ClientVersion"",""EventType"",""Severity"",""Asn"",""CountryCode"",""OccurredAtUtc"",""ReceivedAtUtc"",""SchemaVersion"")
 VALUES (gen_random_uuid(), gen_random_uuid(), '{installation}', {server}, 'Android', '1.0.13', 'ConnectionAttemptFailed', 'Info', {(asn is null ? "NULL" : asn.ToString())}, {(country is null ? "NULL" : $"'{country}'")}, '{at.UtcDateTime:O}', '{at.UtcDateTime:O}', 1) RETURNING ""Id"")
 INSERT INTO {Q("ClientConnectionAttempts")} (""ReportRowId"",""AttemptId"",""Ordinal"",""ServerId"",""Stage"",""Result"",""Reason"",""OccurredAtUtc"",""ReceivedAtUtc"")
 SELECT ""Id"", gen_random_uuid(), 0, {server}, 'TLS', 'Failed', 'TlsHandshakeFailed', '{at.UtcDateTime:O}', '{at.UtcDateTime:O}' FROM r");
}
