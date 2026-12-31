using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.AvailabilityCheck;
using DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Dto;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;

namespace DataGateMonitor.Tests.Services.AvailabilityCheck;

public class AvailabilityIncidentRecorderTests
{
    private static readonly VpnServer Server = new() { Id = 7, ApiUrl = "https://node.example/" };
    private static readonly AvailabilityProbeResultDto Timeout = new()
    {
        Dns = new() { Ok = true },
        Ports = [new() { Port = 443, Ok = false }],
        Http = new() { Error = "timed out" },
    };

    [Fact]
    public async Task FirstFailure_IsRecordedOnce_AndClosedOnRecovery()
    {
        await using var db = CreateContext();
        var control = Control(new(true, true, true, null));
        var sut = new AvailabilityIncidentRecorder(db, control.Object);

        await sut.TrackAsync(Server, wasReachable: true, reachable: false, Timeout, "timed out", default);
        await db.SaveChangesAsync();
        await sut.TrackAsync(Server, wasReachable: false, reachable: false, Timeout, "timed out", default);
        await db.SaveChangesAsync();

        var incident = await db.AvailabilityIncidents.SingleAsync();
        incident.Cause.Should().Be(AvailabilityIncidentCause.Tcp);
        incident.Verdict.Should().Be(AvailabilityIncidentVerdict.BlockedForProbe);
        incident.RecoveredAtUtc.Should().BeNull();
        incident.ProbeResultJson.Should().NotBeNullOrEmpty();
        control.Verify(c => c.CheckAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        await sut.TrackAsync(Server, wasReachable: false, reachable: true, Timeout, "ok", default);
        await db.SaveChangesAsync();
        (await db.AvailabilityIncidents.SingleAsync()).RecoveredAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task ServerAlreadyDownBeforeRecording_IsNotDatedNow()
    {
        await using var db = CreateContext();
        var sut = new AvailabilityIncidentRecorder(db, Control(new(true, true, true, null)).Object);

        await sut.TrackAsync(Server, wasReachable: false, reachable: false, Timeout, "timed out", default);
        await db.SaveChangesAsync();

        (await db.AvailabilityIncidents.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(true, true, true, AvailabilityIncidentVerdict.BlockedForProbe)]
    [InlineData(true, false, null, AvailabilityIncidentVerdict.ServerDown)]
    [InlineData(true, true, false, AvailabilityIncidentVerdict.ServerDown)]
    [InlineData(false, null, null, AvailabilityIncidentVerdict.DnsMissing)]
    [InlineData(null, null, null, AvailabilityIncidentVerdict.Unknown)]
    public void Verdict_ComesFromTheControlCheck(bool? dns, bool? tcp, bool? http, string expected) =>
        AvailabilityIncidentRecorder.ResolveVerdict(new(dns, tcp, http, null)).Should().Be(expected);

    [Fact]
    public async Task ControlProbe_ReportsClosedPortAndUnknownName()
    {
        var sut = new AvailabilityControlProbe(Mock.Of<IHttpClientFactory>());

        var closed = await sut.CheckAsync("http://127.0.0.1:1/", default);
        closed.TcpOk.Should().BeFalse();

        var missing = await sut.CheckAsync("https://no-such-host.invalid/", default);
        missing.DnsOk.Should().BeFalse();
    }

    private static Mock<IAvailabilityControlProbe> Control(AvailabilityControlResult result)
    {
        var mock = new Mock<IAvailabilityControlProbe>();
        mock.Setup(c => c.CheckAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);
        return mock;
    }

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
