using System.Reflection;
using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;
using S = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.IngestStatuses;

namespace DataGateMonitor.Tests.ClientDiagnostics;

internal static class UniqueKinds
{
    /// <summary>Calls the internal classifier (the test project has no InternalsVisibleTo) and returns the enum name.</summary>
    public static string Classify(DbUpdateException ex) =>
        typeof(ClientDiagnosticsIngestService).GetMethod("ClassifyUnique", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [ex])!.ToString()!;
}

/// <summary>AttemptId is unique in the database (partial unique index); collisions are resolved per attempt, never per report.</summary>
public class ClientDiagnosticsAttemptIdempotencyTests(PgDatabaseFixture pg) : IClassFixture<PgDatabaseFixture>, IAsyncLifetime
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

    private static JObject WithAttempts(params Guid?[] attemptIds) => Report(edit: o =>
    {
        o["attempts"] = new JArray(attemptIds.Select(id => (JToken)new JObject
        {
            ["attemptId"] = id?.ToString(), ["serverId"] = 5, ["result"] = "Failed", ["stage"] = "TCP", ["reason"] = "TcpTimeout"
        }));
    });

    private async Task<ClientDiagnosticBatchResponse> SendAsync(params JObject[] reports)
    {
        await using var db = NewDb();
        return await ClientDiagnosticsDb.Ingest(db).IngestAsync(reports, Anon, default);
    }

    [SkippableFact]
    public async Task ConcurrentReportsSharingOneAttemptId_AreAllStored_AndTheAttemptOnce()
    {
        var shared = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => SendAsync(WithAttempts(shared)))));

        Assert.All(results, r => Assert.Equal(S.Accepted, r.Results.Single().Status));
        await using var db = NewDb();
        Assert.Equal(16, await db.ClientDiagnosticReports.CountAsync());
        Assert.Equal(1, await db.ClientConnectionAttempts.CountAsync(a => a.AttemptId == shared));
    }

    [SkippableFact]
    public async Task ConcurrentOverlappingBatches_LoseNoReport_AndStoreEachAttemptOnce()
    {
        var pool = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToArray();
        var rnd = new Random(7);
        var batches = Enumerable.Range(0, 8).Select(_ =>
            Enumerable.Range(0, 5).Select(_ => WithAttempts(pool.OrderBy(_ => rnd.Next()).Take(3).Select(g => (Guid?)g).ToArray())).ToArray()).ToArray();

        var results = await Task.WhenAll(batches.Select(b => Task.Run(() => SendAsync(b))));

        Assert.All(results.SelectMany(r => r.Results), r => Assert.Equal(S.Accepted, r.Status));
        await using var db = NewDb();
        Assert.Equal(40, await db.ClientDiagnosticReports.CountAsync());
        var stored = await db.ClientConnectionAttempts.Select(a => a.AttemptId).ToListAsync();
        Assert.Equal(stored.Count, stored.Distinct().Count());
        Assert.True(stored.Count <= pool.Length);
    }

    [SkippableFact]
    public async Task NewReportContainingAnAlreadyKnownAttempt_IsStored_WithoutThatAttempt()
    {
        var known = Guid.NewGuid();
        var other = Guid.NewGuid();
        await SendAsync(WithAttempts(known));
        var second = await SendAsync(WithAttempts(known, other));

        Assert.Equal(S.Accepted, second.Results.Single().Status);
        await using var db = NewDb();
        Assert.Equal(2, await db.ClientDiagnosticReports.CountAsync());
        Assert.Equal(2, await db.ClientConnectionAttempts.CountAsync());           // known once + other once
        Assert.Equal(1, await db.ClientConnectionAttempts.CountAsync(a => a.AttemptId == other));
    }

    [SkippableFact]
    public async Task AttemptsWithoutAnId_AreNeverDeduplicated()
    {
        await SendAsync(WithAttempts(null, null, null));
        await SendAsync(WithAttempts(null, null));
        await using var db = NewDb();
        Assert.Equal(5, await db.ClientConnectionAttempts.CountAsync(a => a.AttemptId == null));
    }

    [SkippableFact]
    public async Task SameAttemptTwiceInsideOneReport_IsStoredOnce()
    {
        var id = Guid.NewGuid();
        var res = await SendAsync(WithAttempts(id, id));
        Assert.Equal(S.Accepted, res.Results.Single().Status);
        await using var db = NewDb();
        Assert.Equal(1, await db.ClientConnectionAttempts.CountAsync());
    }

    [SkippableFact]
    public async Task DatabaseClassifiesTheViolatedRule_NotJustAny23505()
    {
        var attempt = Guid.NewGuid();
        var reportId = Guid.NewGuid();
        await using (var seed = NewDb())
        {
            var r = new ClientDiagnosticReport { ReportId = reportId, Platform = "Android", ClientVersion = "1", EventType = "X", Severity = "Info", OccurredAtUtc = Now, ReceivedAtUtc = Now };
            r.Attempts.Add(new ClientConnectionAttempt { AttemptId = attempt, Result = "Failed", OccurredAtUtc = Now, ReceivedAtUtc = Now });
            seed.ClientDiagnosticReports.Add(r);
            await seed.SaveChangesAsync();
        }

        await using (var db = NewDb())
        {
            var r = new ClientDiagnosticReport { ReportId = Guid.NewGuid(), Platform = "Android", ClientVersion = "1", EventType = "X", Severity = "Info", OccurredAtUtc = Now, ReceivedAtUtc = Now };
            r.Attempts.Add(new ClientConnectionAttempt { AttemptId = attempt, Result = "Failed", OccurredAtUtc = Now, ReceivedAtUtc = Now });
            db.ClientDiagnosticReports.Add(r);
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("Attempt", UniqueKinds.Classify(ex));
        }

        await using (var db = NewDb())
        {
            db.ClientDiagnosticReports.Add(new ClientDiagnosticReport { ReportId = reportId, Platform = "Android", ClientVersion = "1", EventType = "X", Severity = "Info", OccurredAtUtc = Now, ReceivedAtUtc = Now });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("Report", UniqueKinds.Classify(ex));
        }
    }
}

/// <summary>Classification without a server (SQLite).</summary>
public class ClientDiagnosticsUniqueClassificationTests : IAsyncLifetime
{
    private Microsoft.Data.Sqlite.SqliteConnection _conn = null!;
    private ApplicationDbContext _db = null!;

    public async Task InitializeAsync() => (_conn, _db) = await ClientDiagnosticsDb.CreateSqliteAsync();

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _conn.DisposeAsync();
    }

    private static ClientDiagnosticReport NewReport(Guid? id = null) =>
        new() { ReportId = id ?? Guid.NewGuid(), Platform = "Android", ClientVersion = "1", EventType = "X", Severity = "Info", OccurredAtUtc = Now, ReceivedAtUtc = Now };

    [Fact]
    public async Task DuplicateReportId_IsClassifiedAsReport()
    {
        var id = Guid.NewGuid();
        _db.ClientDiagnosticReports.Add(NewReport(id));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        _db.ClientDiagnosticReports.Add(NewReport(id));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveChangesAsync());
        Assert.Equal("Report", UniqueKinds.Classify(ex));
    }

    [Fact]
    public async Task DuplicateAttemptId_IsClassifiedAsAttempt_AndNeverAsReport()
    {
        var attempt = Guid.NewGuid();
        var first = NewReport();
        first.Attempts.Add(new ClientConnectionAttempt { AttemptId = attempt, Result = "Failed", OccurredAtUtc = Now, ReceivedAtUtc = Now });
        _db.ClientDiagnosticReports.Add(first);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var second = NewReport();
        second.Attempts.Add(new ClientConnectionAttempt { AttemptId = attempt, Result = "Failed", OccurredAtUtc = Now, ReceivedAtUtc = Now });
        _db.ClientDiagnosticReports.Add(second);
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveChangesAsync());
        Assert.Equal("Attempt", UniqueKinds.Classify(ex));
    }

    [Fact]
    public void NonUniqueErrors_AreNotClassified()
    {
        Assert.Equal("None", UniqueKinds.Classify(new DbUpdateException("boom", new InvalidOperationException("x"))));
    }

    [Fact]
    public async Task DuplicateAttemptsInsideOneStoredReport_AreDroppedBeforeInsert_SoTheReportIsAccepted()
    {
        var id = Guid.NewGuid();
        var report = Report(edit: o => o["attempts"] = new JArray(
            new JObject { ["attemptId"] = id.ToString(), ["result"] = "Failed" },
            new JObject { ["attemptId"] = id.ToString(), ["result"] = "Succeeded" }));
        var res = await ClientDiagnosticsDb.Ingest(_db).IngestAsync([report], new ClientDiagnosticsIngestContext(null, null), default);
        Assert.Equal(S.Accepted, res.Results.Single().Status);
        Assert.Equal(1, await _db.ClientConnectionAttempts.CountAsync());
    }
}
