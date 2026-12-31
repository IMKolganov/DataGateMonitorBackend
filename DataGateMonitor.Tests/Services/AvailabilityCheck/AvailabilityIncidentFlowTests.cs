using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.AvailabilityCheck;
using DataGateMonitor.Services.Others;
using DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Dto;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DataGateMonitor.Tests.Services.AvailabilityCheck;

/// <summary>Real runner, recorder and overview together; only the two network probes are mocked.</summary>
public class AvailabilityIncidentFlowTests
{
    [Fact]
    public async Task ProbeCycles_BecomeOneIncidentPerOutage_AndShowInOverview()
    {
        var name = Guid.NewGuid().ToString("N");
        await using (var seed = CreateContext(name))
        {
            seed.VpnServers.Add(new VpnServer
            {
                Id = 1, ServerName = "node", ApiUrl = "https://node.example/", IsAvailableByExternalProbe = true,
                IsAvailabilityCheckEnabled = true,
            });
            await seed.SaveChangesAsync();
        }

        var up = true;
        var probe = new Mock<IAvailabilityCheckProbeClient>();
        probe.Setup(p => p.ProbeAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (new AvailabilityProbeResultDto
            {
                Reachable = up,
                Dns = new() { Ok = true },
                Ports = [new() { Port = 443, Ok = up }],
                Http = up ? new() { StatusCode = 401 } : new() { Error = "timed out" },
            }, (string?)null, 5L));
        var control = new Mock<IAvailabilityControlProbe>();
        control.Setup(c => c.CheckAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AvailabilityControlResult(true, true, true, null));

        // Each cycle gets its own context, as each background scope does.
        async Task CycleAsync(bool reachable)
        {
            up = reachable;
            await using var db = CreateContext(name);
            var runner = new AvailabilityCheckRunner(
                NullLogger<AvailabilityCheckRunner>.Instance, Settings(), probe.Object,
                new AvailabilityCheckStatusStore(), Mock.Of<IAvailabilityCheckNotificationService>(),
                new AvailabilityCheckNotificationTracker(), new AvailabilityIncidentRecorder(db, control.Object), db);
            await runner.RunAsync(default);
        }

        foreach (var reachable in new[] { true, false, false, true, false })
            await CycleAsync(reachable);

        await using var read = CreateContext(name);
        var overview = await new AvailabilityOverviewService(read).GetAsync(null, null, default);

        overview.Incidents.Should().Be(2);
        overview.BlockedServers.Should().Be(1);
        overview.Items.Count(i => i.RecoveredAtUtc != null).Should().Be(1);
        overview.ByCause.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, int>("tcp", 2));
        control.Verify(c => c.CheckAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    private static ISettingsService Settings()
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetValueAsync<string>(AvailabilityCheckSettingsKeys.ProbeUrl, It.IsAny<CancellationToken>()))
            .ReturnsAsync("https://probe.example/check.cgi");
        settings.Setup(s => s.GetValueAsync<bool>(AvailabilityCheckSettingsKeys.Enabled, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return settings.Object;
    }

    private static ApplicationDbContext CreateContext(string name)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DataBaseSettings:DefaultSchema"] = "test" })
            .Build();
        return new ApplicationDbContext(options, configuration);
    }
}
