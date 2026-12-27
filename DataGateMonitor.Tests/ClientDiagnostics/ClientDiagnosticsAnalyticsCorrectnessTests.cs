using DataGateMonitor.SharedModels.ClientDiagnostics;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>Aggregate correctness on PostgreSQL: complete totals, session semantics, event vs session counts, filters, query counts.</summary>
public class ClientDiagnosticsAnalyticsCorrectnessTests(PgDatabaseFixture pg) : ClientDiagnosticsPgTestBase(pg), IClassFixture<PgDatabaseFixture>
{
    private async Task<ClientDiagnosticSummaryDto> SummaryAsync(DateTimeOffset? from = null, DateTimeOffset? to = null, ClientDiagnosticQuery? q = null)
    {
        await using var db = NewDb();
        q ??= new ClientDiagnosticQuery();
        q.FromUtc ??= from;
        q.ToUtc ??= to;
        return await Analytics(db).GetSummaryAsync(q, default);
    }

    // ---------- top-N must never distort totals ----------

    [SkippableFact]
    public async Task ServerEvidence_UsesTheCompleteData_NotTheTopN()
    {
        await AddServerAsync(3);
        // 100 failures from one ASN + 100 more, each from a different ASN (101 distinct ASNs in total).
        for (var i = 0; i < 100; i++)
            await RawFailedAttemptAsync(3, 5000, i % 2 == 0 ? "DE" : "NL", $"inst-{i % 15:D2}", Now.AddHours(-1));
        for (var i = 0; i < 100; i++)
            await RawFailedAttemptAsync(3, 6000 + i, "FR", $"inst-{i % 15:D2}", Now.AddHours(-1));

        await using var db = NewDb();
        var s = (await Analytics(db).GetServerAsync(3, new ClientDiagnosticQuery(), default))!;

        Assert.Equal(101, s.DistinctAsns);                    // more than the old Take(50) could ever show
        Assert.Equal(200, s.FailuresWithAsn);                 // total over all ASNs, not the sum of the top 50
        Assert.Equal(0.5, s.TopFailureAsnShare!.Value, 6);    // 100 of 200
        Assert.Equal(3, s.DistinctCountries);
        Assert.Equal(200, s.FailuresWithCountry);
        Assert.Equal(10, s.TopFailureAsns.Count);             // only the OUTPUT is cut
        Assert.Equal("5000", s.TopFailureAsns[0].Key);
        Assert.Equal(100, s.TopFailureAsns[0].Count);
        Assert.Equal(15, s.DistinctInstallations);
    }

    [SkippableFact]
    public async Task ServerList_IsIdenticalToThePerServerView()
    {
        await AddServerAsync(1); await AddServerAsync(2, deleted: true);
        await SeedAttemptsAsync(1, ok: 30, fail: 10, Now.AddHours(-2));
        await SeedAttemptsAsync(2, ok: 5, fail: 25, Now.AddHours(-2), prefix: "other");
        await SeedAttemptsAsync(3, ok: 20, fail: 0, Now.AddHours(-2), prefix: "third");

        await using var db = NewDb();
        var svc = Analytics(db);
        var list = await svc.GetServersAsync(new ClientDiagnosticQuery(), default);
        Assert.Equal([1, 2, 3], list.Items.Select(i => i.ServerId).OrderBy(i => i));

        foreach (var item in list.Items)
        {
            var single = (await svc.GetServerAsync(item.ServerId, new ClientDiagnosticQuery(), default))!;
            Assert.Equal(single.Attempts, item.Attempts);
            Assert.Equal(single.Failed, item.Failed);
            Assert.Equal(single.DistinctInstallations, item.DistinctInstallations);
            Assert.Equal(single.Availability.Category, item.Availability.Category);
            Assert.Equal(single.ServerExists, item.ServerExists);
        }
        Assert.False(list.Items.Single(i => i.ServerId == 2).ServerExists);   // deleted server: stats kept, no name
        Assert.Null(list.Items.Single(i => i.ServerId == 2).ServerName);
        Assert.False(list.Items.Single(i => i.ServerId == 3).ServerExists);   // never existed (reports reference it)
        Assert.Equal(40, list.Items.Single(i => i.ServerId == 1).Attempts);
    }

    [SkippableFact]
    public async Task ServerList_PreservesFilters()
    {
        await AddServerAsync(1);
        await SeedAsync([Ev("ConnectionEstablished", Guid.NewGuid(), 1, 1, o => o["attemptId"] = Guid.NewGuid().ToString())]);
        await SeedAsync([Ev("ConnectionAttemptFailed", Guid.NewGuid(), 1, 1, o =>
        {
            o["attemptId"] = Guid.NewGuid().ToString();
            o["client"]!["platform"] = "Windows";
            o["failure"] = new JObject { ["stage"] = "TCP", ["reason"] = "TcpTimeout" };
        })]);

        await using var db = NewDb();
        var android = (await Analytics(db).GetServersAsync(new() { Platform = "android" }, default)).Items.Single();
        Assert.Equal((1, 0), (android.Succeeded, android.Failed));
        var windows = (await Analytics(db).GetServersAsync(new() { Platform = "Windows" }, default)).Items.Single();
        Assert.Equal((0, 1), (windows.Succeeded, windows.Failed));
        Assert.Empty((await Analytics(db).GetServersAsync(new() { Platform = "macOS" }, default)).Items);
    }

    [SkippableFact]
    public async Task ServerListQueryCount_DoesNotDependOnTheNumberOfServers()
    {
        async Task<int> CountAsync()
        {
            var counter = new CommandCounter();
            await using var db = NewCountingDb(counter);
            await Analytics(db).GetServersAsync(new ClientDiagnosticQuery(), default);
            return counter.Count;
        }

        for (var s = 1; s <= 3; s++) await SeedAttemptsAsync(s, ok: 6, fail: 4, Now.AddHours(-2), prefix: $"a{s}");
        var few = await CountAsync();
        for (var s = 4; s <= 20; s++) await SeedAttemptsAsync(s, ok: 6, fail: 4, Now.AddHours(-2), prefix: $"b{s}");
        var many = await CountAsync();

        Assert.Equal(few, many);
        Assert.InRange(many, 1, 14);
    }

    // ---------- session semantics ----------

    [SkippableFact]
    public async Task SessionsSpanningTheRangeBoundary_AreJudgedOnAllTheirReports_AndCountedOnce()
    {
        var from = Now.AddHours(-10);
        var to = Now.AddHours(-2);
        var before = Guid.NewGuid(); var straddling = Guid.NewGuid(); var failed = Guid.NewGuid();
        await SeedAsync([
            // starts BEFORE the range, outcome inside it: belongs to the previous range
            Ev("ConnectionRequested", before, 1, 1, at: from.AddHours(-1)),
            Ev("ConnectionEstablished", before, 2, 1, at: from.AddHours(1)),
            // starts inside, outcome arrives AFTER the range end: still an established session of this range
            Ev("ConnectionRequested", straddling, 1, 1, at: to.AddHours(-1)),
            Ev("ConnectionEstablished", straddling, 2, 1, at: to.AddHours(1)),
            // plain failure inside
            Ev("ConnectionRequested", failed, 1, 1, at: from.AddHours(2)),
            Ev("ConnectionFailed", failed, 2, 1, at: from.AddHours(2), edit: o => o["failure"] = new JObject { ["stage"] = "TCP", ["reason"] = "TcpTimeout" }),
        ]);

        var s = await SummaryAsync(from, to);
        Assert.Equal(2, s.LogicalSessions);
        Assert.Equal(1, s.EstablishedSessions);
        Assert.Equal(1, s.FailedSessions);
        Assert.Equal(1, s.ConnectionSuccessRate.Numerator);
        Assert.Equal(2, s.ConnectionSuccessRate.Denominator);

        // The previous range owns the session that started in it; nothing is counted twice across consecutive ranges.
        var previous = await SummaryAsync(from.AddHours(-8), from);
        Assert.Equal(1, previous.LogicalSessions);
        Assert.Equal(1, previous.EstablishedSessions);
    }

    [SkippableFact]
    public async Task ReconnectCycles_AreCountedAsEvents_AndSeparatelyAsSessions()
    {
        var s1 = Guid.NewGuid();
        var recovery = (Action<JObject>)(o => o["recovery"] = new JObject { ["recovered"] = true, ["durationMs"] = 4000 });
        await SeedAsync([
            Ev("ConnectionEstablished", s1, 1, 1),
            Ev("ConnectionLost", s1, 2, 1),
            Ev("ReconnectFailed", s1, 3, 1),
            Ev("ReconnectSucceeded", s1, 4, 1, recovery),
            Ev("ConnectionLost", s1, 5, 1),
            Ev("ReconnectSucceeded", s1, 6, 1, recovery),
        ]);

        var s = await SummaryAsync();
        Assert.Equal(2, s.UnexpectedDisconnectEvents);          // events
        Assert.Equal(1, s.UnexpectedDisconnections);            // sessions affected
        Assert.Equal(3, s.ReconnectEvents);
        Assert.Equal(1, s.SessionsRecovered);
        Assert.Equal((1, 1), (s.ReconnectSuccessRate.Numerator, s.ReconnectSuccessRate.Denominator));
        Assert.Equal(1, s.EstablishedSessions);
        Assert.Equal(1, s.SessionsEstablishedAfterFailure);     // a reconnect failure happened before the final recovery
    }

    [SkippableFact]
    public async Task FailoverAfterAnInitialFailure_IsEstablished_AndPerServerStatsSeeBothServers()
    {
        await AddServerAsync(1); await AddServerAsync(2);
        var s1 = Guid.NewGuid();
        await SeedAsync([
            Ev("ConnectionAttemptFailed", s1, 1, 1, o =>
            {
                o["attemptId"] = Guid.NewGuid().ToString();
                o["failure"] = new JObject { ["stage"] = "TLS", ["reason"] = "TlsHandshakeFailed" };
            }),
            Ev("FailoverSucceeded", s1, 2, 2, o => o["recovery"] = new JObject { ["recovered"] = true, ["originalServerId"] = 1, ["newServerId"] = 2 }),
            Ev("ConnectionEstablished", s1, 3, 2, o => o["attemptId"] = Guid.NewGuid().ToString()),
        ], installation: "install-failover-00");

        var summary = await SummaryAsync();
        Assert.Equal(1, summary.LogicalSessions);
        Assert.Equal(1, summary.EstablishedSessions);
        Assert.Equal(0, summary.FailedSessions);                 // the early failure is not a failed session
        Assert.Equal(1, summary.SessionsEstablishedAfterFailure);
        Assert.Equal(1, summary.SessionsRecovered);

        await using var db = NewDb();
        var servers = (await Analytics(db).GetServersAsync(new ClientDiagnosticQuery(), default)).Items.ToDictionary(i => i.ServerId);
        Assert.Equal((0, 1), (servers[1].Succeeded, servers[1].Failed));
        Assert.Equal((1, 0), (servers[2].Succeeded, servers[2].Failed));
        Assert.Equal(1, servers[1].FailoverAwayCount);
        Assert.Equal(1, servers[2].FailoverSucceededToThisServer);
    }

    [SkippableFact]
    public async Task PolicyEvent_AfterAnEstablishedConnection_IsVisibleSeparately()
    {
        var s1 = Guid.NewGuid(); var s2 = Guid.NewGuid(); var s3 = Guid.NewGuid();
        await SeedAsync([
            Ev("ConnectionEstablished", s1, 1, 1), Ev("QuotaExceeded", s1, 2, 1),              // connected, then cut off by quota
            Ev("ConnectionRequested", s2, 1, 1), Ev("SubscriptionRequired", s2, 2, 1),          // never connected: policy
            Ev("ConnectionRequested", s3, 1, 1), Ev("UserCancelled", s3, 2, 1),                  // cancelled
        ]);

        var s = await SummaryAsync();
        Assert.Equal(3, s.LogicalSessions);
        Assert.Equal(1, s.EstablishedSessions);
        Assert.Equal(1, s.PolicyRejectedSessions);               // only the one that never connected
        Assert.Equal(2, s.SessionsWithPolicyEvent);              // both that saw a policy event
        Assert.Equal(1, s.CancelledSessions);
        Assert.Equal(0, s.FailedSessions);
        Assert.Equal((1, 1), (s.ConnectionSuccessRate.Numerator, s.ConnectionSuccessRate.Denominator));  // policy + cancelled excluded
    }

    [SkippableFact]
    public async Task PartialTelemetry_MissingInstallationAndServer_IsCountedWithoutBreakingAnything()
    {
        var s1 = Guid.NewGuid();
        await SeedAsync([Ev("ConnectionRequested", s1, 1), Ev("ConnectionFailed", s1, 2, edit: o => o["failure"] = new JObject { ["reason"] = "TcpTimeout" })]);

        var s = await SummaryAsync();
        Assert.Equal(2, s.TotalReports);
        Assert.Equal(0, s.DistinctInstallations);
        Assert.Equal(1, s.FailedSessions);

        await using var db = NewDb();
        Assert.Empty((await Analytics(db).GetServersAsync(new ClientDiagnosticQuery(), default)).Items);
        Assert.NotNull(await Analytics(db).GetFailuresAsync(new ClientDiagnosticQuery(), default));
    }

    [SkippableFact]
    public async Task DelayedOfflineReports_AreBucketedByWhenTheyHappened_NotWhenTheyArrived()
    {
        var old = Now.AddDays(-3);
        await SeedAsync([Ev("ConnectionEstablished", Guid.NewGuid(), 1, 1, at: old)]);

        await using var db = NewDb();
        var series = await Analytics(db).GetTimeSeriesAsync(new ClientDiagnosticQuery { FromUtc = Now.AddDays(-4), ToUtc = Now, Bucket = "day" }, default);
        Assert.Single(series.Points);
        Assert.Equal(old.UtcDateTime.Date, series.Points[0].BucketStartUtc.UtcDateTime.Date);
    }

    [SkippableFact]
    public async Task SampledSuccessfulSessions_AreFlaggedAsPossiblyBiased()
    {
        await SeedAsync([Ev("ConnectionEstablished", Guid.NewGuid(), 1, 1)]);
        await using var db = NewDb();
        var s = await Analytics(db, Options(o => o.Policy.SuccessfulSessionSampleRate = 0.1)).GetSummaryAsync(new ClientDiagnosticQuery(), default);
        Assert.True(s.Coverage.SuccessRateMayBeBiased);
        Assert.Contains("under-reported", s.Coverage.Note);
    }
}
