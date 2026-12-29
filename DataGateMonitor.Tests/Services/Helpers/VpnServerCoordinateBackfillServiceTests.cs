using System.Linq.Expressions;
using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Helpers;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace DataGateMonitor.Tests.Services.Helpers;

public class VpnServerCoordinateBackfillServiceTests
{
    private static (VpnServerCoordinateBackfillService Svc, Mock<IVpnServerCoordinateEnricher> Enricher,
        Mock<ICommandService<VpnServer, int>> Cmd) Create(double? fillLat = 60.1, double? fillLon = 24.9, int rows = 1)
    {
        var enricher = new Mock<IVpnServerCoordinateEnricher>();
        enricher.Setup(e => e.TryFillMissingAsync(It.IsAny<VpnServer>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<VpnServer, string?, CancellationToken>((s, _, _) =>
            {
                s.Latitude = fillLat;
                s.Longitude = fillLon;
            })
            .Returns(Task.CompletedTask);
        var cmd = new Mock<ICommandService<VpnServer, int>>();
        cmd.Setup(c => c.UpdateWhere(
                It.IsAny<Expression<Func<VpnServer, bool>>>(),
                It.IsAny<Action<UpdateSettersBuilder<VpnServer>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);
        return (new VpnServerCoordinateBackfillService(enricher.Object, cmd.Object,
            NullLogger<VpnServerCoordinateBackfillService>.Instance), enricher, cmd);
    }

    [Fact]
    public async Task Backfills_WhenCoordinatesMissing_AndIpKnown()
    {
        var (svc, _, cmd) = Create();
        var server = new VpnServer { Id = 7, ApiUrl = "https://xs1.example.com:9443/" };

        await svc.TryBackfillAsync(server, "1.2.3.4", CancellationToken.None);

        Assert.Equal(60.1, server.Latitude);
        Assert.Equal(24.9, server.Longitude);
        cmd.Verify(c => c.UpdateWhere(It.IsAny<Expression<Func<VpnServer, bool>>>(),
            It.IsAny<Action<UpdateSettersBuilder<VpnServer>>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Skips_WhenCoordinatesAlreadySet()
    {
        var (svc, enricher, _) = Create();
        var server = new VpnServer { Id = 7, Latitude = 1, Longitude = 2 };

        await svc.TryBackfillAsync(server, "1.2.3.4", CancellationToken.None);

        enricher.Verify(e => e.TryFillMissingAsync(It.IsAny<VpnServer>(), It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Skips_WhenNoPublicIp()
    {
        var (svc, enricher, _) = Create();
        var server = new VpnServer { Id = 7 };

        await svc.TryBackfillAsync(server, null, CancellationToken.None);

        enricher.Verify(e => e.TryFillMissingAsync(It.IsAny<VpnServer>(), It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DoesNotPersist_WhenGeoLookupFindsNothing()
    {
        var (svc, _, cmd) = Create(fillLat: null, fillLon: null);
        var server = new VpnServer { Id = 7 };

        await svc.TryBackfillAsync(server, "1.2.3.4", CancellationToken.None);

        Assert.Null(server.Latitude);
        cmd.Verify(c => c.UpdateWhere(It.IsAny<Expression<Func<VpnServer, bool>>>(),
            It.IsAny<Action<UpdateSettersBuilder<VpnServer>>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task LeavesEntityUntouched_WhenRowAlreadyFilledConcurrently()
    {
        var (svc, _, _) = Create(rows: 0);
        var server = new VpnServer { Id = 7 };

        await svc.TryBackfillAsync(server, "1.2.3.4", CancellationToken.None);

        Assert.Null(server.Latitude);
    }
}
