using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.AvailabilityCheck;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DataGateMonitor.Tests.Services.AvailabilityCheck;

public class AvailabilityOverviewServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Counts_CreatedAndBlockedServers_IncludingDeleted()
    {
        await using var db = CreateContext();
        db.VpnServers.AddRange(
            new VpnServer { Id = 1, ServerName = "blocked", ApiUrl = "a", CreateDate = Start, IsDeleted = true },
            new VpnServer { Id = 2, ServerName = "down", ApiUrl = "b", CreateDate = Start.AddDays(1) },
            new VpnServer { Id = 3, ServerName = "blip", ApiUrl = "c", CreateDate = Start.AddDays(-30) });
        db.AvailabilityIncidents.AddRange(
            Incident(1, Start.AddHours(20), AvailabilityIncidentVerdict.BlockedForProbe),
            Incident(2, Start.AddDays(2), AvailabilityIncidentVerdict.ServerDown),
            Incident(3, Start.AddDays(2), AvailabilityIncidentVerdict.BlockedForProbe, Start.AddDays(2.1)));
        await db.SaveChangesAsync();
        // The context stamps CreateDate on insert; date the servers afterwards.
        foreach (var (id, day) in new[] { (1, 0), (2, 1), (3, -30) })
            (await db.VpnServers.FindAsync(id))!.CreateDate = Start.AddDays(day);
        await db.SaveChangesAsync();

        var result = await new AvailabilityOverviewService(db).GetAsync(Start, Start.AddDays(3), default);

        result.ServersCreated.Should().Be(2);
        result.Incidents.Should().Be(3);
        result.BlockedServers.Should().Be(1);
        result.MedianHoursToBlock.Should().Be(20);
        result.ByVerdict[AvailabilityIncidentVerdict.BlockedForProbe].Should().Be(2);
        result.Days.Should().HaveCount(4);
        result.Days[0].Should().BeEquivalentTo(new { ServersCreated = 1, Incidents = 1, Blocked = 1 });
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
