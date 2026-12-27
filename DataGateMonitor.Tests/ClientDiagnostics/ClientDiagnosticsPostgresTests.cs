using System.Collections.Concurrent;
using System.Data.Common;
using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using Npgsql;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;
using S = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.IngestStatuses;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>
/// PostgreSQL integration tests on a disposable database (see <see cref="PgDatabaseFixture"/>).
/// Skipped unless DATAGATE_TEST_PG_ADMIN_CONNECTION is set. Never point it at real data.
/// </summary>
public class ClientDiagnosticsPostgresTests(PgDatabaseFixture pg) : IClassFixture<PgDatabaseFixture>, IAsyncLifetime
{
    private static readonly ClientDiagnosticsIngestContext Anon = new(null, "198.51.100.9");

    public async Task InitializeAsync()
    {
        Skip.IfNot(pg.Available, "Set DATAGATE_TEST_PG_ADMIN_CONNECTION to run PostgreSQL integration tests.");
        await using var db = ClientDiagnosticsDb.NewPgContext(pg.ConnectionString!);
        await db.Database.ExecuteSqlRawAsync($"TRUNCATE \"{ClientDiagnosticsDb.Schema}\".\"ClientConnectionAttempts\", \"{ClientDiagnosticsDb.Schema}\".\"ClientDiagnosticReports\" RESTART IDENTITY");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private ApplicationDbContext NewDb() => ClientDiagnosticsDb.NewPgContext(pg.ConnectionString!);

    private async Task SeedAsync(IEnumerable<JObject> reports, string? installation = null, FixedTime? time = null, ClientDiagnosticsOptions? options = null)
    {
        await using var db = NewDb();
        var batch = reports.Select(r => { if (installation is not null) r["installationId"] = installation; return (JToken)r; }).ToList();
        foreach (var chunk in batch.Chunk(50))
        {
            var res = await ClientDiagnosticsDb.Ingest(db, options, time).IngestAsync(chunk, Anon, default);
            Assert.Equal(0, res.Rejected + res.RetryLater);
        }
    }

    private ClientDiagnosticsAnalyticsService Analytics(ApplicationDbContext db, ClientDiagnosticsOptions? o = null) =>
        new(db, Settings(o ?? Options()), new FixedTime(Now));

    private static JObject Ev(string type, Guid? session = null, int? seq = null, int? server = null, Action<JObject>? edit = null,
        DateTimeOffset? at = null) =>
        Report(eventType: type, session: session, sequence: seq, occurred: at ?? Now.AddHours(-1), edit: o =>
        {
            if (server is { } s) o["connection"] = new JObject { ["serverId"] = s };
            edit?.Invoke(o);
        });

    // ------------- idempotency under concurrency -------------

    [SkippableFact]
    public async Task ConcurrentDuplicateSubmissions_StoreExactlyOneRow_AndNeverFail()
    {
        var report = Report();
        var results = new ConcurrentBag<ClientDiagnosticBatchResponse>();
        await Task.WhenAll(Enumerable.Range(0, 24).Select(async _ =>
        {
            await using var db = NewDb();
            results.Add(await ClientDiagnosticsDb.Ingest(db).IngestAsync([(JObject)report.DeepClone()], Anon, default));
        }));

        Assert.All(results, r => Assert.Equal(0, r.RetryLater + r.Rejected));
        Assert.Equal(1, results.Sum(r => r.Accepted));
        Assert.Equal(23, results.Sum(r => r.Duplicates));
        await using var check = NewDb();
        Assert.Equal(1, await check.ClientDiagnosticReports.CountAsync());
    }

    [SkippableFact]
    public async Task ConcurrentOverlappingBatches_EachReportStoredOnce()
    {
        var shared = Enumerable.Range(0, 10).Select(_ => Report()).ToList();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            await using var db = NewDb();
            var mine = shared.Select(r => (JToken)r.DeepClone()).Append(Report()).ToList();
            var res = await ClientDiagnosticsDb.Ingest(db).IngestAsync(mine, Anon, default);
            Assert.Equal(0, res.RetryLater + res.Rejected);
        }));
        await using var check = NewDb();
        Assert.Equal(10 + 8, await check.ClientDiagnosticReports.CountAsync());
    }

    // ------------- session grouping / denominators -------------

    [SkippableFact]
    public async Task SessionOutcomes_AreGroupedOnce_AndSuccessRateUsesExplicitDenominator()
    {
        Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid(), E = Guid.NewGuid();
        var a1 = Ev("ConnectionRequested", A, 1); var a2 = Ev("ConnectionAttemptFailed", A, 2, 1, o => o["failure"] = new JObject { ["stage"] = "TCP", ["reason"] = "TcpTimeout" });
        var a3 = Ev("ConnectionEstablished", A, 3, 2);
        var b1 = Ev("ConnectionRequested", B, 1); var b2 = Ev("ConnectionFailed", B, 2, 1, o => o["failure"] = new JObject { ["stage"] = "Tunnel", ["reason"] = "VpnHandshakeTimeout" });
        var c1 = Ev("SubscriptionRequired", C, 1, null, o => o["failure"] = new JObject { ["reason"] = "SubscriptionRequired" });
        var d1 = Ev("ConnectionRequested", D, 1); var d2 = Ev("UserCancelled", D, 2, null, o => o["failure"] = new JObject { ["reason"] = "UserCancelled", ["userInitiated"] = true });
        var e1 = Ev("ConnectionRequested", E, 1);
        var loose = Ev("ApplicationStarted");

        // Out-of-order delivery plus a full re-send of every report (offline queue retry).
        var all = new[] { a3, b2, a1, e1, d2, c1, a2, b1, d1, loose };
        await SeedAsync(all.Select(r => (JObject)r.DeepClone()));
        await SeedAsync(all.Select(r => (JObject)r.DeepClone()));

        await using var db = NewDb();
        var s = await Analytics(db).GetSummaryAsync(new ClientDiagnosticQuery(), default);

        Assert.Equal(10, s.TotalReports);                 // duplicates not double counted
        Assert.Equal(5, s.LogicalSessions);
        Assert.Equal(1, s.EstablishedSessions);
        Assert.Equal(1, s.FailedSessions);
        Assert.Equal(1, s.PolicyRejectedSessions);
        Assert.Equal(1, s.CancelledSessions);
        Assert.Equal(1, s.IncompleteSessions);
        Assert.Equal(1, s.ReportsWithoutSession);
        Assert.Equal(1, s.ConnectionSuccessRate.Numerator);
        Assert.Equal(2, s.ConnectionSuccessRate.Denominator);   // cancelled/policy/incomplete excluded
        Assert.Equal(0.5, s.ConnectionSuccessRate.Rate);
        Assert.Contains(s.TopFailureReasons, x => x.Key == "TcpTimeout");
        Assert.DoesNotContain(s.TopFailureReasons, x => x.Key is "UserCancelled" or "SubscriptionRequired"); // not infrastructure
        Assert.True(s.Coverage.InstrumentedClientsOnly);
    }

    [SkippableFact]
    public async Task SessionDetail_OrdersBySequence_NotArrivalOrder()
    {
        var session = Guid.NewGuid();
        await SeedAsync([Ev("ConnectionEstablished", session, 3), Ev("ConnectionRequested", session, 1), Ev("ServerSelected", session, 2)]);
        await using var db = NewDb();
        var d = await Analytics(db).GetSessionAsync(session, default);
        Assert.NotNull(d);
        Assert.Equal("Established", d!.Outcome);
        Assert.Equal(new[] { "ConnectionRequested", "ServerSelected", "ConnectionEstablished" }, d.Events.Select(e => e.EventType).ToArray());
        Assert.Null(await Analytics(db).GetSessionAsync(Guid.NewGuid(), default));
    }

    [SkippableFact]
    public async Task RecoveryAndFailover_AreCountedPerSession()
    {
        Guid S1 = Guid.NewGuid(), S2 = Guid.NewGuid(), S3 = Guid.NewGuid(), S4 = Guid.NewGuid();
        await SeedAsync([
            Ev("ReconnectSucceeded", S1, 1, 1, o => o["recovery"] = new JObject { ["recovered"] = true, ["durationMs"] = 4000, ["sameServerAttempts"] = 1 }),
            Ev("ReconnectFailed", S2, 1, 1),
            Ev("FailoverSucceeded", S2, 2, 2, o => o["recovery"] = new JObject { ["recovered"] = true, ["originalServerId"] = 1, ["newServerId"] = 2, ["durationMs"] = 20000, ["alternativeServerAttempts"] = 1 }),
            Ev("FailoverFailed", S3, 1, 1), Ev("AllServersFailed", S3, 2), Ev("RecoveryBudgetExhausted", S3, 3),
            Ev("FailoverFailed", S3, 4, 1),                       // second failure in same session: still one session
            Ev("ReconnectSucceeded", S4, 1, 1)
        ]);
        await using var db = NewDb();
        var f = await Analytics(db).GetFailoverAsync(new ClientDiagnosticQuery(), default);
        Assert.Equal(4, f.SessionsWithRecoveryActivity);
        Assert.Equal(2, f.ReconnectSuccessRate.Numerator);  // S1, S4
        Assert.Equal(3, f.ReconnectSuccessRate.Denominator); // S1, S2, S4
        Assert.Equal(1, f.FailoverSuccessRate.Numerator);    // S2
        Assert.Equal(2, f.FailoverSuccessRate.Denominator);  // S2, S3
        Assert.Equal(1, f.AllServersFailed);
        Assert.Equal(1, f.RecoveryBudgetExhausted);
        Assert.Equal(12000, f.AvgRecoveryDurationMs);        // (4000 + 20000) / 2
    }

    [SkippableFact]
    public async Task Disconnections_AndDurationPercentiles()
    {
        var reports = new List<JObject>();
        for (var i = 1; i <= 100; i++)
            reports.Add(Ev("ConnectionLost", Guid.NewGuid(), 1, 1, o => o["connection"] = new JObject { ["serverId"] = 1, ["connectedDurationMs"] = i * 1000 }));
        reports.Add(Ev("UserDisconnected", Guid.NewGuid(), 1, 1, o => o["failure"] = new JObject { ["userInitiated"] = true }));
        await SeedAsync(reports);
        await using var db = NewDb();
        var s = await Analytics(db).GetSummaryAsync(new ClientDiagnosticQuery(), default);
        Assert.Equal(100, s.UnexpectedDisconnections);
        Assert.Equal(1, s.UserInitiatedDisconnections);
        Assert.Equal(50_000, s.ConnectedDurationP50Ms);
        Assert.Equal(95_000, s.ConnectedDurationP95Ms);
        Assert.Equal(99_000, s.ConnectedDurationP99Ms);
    }

    [SkippableFact]
    public async Task AttemptMetrics_UseDistinctAttempts_AndEstablishmentDuration()
    {
        var at = Guid.NewGuid();
        JObject Attempt(string type, Guid attempt, string result, long? ms) => Ev(type, Guid.NewGuid(), 1, 3, o =>
        {
            o["attemptId"] = attempt.ToString();
            o["attempts"] = new JArray(new JObject { ["attemptId"] = attempt.ToString(), ["serverId"] = 3, ["result"] = result, ["durationMs"] = ms });
        });
        await SeedAsync([Attempt("ConnectionEstablished", at, "Succeeded", 2000), Attempt("ConnectionEstablished", at, "Succeeded", 2000),
                         Attempt("ConnectionEstablished", Guid.NewGuid(), "Succeeded", 4000), Attempt("ConnectionAttemptFailed", Guid.NewGuid(), "Failed", 5000)]);
        await using var db = NewDb();
        var s = await Analytics(db).GetSummaryAsync(new ClientDiagnosticQuery(), default);
        Assert.Equal(3, s.DistinctAttempts);
        Assert.Equal(2, s.AttemptSuccessRate.Numerator);
        Assert.Equal(3, s.AttemptSuccessRate.Denominator);
        Assert.Equal(3000, s.AvgConnectionEstablishmentMs);
    }

    [SkippableFact]
    public async Task SampledSuccess_IsMarkedAsPotentiallyBiased()
    {
        await SeedAsync([Ev("ConnectionFailed", Guid.NewGuid(), 1, 1)]);
        await using var db = NewDb();
        var s = await Analytics(db, Options(o => o.Policy.SuccessfulSessionSampleRate = 0.25)).GetSummaryAsync(new ClientDiagnosticQuery(), default);
        Assert.True(s.Coverage.SuccessRateMayBeBiased);
        Assert.Equal(0.25, s.Coverage.SuccessfulSessionSampleRate);
    }

    // ------------- servers / availability -------------

    [SkippableFact]
    public async Task ServerStats_ForDeletedServer_StillWork_AndFewInstallationsNeverClassifyAsBlocked()
    {
        var reports = Enumerable.Range(0, 30).Select(_ => Ev("ConnectionAttemptFailed", Guid.NewGuid(), 1, 777, o =>
        {
            o["attemptId"] = Guid.NewGuid().ToString();
            o["failure"] = new JObject { ["stage"] = "TCP", ["reason"] = "TcpTimeout" };
        })).ToList();
        await SeedAsync(reports, installation: "install-single-1"); // a single installation
        await using var db = NewDb();
        var stats = await Analytics(db).GetServerAsync(777, new ClientDiagnosticQuery(), default);
        Assert.NotNull(stats);
        Assert.False(stats!.ServerExists);               // no VpnServers row: history survives
        Assert.Equal(30, stats.Failed);
        Assert.Equal(1, stats.DistinctInstallations);
        Assert.Equal(ClientDiagnosticWire.AvailabilityCategories.InsufficientData, stats.Availability.Category);
        Assert.Null(await Analytics(db).GetServerAsync(123456, new ClientDiagnosticQuery(), default));
    }

    [SkippableFact]
    public async Task ServerStats_ManyInstallations_HealthyAndDegraded()
    {
        async Task Seed(int server, int ok, int fail, string prefix)
        {
            for (var i = 0; i < ok + fail; i++)
            {
                var good = i < ok;
                await SeedAsync([Ev(good ? "ConnectionEstablished" : "ConnectionAttemptFailed", Guid.NewGuid(), 1, server, o =>
                {
                    o["attemptId"] = Guid.NewGuid().ToString();
                    if (!good) o["failure"] = new JObject { ["stage"] = "TLS", ["reason"] = "TlsHandshakeFailed" };
                })], installation: $"{prefix}-{i % 12:D2}-install");
            }
        }
        await Seed(10, 38, 2, "h"); await Seed(11, 20, 20, "d");
        await using var db = NewDb();
        var list = await Analytics(db).GetServersAsync(new ClientDiagnosticQuery(), default);
        Assert.Equal(ClientDiagnosticWire.AvailabilityCategories.Healthy, list.Items.Single(i => i.ServerId == 10).Availability.Category);
        Assert.Equal(ClientDiagnosticWire.AvailabilityCategories.Degraded, list.Items.Single(i => i.ServerId == 11).Availability.Category);
        Assert.Contains(list.Items.Single(i => i.ServerId == 11).FailureReasons, r => r.Key == "TlsHandshakeFailed");
    }

    [SkippableFact]
    public async Task ServerList_IsCappedToTheBusiestServers()
    {
        for (var server = 1; server <= 30; server++)
            for (var n = 0; n < (server <= 5 ? 3 : 1); n++)
                await SeedAsync([Ev("ConnectionEstablished", Guid.NewGuid(), 1, server, o => o["attemptId"] = Guid.NewGuid().ToString())]);
        await using var db = NewDb();
        var list = await Analytics(db).GetServersAsync(new ClientDiagnosticQuery(), default);
        Assert.Equal(25, list.Items.Count);
        Assert.All(Enumerable.Range(1, 5), id => Assert.Contains(list.Items, i => i.ServerId == id)); // busiest are always present
    }

    [SkippableFact]
    public async Task ServerStats_UseExistingServerMonitoring_ReadOnly()
    {
        await using (var seed = NewDb())
            await seed.Database.ExecuteSqlRawAsync($"INSERT INTO \"{ClientDiagnosticsDb.Schema}\".\"VpnServers\" VALUES (900, 'Frankfurt-1', false, true, true, false)");

        for (var i = 0; i < 60; i++)
            await SeedAsync([Ev("ConnectionAttemptFailed", Guid.NewGuid(), 1, 900, o =>
            {
                o["attemptId"] = Guid.NewGuid().ToString();
                o["failure"] = new JObject { ["stage"] = "TCP", ["reason"] = "TcpTimeout" };
            })], installation: $"fra-install-{i % 15:D2}-x");

        await using var db = NewDb();
        var stats = (await Analytics(db).GetServerAsync(900, new ClientDiagnosticQuery(), default))!;
        Assert.True(stats.ServerExists);
        Assert.Equal("Frankfurt-1", stats.ServerName);
        Assert.Equal(ClientDiagnosticWire.AvailabilityCategories.PossibleServerFailure, stats.Availability.Category);
        Assert.NotEqual("High", stats.Availability.Confidence);
        // Observational: the server row is untouched.
        Assert.Equal(false, await db.Database.SqlQueryRaw<bool>($"SELECT \"IsOnline\" AS \"Value\" FROM \"{ClientDiagnosticsDb.Schema}\".\"VpnServers\" WHERE \"Id\"=900").SingleAsync());
    }

    // ------------- breakdowns, filters, bounds -------------

    [SkippableFact]
    public async Task Filters_Versions_Networks_Failures_TimeSeries()
    {
        await SeedAsync([
            Ev("ConnectionEstablished", Guid.NewGuid(), 1, 1, o => { o["network"] = new JObject { ["type"] = "WiFi" }; }),
            Ev("ConnectionFailed", Guid.NewGuid(), 1, 1, o => { o["network"] = new JObject { ["type"] = "Cellular", ["backendAvailable"] = false }; o["failure"] = new JObject { ["stage"] = "TCP", ["reason"] = "TcpTimeout" }; }),
            Ev("ConnectionFailed", Guid.NewGuid(), 1, 1, o => { o["client"]!["version"] = "1.0.14"; o["network"] = new JObject { ["type"] = "Cellular" }; o["failure"] = new JObject { ["stage"] = "TCP", ["reason"] = "TcpTimeout" }; }),
        ]);
        await using var db = NewDb();
        var a = Analytics(db);

        Assert.Equal(1, (await a.GetSummaryAsync(new() { ClientVersion = "1.0.14" }, default)).FailedSessions);
        Assert.Equal(2, (await a.GetSummaryAsync(new() { NetworkType = "Cellular" }, default)).FailedSessions);
        Assert.Equal(3, (await a.GetSummaryAsync(new() { Platform = "Android" }, default)).TotalReports);
        Assert.Equal(0, (await a.GetSummaryAsync(new() { Platform = "Windows" }, default)).TotalReports);
        Assert.Equal(3, (await a.GetSummaryAsync(new() { Platform = " android " }, default)).TotalReports); // casing/whitespace tolerant
        Assert.Equal(1, (await a.GetSummaryAsync(new() { Country = "de" }, default)).EstablishedSessions);

        var versions = await a.GetVersionsAsync(new(), default);
        Assert.Equal(2, versions.Items.Count);
        Assert.Equal(1.0, versions.Items.Single(v => v.ClientVersion == "1.0.14").FailureRate);

        var nets = await a.GetNetworkAvailabilityAsync(new(), default);
        Assert.Equal(1, nets.Items.Single(n => n.NetworkType == "Cellular").BackendUnreachableReports);

        var failures = await a.GetFailuresAsync(new(), default);
        Assert.Equal(2, failures.ByReason.Single(r => r.Key == "TcpTimeout").Count);
        Assert.Equal(2, failures.ByStage.Single(r => r.Key == "TCP").Count);

        var hourly = await a.GetTimeSeriesAsync(new(), default);
        Assert.Equal("Hour", hourly.Bucket);
        Assert.Equal(3, hourly.Points.Sum(p => p.Reports));
        Assert.Equal(2, hourly.Points.Sum(p => p.Failures));
        Assert.Equal("Day", (await a.GetTimeSeriesAsync(new() { Bucket = "day" }, default)).Bucket);
    }

    [SkippableFact]
    public async Task Reports_ArePaged_AndPageSizeIsBounded_AndRangeIsLimited()
    {
        await SeedAsync(Enumerable.Range(0, 7).Select(_ => Ev("NetworkLost")));
        await using var db = NewDb();
        var a = Analytics(db, Options(o => o.AdminMaxPageSize = 5));
        var page = await a.GetReportsAsync(new() { Page = 2, PageSize = 1000 }, default);
        Assert.Equal(5, page.PageSize);
        Assert.Equal(7, page.Total);
        Assert.Equal(2, page.Items.Count);

        await Assert.ThrowsAsync<ClientDiagnosticsRangeException>(() => a.GetSummaryAsync(new() { FromUtc = Now.AddDays(-200), ToUtc = Now }, default));
        await Assert.ThrowsAsync<ClientDiagnosticsRangeException>(() => a.GetSummaryAsync(new() { FromUtc = Now, ToUtc = Now.AddDays(-1) }, default));
        await Assert.ThrowsAsync<ClientDiagnosticsRangeException>(() => a.GetTimeSeriesAsync(new() { FromUtc = Now.AddDays(-20), ToUtc = Now, Bucket = "hour" }, default));

        var one = await a.GetReportAsync(page.Items[0].Id, default);
        Assert.NotNull(one);
        Assert.Null(await a.GetReportAsync(long.MaxValue, default));
    }

    // ------------- retention -------------

    private sealed class SqlCapture : DbCommandInterceptor
    {
        public ConcurrentBag<string> Deletes { get; } = [];
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData e, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (command.CommandText.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)) Deletes.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command, e, result, ct);
        }
    }

    [SkippableFact]
    public async Task Retention_DeletesOnlyExpired_InBatches_AndOnlyDiagnosticsTables()
    {
        // Ingested "40 days ago" (receipt time), still inside the age window of that moment.
        var old = new FixedTime(Now.AddDays(-40));
        await SeedAsync(Enumerable.Range(0, 25).Select(i => Report(occurred: Now.AddDays(-40).AddMinutes(-1), edit: o =>
        {
            o["attemptId"] = Guid.NewGuid().ToString();
            o["connection"] = new JObject { ["serverId"] = 1 };
            o["eventType"] = "ConnectionEstablished";
        })), time: old, options: Options(o => o.MaxReportAgeDays = 60));
        await SeedAsync(Enumerable.Range(0, 5).Select(_ => Report()));  // fresh

        var capture = new SqlCapture();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(pg.ConnectionString!).AddInterceptors(capture)
            .ConfigureWarnings(b => b.Ignore(RelationalEventId.PendingModelChangesWarning)).Options;
        await using (var db = new ApplicationDbContext(options, ClientDiagnosticsDb.Config()))
        {
            var cfg = Options(o => { o.Retention.BatchSize = 10; o.Retention.PauseBetweenBatchesMs = 0; });
            var svc = new ClientDiagnosticsRetentionService(db, Settings(cfg), Moq.Mock.Of<IClientDiagnosticsMetrics>(), new FixedTime(Now), NullLogger<ClientDiagnosticsRetentionService>.Instance);
            var result = await svc.CleanupAsync(default);
            Assert.Equal(25, result.ReportsDeleted);
            Assert.Equal(25, result.AttemptsDeleted);
            Assert.True(result.Completed);
            Assert.True(result.Batches >= 3);

            // Safe to run again (restart): nothing left to do.
            Assert.Equal(0, (await svc.CleanupAsync(default)).ReportsDeleted);
        }

        Assert.All(capture.Deletes, sql => Assert.True(
            sql.Contains("\"ClientDiagnosticReports\"") || sql.Contains("\"ClientConnectionAttempts\"") ||
            sql.Contains("\"ClientDiagnosticServerAvailabilitySnapshots\""), sql));
        await using var check = NewDb();
        Assert.Equal(5, await check.ClientDiagnosticReports.CountAsync());
    }

    [SkippableFact]
    public async Task Retention_WhenDisabled_DeletesNothing_AndCancellationIsHonored()
    {
        await SeedAsync([Report(occurred: Now.AddDays(-40).AddMinutes(-1))], time: new FixedTime(Now.AddDays(-40)), options: Options(o => o.MaxReportAgeDays = 60));
        await using var db = NewDb();
        var disabled = new ClientDiagnosticsRetentionService(db, Settings(Options(o => o.Retention.CleanupEnabled = false)), Moq.Mock.Of<IClientDiagnosticsMetrics>(), new FixedTime(Now), NullLogger<ClientDiagnosticsRetentionService>.Instance);
        Assert.Equal(0, (await disabled.CleanupAsync(default)).ReportsDeleted);

        var enabled = new ClientDiagnosticsRetentionService(db, Settings(Options()), Moq.Mock.Of<IClientDiagnosticsMetrics>(), new FixedTime(Now), NullLogger<ClientDiagnosticsRetentionService>.Instance);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enabled.CleanupAsync(cts.Token));
        Assert.Equal(1, await db.ClientDiagnosticReports.CountAsync());
    }

    // ------------- migration -------------

    [SkippableFact]
    public async Task Migration_Down_RemovesOnlyNewTables_AndUpIsRepeatable()
    {
        var name = "cd_mig_" + Guid.NewGuid().ToString("N");
        var admin = Environment.GetEnvironmentVariable(ClientDiagnosticsDb.AdminEnv)!;
        await using (var c = new NpgsqlConnection(admin)) { await c.OpenAsync(); await new NpgsqlCommand($"CREATE DATABASE \"{name}\"", c).ExecuteNonQueryAsync(); }
        try
        {
            var cs = new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false }.ConnectionString;
            await using var db = ClientDiagnosticsDb.NewPgContext(cs);
            await db.Database.ExecuteSqlRawAsync($"CREATE SCHEMA \"{ClientDiagnosticsDb.Schema}\"");
            await db.Database.ExecuteSqlRawAsync($"CREATE TABLE \"{ClientDiagnosticsDb.Schema}\".\"VpnServers\" (\"Id\" int primary key)");
            await db.Database.ExecuteSqlRawAsync($"INSERT INTO \"{ClientDiagnosticsDb.Schema}\".\"VpnServers\" VALUES (1)");

            var migrator = db.GetService<IMigrator>();
            var up = migrator.GenerateScript(ClientDiagnosticsDb.PreviousMigration, ClientDiagnosticsDb.ThisMigration, MigrationsSqlGenerationOptions.NoTransactions);
            var down = migrator.GenerateScript(ClientDiagnosticsDb.ThisMigration, ClientDiagnosticsDb.PreviousMigration, MigrationsSqlGenerationOptions.NoTransactions);

            async Task<long> Tables() => await db.Database.SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM information_schema.tables WHERE table_schema = {0} AND table_name LIKE 'Client%'", ClientDiagnosticsDb.Schema).SingleAsync();

            await PgDatabaseFixture.RunScriptAsync(db, up);
            Assert.Equal(3, await Tables());
            await PgDatabaseFixture.RunScriptAsync(db, down);
            Assert.Equal(0, await Tables());
            await PgDatabaseFixture.RunScriptAsync(db, up);
            Assert.Equal(3, await Tables());

            // Existing data is untouched by up/down/up.
            Assert.Equal(1, await db.Database.SqlQueryRaw<long>($"SELECT count(*) AS \"Value\" FROM \"{ClientDiagnosticsDb.Schema}\".\"VpnServers\"").SingleAsync());
        }
        finally
        {
            await using var c = new NpgsqlConnection(admin);
            await c.OpenAsync();
            await new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", c).ExecuteNonQueryAsync();
        }
    }

    [SkippableFact]
    public async Task MigrationScript_IsPurelyAdditive()
    {
        await using var db = NewDb();
        var up = db.GetService<IMigrator>().GenerateScript(ClientDiagnosticsDb.PreviousMigration, ClientDiagnosticsDb.ThisMigration);
        var statements = up.Split(";\n").Select(s => s.Trim()).Where(s => s.StartsWith("CREATE", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("ALTER", StringComparison.OrdinalIgnoreCase) || s.StartsWith("DROP", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) || s.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase));
        foreach (var s in statements)
        {
            Assert.StartsWith("CREATE", s, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Client", s);   // only new objects
        }
    }
}

public class ClientDiagnosticsModelTests
{
    [Fact]
    public void NewTables_HaveNoForeignKeysToExistingBusinessTables_AndNothingPointsToThem()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql("Host=x").Options, ClientDiagnosticsDb.Config());
        var diagnostics = new[] { typeof(Models.ClientDiagnosticReport), typeof(Models.ClientConnectionAttempt) };
        foreach (var entity in db.Model.GetEntityTypes())
        {
            foreach (var fk in entity.GetForeignKeys())
            {
                var declaring = diagnostics.Contains(entity.ClrType);
                var principal = diagnostics.Contains(fk.PrincipalEntityType.ClrType);
                Assert.True(declaring == principal, $"Unexpected FK {entity.ClrType.Name} -> {fk.PrincipalEntityType.ClrType.Name}");
            }
        }
        var attemptFk = db.Model.FindEntityType(typeof(Models.ClientConnectionAttempt))!.GetForeignKeys().Single();
        Assert.Equal(DeleteBehavior.Cascade, attemptFk.DeleteBehavior); // inside the diagnostics tables only
    }

    [Fact]
    public void ReportIdIndex_IsUnique()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql("Host=x").Options, ClientDiagnosticsDb.Config());
        var idx = db.Model.FindEntityType(typeof(Models.ClientDiagnosticReport))!.GetIndexes().Single(i => i.Properties.Count == 1 && i.Properties[0].Name == "ReportId");
        Assert.True(idx.IsUnique);
    }
}
