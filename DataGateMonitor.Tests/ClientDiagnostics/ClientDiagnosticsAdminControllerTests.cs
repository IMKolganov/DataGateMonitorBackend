using DataGateMonitor.Controllers;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace DataGateMonitor.Tests.ClientDiagnostics;

public class ClientDiagnosticsAdminControllerTests
{
    private static readonly ClientDiagnosticQuery Q = new();
    private static readonly ClientDiagnosticsRangeException Range = new("bad range");

    private static (ClientDiagnosticsAdminController c, Mock<IClientDiagnosticsAnalyticsService> m) Make()
    {
        var m = new Mock<IClientDiagnosticsAnalyticsService>();
        return (new ClientDiagnosticsAdminController(m.Object), m);
    }

    private static void AssertOk(IActionResult r) => Assert.IsType<OkObjectResult>(r);

    private static void AssertBad(IActionResult r) => Assert.Equal("bad range", Assert.IsType<BadRequestObjectResult>(r).Value);

    [Fact]
    public async Task EveryListEndpoint_ReturnsOk_AndMapsRangeErrorsTo400()
    {
        var (c, m) = Make();
        m.Setup(a => a.GetSummaryAsync(Q, default)).ReturnsAsync(new ClientDiagnosticSummaryDto());
        m.Setup(a => a.GetReportsAsync(Q, default)).ReturnsAsync(new ClientDiagnosticReportListDto());
        m.Setup(a => a.GetServersAsync(Q, default)).ReturnsAsync(new ClientDiagnosticServerListDto());
        m.Setup(a => a.GetFailuresAsync(Q, default)).ReturnsAsync(new ClientDiagnosticFailureStatsDto());
        m.Setup(a => a.GetFailoverAsync(Q, default)).ReturnsAsync(new ClientDiagnosticFailoverStatsDto());
        m.Setup(a => a.GetVersionsAsync(Q, default)).ReturnsAsync(new ClientDiagnosticVersionListDto());
        m.Setup(a => a.GetNetworkAvailabilityAsync(Q, default)).ReturnsAsync(new ClientDiagnosticNetworkAvailabilityDto());
        m.Setup(a => a.GetTimeSeriesAsync(Q, default)).ReturnsAsync(new ClientDiagnosticTimeSeriesDto());

        AssertOk(await c.Summary(Q, default)); AssertOk(await c.Reports(Q, default)); AssertOk(await c.Servers(Q, default));
        AssertOk(await c.Failures(Q, default)); AssertOk(await c.Failover(Q, default)); AssertOk(await c.Versions(Q, default));
        AssertOk(await c.NetworkAvailability(Q, default)); AssertOk(await c.TimeSeries(Q, default));

        m.Setup(a => a.GetSummaryAsync(Q, default)).ThrowsAsync(Range);
        m.Setup(a => a.GetReportsAsync(Q, default)).ThrowsAsync(Range);
        m.Setup(a => a.GetServersAsync(Q, default)).ThrowsAsync(Range);
        m.Setup(a => a.GetFailuresAsync(Q, default)).ThrowsAsync(Range);
        m.Setup(a => a.GetFailoverAsync(Q, default)).ThrowsAsync(Range);
        m.Setup(a => a.GetVersionsAsync(Q, default)).ThrowsAsync(Range);
        m.Setup(a => a.GetNetworkAvailabilityAsync(Q, default)).ThrowsAsync(Range);
        m.Setup(a => a.GetTimeSeriesAsync(Q, default)).ThrowsAsync(Range);

        AssertBad(await c.Summary(Q, default)); AssertBad(await c.Reports(Q, default)); AssertBad(await c.Servers(Q, default));
        AssertBad(await c.Failures(Q, default)); AssertBad(await c.Failover(Q, default)); AssertBad(await c.Versions(Q, default));
        AssertBad(await c.NetworkAvailability(Q, default)); AssertBad(await c.TimeSeries(Q, default));
    }

    [Fact]
    public async Task Report_Session_Server_Return404WhenMissing_AndOkWhenFound()
    {
        var (c, m) = Make();
        var sid = Guid.NewGuid();
        Assert.IsType<NotFoundResult>(await c.Report(1, default));
        Assert.IsType<NotFoundResult>(await c.Session(sid, default));
        Assert.IsType<NotFoundResult>(await c.Server(1, Q, default));

        m.Setup(a => a.GetReportAsync(1, default)).ReturnsAsync(new ClientDiagnosticReportDto());
        m.Setup(a => a.GetSessionAsync(sid, default)).ReturnsAsync(new ClientDiagnosticSessionDto());
        m.Setup(a => a.GetServerAsync(1, Q, default)).ReturnsAsync(new ClientDiagnosticServerStatsDto());
        AssertOk(await c.Report(1, default));
        AssertOk(await c.Session(sid, default));
        AssertOk(await c.Server(1, Q, default));

        m.Setup(a => a.GetServerAsync(1, Q, default)).ThrowsAsync(Range);
        AssertBad(await c.Server(1, Q, default));
    }
}
