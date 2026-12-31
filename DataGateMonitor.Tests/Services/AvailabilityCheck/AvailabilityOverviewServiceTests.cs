using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.AvailabilityCheck;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DataGateMonitor.Tests.Services.AvailabilityCheck;

public class AvailabilityOverviewServiceTests
{
    // The context stamps CreateDate on insert, so the whole scenario is dated from "now".
    private static readonly DateTimeOffset Start = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Counts_CreatedAndBlockedServers_IncludingDeleted()
    {
        await using var db = CreateContext();
        db.VpnServers.AddRange(
            new VpnServer { Id = 1, ServerName = "blocked", ApiUrl = "a", IsDeleted = true },
            new VpnServer { Id = 2, ServerName = "down", ApiUrl = "b" },
            new VpnServer { Id = 3, ServerName = "blip", ApiUrl = "c" },
            new VpnServer { Id = 4, ServerName = "service", ApiUrl = "d", IsExcludedFromStatistics = true });
        db.AvailabilityIncidents.AddRange(
            Incident(4, Start.AddHours(1), AvailabilityIncidentVerdict.BlockedForProbe),
            Incident(1, Start.AddHours(20), AvailabilityIncidentVerdict.BlockedForProbe),
            Incident(2, Start.AddDays(2), AvailabilityIncidentVerdict.ServerDown),
            Incident(3, Start.AddDays(2), AvailabilityIncidentVerdict.BlockedForProbe, Start.AddDays(2.1)));
        await db.SaveChangesAsync();
        var result = await new AvailabilityOverviewService(db).GetAsync(Start.AddHours(-1), Start.AddDays(3), default);

        result.ServersCreated.Should().Be(3);
        result.Incidents.Should().Be(3);
        result.BlockedServers.Should().Be(1);
        result.MedianHoursToBlock.Should().BeApproximately(20, 0.2);
        result.ByVerdict[AvailabilityIncidentVerdict.BlockedForProbe].Should().Be(2);
        result.Days.Sum(d => d.ServersCreated).Should().Be(3);
        result.Days.Sum(d => d.Incidents).Should().Be(3);
        result.Days.Sum(d => d.Blocked).Should().Be(1);
        result.Items.Should().Contain(i => i.ServerName == "blocked" && i.IsServerDeleted);
    }

    private static AvailabilityIncident Incident(
        int serverId, DateTimeOffset at, string verdict, DateTimeOffset? recovered = null) =>
        new()
        {
            VpnServerId = serverId, ApiUrl = "x", StartedAtUtc = at, RecoveredAtUtc = recovered,
            Verdict = verdict, Cause = AvailabilityIncidentCause.Http,
        };

    private static ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DataBaseSettings:DefaultSchema"] = "test" })
            .Build();
        return new ApplicationDbContext(options, configuration);
    }
}
