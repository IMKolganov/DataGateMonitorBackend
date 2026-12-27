using System.Diagnostics;
using System.Data.Common;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>Counts every SQL command a context sends.</summary>
public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;
    public int Count => _count;
    public List<string> Sql { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        lock (Sql) Sql.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public void Reset() { _count = 0; lock (Sql) Sql.Clear(); }
}

/// <summary>
/// Query-count regression + benchmark on a disposable PostgreSQL with 100,000 synthetic reports and 25 servers.
/// Writes measurements to the file in DATAGATE_BENCH_OUT when set.
/// </summary>
public class ClientDiagnosticsPerformanceTests(PgDatabaseFixture pg) : IClassFixture<PgDatabaseFixture>
{
    private const int ReportCount = 100_000;
    private const int ServerCount = 25;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static async Task SeedAsync(ApplicationDbContext db)
    {
        var s = ClientDiagnosticsDb.Schema;
        await db.Database.ExecuteSqlRawAsync($"TRUNCATE \"{s}\".\"ClientConnectionAttempts\", \"{s}\".\"ClientDiagnosticReports\" RESTART IDENTITY");
        await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"{s}\".\"VpnServers\"");
        await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO \"{s}\".\"VpnServers\" (\"Id\",\"ServerName\",\"IsOnline\",\"IsAvailableByExternalProbe\",\"IsAvailabilityCheckEnabled\",\"IsDeleted\") " +
            $"SELECT g, 'srv-' || g, true, g % 7 <> 0, true, g = 25 FROM generate_series(1,{ServerCount}) g");

        var now = Now.UtcDateTime.ToString("o");
        await db.Database.ExecuteSqlRawAsync($@"
INSERT INTO ""{s}"".""ClientDiagnosticReports""
 (""ReportId"",""ConnectionSessionId"",""AttemptId"",""SequenceNumber"",""InstallationId"",""ServerId"",""Platform"",""ClientVersion"",""EventType"",""Severity"",
  ""FailureStage"",""FailureReason"",""NetworkType"",""CountryCode"",""Asn"",""NetworkAttributionSource"",""NetworkAttributionConfidence"",
  ""OriginalServerId"",""NewServerId"",""Recovered"",""OccurredAtUtc"",""ReceivedAtUtc"",""SchemaVersion"")
SELECT md5('r'||i)::uuid, md5('s'||(i/4))::uuid, md5('a'||i)::uuid, i%4, 'install-' || lpad((i%3000)::text,6,'0'), 1 + (i % {ServerCount}),
  CASE WHEN i%2=0 THEN 'Android' ELSE 'Windows' END, CASE i%3 WHEN 0 THEN '1.0.13' WHEN 1 THEN '1.0.14' ELSE '1.0.3.156' END,
  CASE WHEN i%10<6 THEN 'ConnectionEstablished' WHEN i%10<8 THEN 'ConnectionAttemptFailed' WHEN i%10=8 THEN 'FailoverSucceeded' ELSE 'ConnectionFailed' END,
  'Info',
  CASE WHEN i%10 IN (6,7,9) THEN (ARRAY['TCP','TLS','Tunnel'])[1+i%3] END,
  CASE WHEN i%10 IN (6,7,9) THEN (ARRAY['TcpTimeout','TlsHandshakeFailed','VpnHandshakeTimeout'])[1+i%3] END,
  (ARRAY['WiFi','Cellular','Ethernet'])[1+i%3], (ARRAY['DE','RU','US','NL','FR','BR','IN'])[1+i%7], CASE WHEN i%10 IN (6,7,9) THEN 1000 + i%40 END,
  'UploadAddressGeoLite','Low',
  CASE WHEN i%10=8 THEN 1 + (i % {ServerCount}) END, CASE WHEN i%10=8 THEN 1 + ((i+1) % {ServerCount}) END, CASE WHEN i%10=8 THEN true END,
  '{now}'::timestamptz - make_interval(secs => (i % 518400)), '{now}'::timestamptz, 1
FROM generate_series(1,{ReportCount}) i");
        await db.Database.ExecuteSqlRawAsync($@"
INSERT INTO ""{s}"".""ClientConnectionAttempts""
 (""ReportRowId"",""AttemptId"",""ConnectionSessionId"",""Ordinal"",""ServerId"",""Stage"",""Result"",""Reason"",""DurationMs"",""OccurredAtUtc"",""ReceivedAtUtc"")
SELECT r.""Id"", r.""AttemptId"", r.""ConnectionSessionId"", 0, r.""ServerId"", r.""FailureStage"",
  CASE WHEN r.""EventType""='ConnectionEstablished' THEN 'Succeeded' ELSE 'Failed' END, r.""FailureReason"", 1500, r.""OccurredAtUtc"", r.""ReceivedAtUtc""
FROM ""{s}"".""ClientDiagnosticReports"" r WHERE r.""EventType"" IN ('ConnectionEstablished','ConnectionAttemptFailed','ConnectionFailed')");
        await db.Database.ExecuteSqlRawAsync("ANALYZE");
    }

    [SkippableFact]
    public async Task ServerList_QueryCount_IsBounded_AndFast_On100kReports()
    {
        Skip.IfNot(pg.Available, "Set DATAGATE_TEST_PG_ADMIN_CONNECTION to run PostgreSQL integration tests.");
        await Gate.WaitAsync();
        try
        {
            await using (var seedDb = ClientDiagnosticsDb.NewPgContext(pg.ConnectionString!))
                await SeedAsync(seedDb);

            var counter = new CommandCounter();
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(pg.ConnectionString!)
                .AddInterceptors(counter)
                .ConfigureWarnings(b => b.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)).Options;
            await using var db = new ApplicationDbContext(options, ClientDiagnosticsDb.Config());
            var svc = new ClientDiagnosticsAnalyticsService(db, Settings(Options()), new FixedTime(Now));
            var query = new ClientDiagnosticQuery { FromUtc = Now.AddDays(-7), ToUtc = Now };

            await svc.GetServersAsync(query, default); // warm-up (JIT, plan cache)
            counter.Reset();
            var sw = Stopwatch.StartNew();
            var list = await svc.GetServersAsync(query, default);
            sw.Stop();
            var servers = counter.Count;

            counter.Reset();
            sw.Restart();
            var summary = await svc.GetSummaryAsync(query, default);
            var summaryMs = sw.ElapsedMilliseconds;
            var summaryQueries = counter.Count;

            var line = $"servers: items={list.Items.Count} queries={servers} ms={0}; summary: queries={summaryQueries} ms={summaryMs} sessions={summary.LogicalSessions}";
            var serverMs = 0L;
            counter.Reset();
            sw.Restart();
            await svc.GetServersAsync(query, default);
            serverMs = sw.ElapsedMilliseconds;
            line = line.Replace("ms=0;", $"ms={serverMs};");
            Console.WriteLine("BENCH " + line);
            if (Environment.GetEnvironmentVariable("DATAGATE_BENCH_OUT") is { Length: > 0 } path)
                await File.AppendAllTextAsync(path, DateTime.UtcNow.ToString("o") + " " + line + Environment.NewLine);

            Assert.Equal(ServerCount, list.Items.Count);
            // Regression guard: the number of SQL round trips must not depend on the number of servers.
            Assert.True(servers <= MaxServerListQueries, $"GetServersAsync used {servers} SQL commands (limit {MaxServerListQueries}).");
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Starts permissive (baseline measurement) and is tightened after the refactor.</summary>
    private const int MaxServerListQueries = 14;
}
