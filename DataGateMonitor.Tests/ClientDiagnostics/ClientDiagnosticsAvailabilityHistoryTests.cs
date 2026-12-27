using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.Services.BackgroundServices;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;
using A = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.AvailabilityCategories;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>Pure evaluation of stored availability history (no database).</summary>
public class ClientDiagnosticsServerHistoryTests
{
    private static readonly ClientDiagnosticsAvailabilityOptions O = new();
    private static readonly DateTimeOffset Day0 = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Day0.AddDays(5);

    private static ClientDiagnosticServerAvailabilitySnapshot Snap(DateTimeOffset at, bool online = true, bool monitoring = true,
        bool probe = true, bool fresh = true, bool deleted = false) =>
        new() { VpnServerId = 1, ObservedAtUtc = at, IsOnline = online, MonitoringEnabled = monitoring, ProbeAvailable = probe,
                ProbeCheckedAtUtc = fresh ? at : at.AddHours(-3), IsDeleted = deleted };

    [Fact]
    public void NoSnapshots_IsUnknown_NeverInvented()
    {
        var e = ClientDiagnosticsServerHistory.Evaluate([], Day0, Day0.AddDays(1), Later, O);
        Assert.Equal("None", e.Source);
        Assert.Null(e.ServerOnline);
        Assert.Null(e.RfProbeAvailable);
        Assert.Equal(0, e.Coverage);
    }

    [Fact]
    public void EmptyOrFutureRange_IsUnknown()
    {
        var snaps = new[] { Snap(Day0) };
        Assert.Equal("None", ClientDiagnosticsServerHistory.Evaluate(snaps, Day0.AddDays(2), Day0.AddDays(1), Later, O).Source);
        Assert.Equal("None", ClientDiagnosticsServerHistory.Evaluate(snaps, Day0, Day0.AddDays(1), Day0.AddHours(-1), O).Source);
    }

    [Fact]
    public void PreviouslyBlockedServerThatRecovered_IsJudgedByTheRange_NotByToday()
    {
        // Blocked for the first 18 h of day 0, reachable again afterwards (and still today).
        var snaps = new[] { Snap(Day0, probe: false), Snap(Day0.AddHours(12), probe: false), Snap(Day0.AddHours(18), probe: true) };
        var yesterday = ClientDiagnosticsServerHistory.Evaluate(snaps, Day0, Day0.AddDays(1), Later, O);
        Assert.Equal("SnapshotHistory", yesterday.Source);
        Assert.Equal(false, yesterday.RfProbeAvailable);
        Assert.InRange(yesterday.RfProbeUnavailableShare!.Value, 0.74, 0.76);
        Assert.Equal(1.0, yesterday.Coverage, 3);

        var today = ClientDiagnosticsServerHistory.Evaluate(snaps.Append(Snap(Day0.AddHours(30), probe: true)).ToArray(),
            Day0.AddDays(1), Day0.AddDays(2), Later, O);
        Assert.Equal(true, today.RfProbeAvailable);
    }

    [Fact]
    public void PreviouslyHealthyServerThatIsUnavailableNow_StillHealthyForThePastRange()
    {
        var snaps = new[] { Snap(Day0), Snap(Day0.AddHours(12)), Snap(Day0.AddDays(1), probe: false), Snap(Day0.AddDays(1).AddHours(12), probe: false, online: false) };
        var past = ClientDiagnosticsServerHistory.Evaluate(snaps, Day0, Day0.AddDays(1), Later, O);
        Assert.Equal(true, past.RfProbeAvailable);
        Assert.Equal(true, past.ServerOnline);

        var recent = ClientDiagnosticsServerHistory.Evaluate(snaps, Day0.AddDays(1), Day0.AddDays(2), Later, O);
        Assert.Equal(false, recent.RfProbeAvailable);
        Assert.Equal(false, recent.ServerOnline);
    }

    [Fact]
    public void ThinCoverage_YieldsUnknownBooleans_ButKeepsTheShares()
    {
        var e = ClientDiagnosticsServerHistory.Evaluate([Snap(Day0.AddHours(20), probe: false)], Day0, Day0.AddDays(1), Later, O);
        Assert.Equal("SnapshotHistory", e.Source);
        Assert.True(e.Coverage < 0.5);
        Assert.Null(e.RfProbeAvailable);
        Assert.Null(e.ServerOnline);
        Assert.Equal(1.0, e.RfProbeUnavailableShare);
    }

    [Fact]
    public void StaleProbe_IsIgnored_ButOnlineStateStillCounts()
    {
        var snaps = new[] { Snap(Day0, probe: false, fresh: false), Snap(Day0.AddHours(12), probe: false, fresh: false) };
        var e = ClientDiagnosticsServerHistory.Evaluate(snaps, Day0, Day0.AddDays(1), Later, O);
        Assert.Null(e.RfProbeAvailable);
        Assert.Null(e.RfProbeUnavailableShare);
        Assert.Equal(true, e.ServerOnline);
    }

    [Fact]
    public void ProbeWithoutTimestamp_IsTreatedAsStale()
    {
        var s = Snap(Day0);
        s.ProbeCheckedAtUtc = null;
        var s2 = Snap(Day0.AddHours(12));
        s2.ProbeCheckedAtUtc = null;
        var e = ClientDiagnosticsServerHistory.Evaluate([s, s2], Day0, Day0.AddDays(1), Later, O);
        Assert.Null(e.RfProbeAvailable);
    }

    [Fact]
    public void DisabledMonitoring_MakesTheProbeUnknown()
    {
        var snaps = new[] { Snap(Day0, monitoring: false, probe: true), Snap(Day0.AddHours(12), monitoring: false, probe: true) };
        var e = ClientDiagnosticsServerHistory.Evaluate(snaps, Day0, Day0.AddDays(1), Later, O);
        Assert.Null(e.RfProbeAvailable);
        Assert.Equal(true, e.ServerOnline);
    }

    [Fact]
    public void DeletedServerRows_AreNotObservations()
    {
        var snaps = new[] { Snap(Day0, deleted: true), Snap(Day0.AddHours(12), deleted: true) };
        Assert.Equal("None", ClientDiagnosticsServerHistory.Evaluate(snaps, Day0, Day0.AddDays(1), Later, O).Source);
    }

    [Fact]
    public void ARecordingGap_IsNotFilledWithTheLastKnownState()
    {
        // Two snapshots 3 days apart: each is held for at most 2 x heartbeat (12 h), the gap stays unobserved.
        var e = ClientDiagnosticsServerHistory.Evaluate([Snap(Day0), Snap(Day0.AddDays(3))], Day0, Day0.AddDays(3), Later, O);
        Assert.InRange(e.Coverage, 0.15, 0.18);
        Assert.Null(e.ServerOnline);
    }

    [Fact]
    public void LastSnapshotBeforeTheRange_DescribesItsStart()
    {
        var e = ClientDiagnosticsServerHistory.Evaluate([Snap(Day0.AddHours(-1), probe: false)], Day0, Day0.AddHours(6), Later, O);
        Assert.Equal(false, e.RfProbeAvailable);
        Assert.Equal(Day0, e.FirstObservationUtc);
    }

    [Fact]
    public void RangeEndingInTheFuture_IsClippedToNow()
    {
        var now = Day0.AddHours(6);
        var e = ClientDiagnosticsServerHistory.Evaluate([Snap(Day0)], Day0, Day0.AddDays(1), now, O);
        Assert.Equal(1.0, e.Coverage, 3);
        Assert.Equal(now, e.LastObservationUtc);
    }

    [Fact]
    public void CurrentFallback_UsesOnlyAFreshProbe_ForARangeEndingNow()
    {
        var now = Day0.AddDays(3);
        var fresh = ClientDiagnosticsServerHistory.CurrentFallback(true, true, false, now.AddMinutes(-5), now, now, O);
        Assert.Equal("CurrentFallback", fresh.Source);
        Assert.Equal(false, fresh.RfProbeAvailable);
        Assert.Equal(true, fresh.ServerOnline);

        var stale = ClientDiagnosticsServerHistory.CurrentFallback(true, true, false, now.AddHours(-3), now, now, O);
        Assert.Null(stale.RfProbeAvailable);
        Assert.Equal(true, stale.ServerOnline);

        var disabled = ClientDiagnosticsServerHistory.CurrentFallback(false, false, true, now, now, now, O);
        Assert.Null(disabled.RfProbeAvailable);
        Assert.Equal(false, disabled.ServerOnline);

        var neverChecked = ClientDiagnosticsServerHistory.CurrentFallback(true, true, true, null, now, now, O);
        Assert.Null(neverChecked.RfProbeAvailable);
    }

    [Fact]
    public void CurrentFallback_IsNotUsedForAPastRange_OrWhenSwitchedOff()
    {
        var now = Day0.AddDays(3);
        Assert.Equal("None", ClientDiagnosticsServerHistory.CurrentFallback(true, true, false, now, now.AddDays(-1), now, O).Source);
        var off = new ClientDiagnosticsAvailabilityOptions { CurrentFallbackWindowMinutes = 0 };
        Assert.Equal("None", ClientDiagnosticsServerHistory.CurrentFallback(true, true, false, now, now, now, off).Source);
    }
}

/// <summary>Current health is shown beside, never mixed into, the historical evidence.</summary>
public class ClientDiagnosticsCurrentHealthTests
{
    private static readonly ClientDiagnosticsAvailabilityOptions O = new();
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void UnknownOrDeletedServer_DoesNotExist()
    {
        Assert.False(ClientDiagnosticsAnalyticsService.BuildCurrentHealth(null, Now, O).Exists);
        Assert.False(ClientDiagnosticsAnalyticsService.BuildCurrentHealth(new(true, true, true, true, Now), Now, O).Exists);
    }

    [Fact]
    public void FreshProbe_IsReported()
    {
        var h = ClientDiagnosticsAnalyticsService.BuildCurrentHealth(new(true, false, true, false, Now.AddMinutes(-10)), Now, O);
        Assert.True(h.Exists);
        Assert.Equal(false, h.RfProbeAvailable);
        Assert.False(h.ProbeIsStale);
        Assert.Equal(600, h.ProbeAgeSeconds);
    }

    [Fact]
    public void StaleProbe_IsFlagged_AndNotTrusted()
    {
        var h = ClientDiagnosticsAnalyticsService.BuildCurrentHealth(new(true, true, true, false, Now.AddHours(-5)), Now, O);
        Assert.True(h.ProbeIsStale);
        Assert.Null(h.RfProbeAvailable);
    }

    [Fact]
    public void NeverProbed_WithMonitoringOn_IsStale()
    {
        var h = ClientDiagnosticsAnalyticsService.BuildCurrentHealth(new(true, true, true, false, null), Now, O);
        Assert.True(h.ProbeIsStale);
        Assert.Null(h.ProbeAgeSeconds);
    }

    [Fact]
    public void DisabledMonitoring_HasNoProbeEvidence_AndIsNotStale()
    {
        var h = ClientDiagnosticsAnalyticsService.BuildCurrentHealth(new(true, true, false, false, null), Now, O);
        Assert.False(h.AvailabilityMonitoringEnabled);
        Assert.Null(h.RfProbeAvailable);
        Assert.False(h.ProbeIsStale);
    }
}

/// <summary>End to end on PostgreSQL: history vs current state, snapshot recording and retention.</summary>
public class ClientDiagnosticsAvailabilityHistoryPgTests(PgDatabaseFixture pg) : ClientDiagnosticsPgTestBase(pg), IClassFixture<PgDatabaseFixture>
{
    private static readonly DateTimeOffset RangeFrom = Now.AddDays(-2);
    private static readonly DateTimeOffset RangeTo = Now.AddDays(-1);
    private static readonly DateTimeOffset InRange = Now.AddDays(-1.5);

    private async Task<ClientDiagnosticServerStatsDto> StatsAsync(int server, DateTimeOffset from, DateTimeOffset to)
    {
        await using var db = NewDb();
        return (await Analytics(db).GetServerAsync(server, new ClientDiagnosticQuery { FromUtc = from, ToUtc = to }, default))!;
    }

    [SkippableFact]
    public async Task PreviouslyBlockedServerThatRecovered_IsRegionalRestriction_ForThePastRange_WhileCurrentHealthIsGood()
    {
        await AddServerAsync(7, online: true, probeAvailable: true, probeCheckedAt: Now.AddMinutes(-2));
        await SnapshotAsync(7, RangeFrom, probe: false, probeCheckedAt: RangeFrom);
        await SnapshotAsync(7, RangeFrom.AddHours(12), probe: false, probeCheckedAt: RangeFrom.AddHours(12));
        await SnapshotAsync(7, RangeFrom.AddHours(18), probe: true, probeCheckedAt: RangeFrom.AddHours(18));
        await SeedAttemptsAsync(7, ok: 0, fail: 40, InRange);

        var s = await StatsAsync(7, RangeFrom, RangeTo);

        Assert.Equal(A.PossibleRegionalRestriction, s.Availability.Category);
        Assert.Equal(false, s.Availability.RfProbeReportsAvailable);
        Assert.Equal("SnapshotHistory", s.Availability.HistoricalEvidence.Source);
        Assert.InRange(s.Availability.HistoricalEvidence.Coverage, 0.9, 1.0);
        Assert.Equal(true, s.Availability.CurrentHealth.RfProbeAvailable);   // today's state is shown, but not used for yesterday
        Assert.False(s.Availability.CurrentHealth.ProbeIsStale);
    }

    [SkippableFact]
    public async Task PreviouslyHealthyServerNowUnavailable_IsStillHealthyForThePastRange()
    {
        await AddServerAsync(8, online: false, probeAvailable: false, probeCheckedAt: Now.AddMinutes(-1));
        await SnapshotAsync(8, RangeFrom, probeCheckedAt: RangeFrom);
        await SnapshotAsync(8, RangeFrom.AddHours(12), probeCheckedAt: RangeFrom.AddHours(12));
        await SnapshotAsync(8, RangeFrom.AddHours(24) - TimeSpan.FromMinutes(1), probeCheckedAt: RangeFrom.AddHours(23));
        await SeedAttemptsAsync(8, ok: 40, fail: 0, InRange);

        var s = await StatsAsync(8, RangeFrom, RangeTo);

        Assert.Equal(A.Healthy, s.Availability.Category);
        Assert.Equal(true, s.Availability.RfProbeReportsAvailable);
        Assert.Equal(false, s.Availability.CurrentHealth.RfProbeAvailable);
        Assert.Equal(false, s.Availability.CurrentHealth.IsOnline);
    }

    [SkippableFact]
    public async Task MissingHistory_IsUnknown_AndTodaysProbeIsNotAppliedToThePast()
    {
        await AddServerAsync(9, online: true, probeAvailable: false, probeCheckedAt: Now.AddMinutes(-1));
        await SeedAttemptsAsync(9, ok: 0, fail: 40, InRange);

        var s = await StatsAsync(9, RangeFrom, RangeTo);

        Assert.Equal("None", s.Availability.HistoricalEvidence.Source);
        Assert.Null(s.Availability.RfProbeReportsAvailable);
        Assert.Null(s.Availability.ServerReportsOnline);
        Assert.NotEqual(A.PossibleRegionalRestriction, s.Availability.Category);   // the current probe must not explain yesterday
        Assert.Equal(false, s.Availability.CurrentHealth.RfProbeAvailable);
    }

    [SkippableFact]
    public async Task RangeEndingNow_WithoutHistory_MayUseAFreshCurrentProbe_LabelledAsFallback()
    {
        await AddServerAsync(10, online: true, probeAvailable: false, probeCheckedAt: Now.AddMinutes(-2));
        await SeedAttemptsAsync(10, ok: 0, fail: 40, Now.AddMinutes(-30));

        var s = await StatsAsync(10, Now.AddHours(-2), Now);

        Assert.Equal("CurrentFallback", s.Availability.HistoricalEvidence.Source);
        Assert.Equal(A.PossibleRegionalRestriction, s.Availability.Category);
    }

    [SkippableFact]
    public async Task StaleProbe_IsIgnoredForClassification_AndFlaggedStale()
    {
        await AddServerAsync(11, online: true, probeAvailable: false, probeCheckedAt: Now.AddHours(-6));
        await SeedAttemptsAsync(11, ok: 0, fail: 40, Now.AddMinutes(-30));

        var s = await StatsAsync(11, Now.AddHours(-2), Now);

        Assert.True(s.Availability.CurrentHealth.ProbeIsStale);
        Assert.Null(s.Availability.CurrentHealth.RfProbeAvailable);
        Assert.NotEqual(A.PossibleRegionalRestriction, s.Availability.Category);
        Assert.Equal(A.PossiblyUnavailable, s.Availability.Category);
    }

    [SkippableFact]
    public async Task DeletedServer_KeepsItsHistory_ButHasNoCurrentHealth()
    {
        await AddServerAsync(12, deleted: true);
        await SnapshotAsync(12, RangeFrom, online: false, probeCheckedAt: RangeFrom);
        await SnapshotAsync(12, RangeFrom.AddHours(12), online: false, probeCheckedAt: RangeFrom.AddHours(12));
        await SeedAttemptsAsync(12, ok: 0, fail: 40, InRange);

        var s = await StatsAsync(12, RangeFrom, RangeTo);

        Assert.False(s.ServerExists);
        Assert.Null(s.ServerName);
        Assert.False(s.Availability.CurrentHealth.Exists);
        Assert.Equal("SnapshotHistory", s.Availability.HistoricalEvidence.Source);
        Assert.Equal(A.PossibleServerFailure, s.Availability.Category);
    }

    [SkippableFact]
    public async Task DisabledAvailabilityMonitoring_GivesNoRfEvidence()
    {
        await AddServerAsync(13, monitoring: false);
        await SnapshotAsync(13, RangeFrom, monitoring: false, probe: true, probeCheckedAt: null);
        await SnapshotAsync(13, RangeFrom.AddHours(12), monitoring: false, probe: true, probeCheckedAt: null);
        await SeedAttemptsAsync(13, ok: 0, fail: 40, InRange);

        var s = await StatsAsync(13, RangeFrom, RangeTo);

        Assert.Null(s.Availability.RfProbeReportsAvailable);
        Assert.False(s.Availability.CurrentHealth.AvailabilityMonitoringEnabled);
        Assert.NotEqual(A.PossibleRegionalRestriction, s.Availability.Category);
    }

    // ---------- snapshot recording ----------

    private ClientDiagnosticsAvailabilitySnapshotService Recorder(ApplicationDbContext db, FixedTime time, ClientDiagnosticsOptions? o = null) =>
        new(db, Settings(o ?? Options()), time);

    [SkippableFact]
    public async Task SnapshotService_WritesOnChange_AndHeartbeat_AndNeverTouchesVpnServers()
    {
        await AddServerAsync(1, online: true, probeAvailable: true, probeCheckedAt: Now);
        await AddServerAsync(2, online: true, probeAvailable: false, probeCheckedAt: Now);
        var time = new FixedTime(Now);
        await using var db = NewDb();

        Assert.Equal(2, await Recorder(db, time).RecordAsync(default));      // first sight
        Assert.Equal(0, await Recorder(db, time).RecordAsync(default));      // unchanged

        await SqlAsync($"UPDATE {Q("VpnServers")} SET \"IsOnline\" = false WHERE \"Id\" = 1");
        time.Current = Now.AddMinutes(5);
        Assert.Equal(1, await Recorder(db, time).RecordAsync(default));      // only the changed server

        time.Current = Now.AddHours(7);                                       // past the 6 h heartbeat
        Assert.Equal(2, await Recorder(db, time).RecordAsync(default));

        await using var check = NewDb();
        Assert.Equal(5, await check.ClientDiagnosticServerAvailabilitySnapshots.CountAsync());
        Assert.Equal(false, (await check.ClientDiagnosticServerAvailabilitySnapshots.Where(s => s.VpnServerId == 1).OrderBy(s => s.ObservedAtUtc).Skip(1).FirstAsync()).IsOnline);
        Assert.Equal(2, await check.Database.SqlQueryRaw<long>($"SELECT count(*) AS \"Value\" FROM {Q("VpnServers")}").SingleAsync());
    }

    [SkippableFact]
    public async Task SnapshotService_WhenDiagnosticsOrSnapshotsAreOff_WritesNothing()
    {
        await AddServerAsync(1);
        await using var db = NewDb();
        Assert.Equal(0, await Recorder(db, new FixedTime(Now), Options(o => o.Enabled = false)).RecordAsync(default));
        Assert.Equal(0, await Recorder(db, new FixedTime(Now), Options(o => o.Availability.SnapshotEnabled = false)).RecordAsync(default));
        Assert.Equal(0, await db.ClientDiagnosticServerAvailabilitySnapshots.CountAsync());
    }

    [SkippableFact]
    public async Task SnapshotService_WithNoServers_WritesNothing()
    {
        await using var db = NewDb();
        Assert.Equal(0, await Recorder(db, new FixedTime(Now)).RecordAsync(default));
    }

    [SkippableFact]
    public async Task SnapshotService_RecordsDeletedAndDisabledMonitoringStates()
    {
        await AddServerAsync(3, deleted: true, monitoring: false);
        await using var db = NewDb();
        await Recorder(db, new FixedTime(Now)).RecordAsync(default);
        var row = await db.ClientDiagnosticServerAvailabilitySnapshots.AsNoTracking().SingleAsync();
        Assert.True(row.IsDeleted);
        Assert.False(row.MonitoringEnabled);
    }

    [SkippableFact]
    public async Task BackgroundService_RunOnce_IsSafe_WhenTheDatabaseFails_AndWhenDisabled()
    {
        var services = new ServiceCollection();
        var failing = new Mock<IClientDiagnosticsAvailabilitySnapshotService>();
        failing.Setup(s => s.RecordAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));
        services.AddSingleton(failing.Object);
        using var provider = services.BuildServiceProvider();

        var on = new ClientDiagnosticsAvailabilitySnapshotBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(),
            Settings(Options()), NullLogger<ClientDiagnosticsAvailabilitySnapshotBackgroundService>.Instance);
        Assert.Equal(0, await on.RunOnceSafeAsync(default));                    // swallowed and logged

        var off = new ClientDiagnosticsAvailabilitySnapshotBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(),
            Settings(Options(o => o.Enabled = false)), NullLogger<ClientDiagnosticsAvailabilitySnapshotBackgroundService>.Instance);
        Assert.Equal(0, await off.RunOnceSafeAsync(default));
        failing.Verify(s => s.RecordAsync(It.IsAny<CancellationToken>()), Times.Once);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        failing.Setup(s => s.RecordAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
        await Assert.ThrowsAsync<OperationCanceledException>(() => on.RunOnceSafeAsync(cts.Token));
    }

    [SkippableFact]
    public async Task Retention_DeletesOldSnapshots_AndKeepsRecentOnes()
    {
        await SnapshotAsync(1, Now.AddDays(-40));
        await SnapshotAsync(1, Now.AddDays(-5));
        await using var db = NewDb();
        var svc = new ClientDiagnosticsRetentionService(db, Settings(Options()), Mock.Of<IClientDiagnosticsMetrics>(), new FixedTime(Now),
            NullLogger<ClientDiagnosticsRetentionService>.Instance);
        var result = await svc.CleanupAsync(default);
        Assert.Equal(1, result.SnapshotsDeleted);
        Assert.Equal(1, await db.ClientDiagnosticServerAvailabilitySnapshots.CountAsync());
    }
}
