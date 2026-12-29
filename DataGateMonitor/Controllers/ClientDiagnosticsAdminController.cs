using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DataGateMonitor.Controllers;

/// <summary>Read-only aggregated analytics over client diagnostics. Admin only; never changes server state.</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/v1/client-diagnostics/admin")]
public sealed class ClientDiagnosticsAdminController(IClientDiagnosticsAnalyticsService analytics) : ControllerBase
{
    [HttpGet("summary")]
    [ProducesResponseType(typeof(ClientDiagnosticSummaryDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Summary([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetSummaryAsync(filter, ct));

    [HttpGet("reports")]
    [ProducesResponseType(typeof(ClientDiagnosticReportListDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Reports([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetReportsAsync(filter, ct));

    [HttpGet("reports/{reportId:long}")]
    [ProducesResponseType(typeof(ClientDiagnosticReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Report(long reportId, CancellationToken ct)
    {
        var report = await analytics.GetReportAsync(reportId, ct);
        return report is null ? NotFound() : Ok(report);
    }

    [HttpGet("sessions/{connectionSessionId:guid}")]
    [ProducesResponseType(typeof(ClientDiagnosticSessionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Session(Guid connectionSessionId, CancellationToken ct)
    {
        var session = await analytics.GetSessionAsync(connectionSessionId, ct);
        return session is null ? NotFound() : Ok(session);
    }

    [HttpGet("servers")]
    [ProducesResponseType(typeof(ClientDiagnosticServerListDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Servers([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetServersAsync(filter, ct));

    [HttpGet("servers/{serverId:int}")]
    [ProducesResponseType(typeof(ClientDiagnosticServerStatsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Server(int serverId, [FromQuery] ClientDiagnosticQuery filter, CancellationToken ct)
    {
        try
        {
            var stats = await analytics.GetServerAsync(serverId, filter, ct);
            return stats is null ? NotFound() : Ok(stats);
        }
        catch (ClientDiagnosticsRangeException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpGet("failures")]
    [ProducesResponseType(typeof(ClientDiagnosticFailureStatsDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Failures([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetFailuresAsync(filter, ct));

    [HttpGet("failover")]
    [ProducesResponseType(typeof(ClientDiagnosticFailoverStatsDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Failover([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetFailoverAsync(filter, ct));

    [HttpGet("versions")]
    [ProducesResponseType(typeof(ClientDiagnosticVersionListDto), StatusCodes.Status200OK)]
    public Task<IActionResult> Versions([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetVersionsAsync(filter, ct));

    [HttpGet("network-availability")]
    [ProducesResponseType(typeof(ClientDiagnosticNetworkAvailabilityDto), StatusCodes.Status200OK)]
    public Task<IActionResult> NetworkAvailability([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetNetworkAvailabilityAsync(filter, ct));

    [HttpGet("timeseries")]
    [ProducesResponseType(typeof(ClientDiagnosticTimeSeriesDto), StatusCodes.Status200OK)]
    public Task<IActionResult> TimeSeries([FromQuery] ClientDiagnosticQuery filter, CancellationToken ct) =>
        Run(() => analytics.GetTimeSeriesAsync(filter, ct));

    private async Task<IActionResult> Run<T>(Func<Task<T>> action)
    {
        try
        {
            return Ok(await action());
        }
        catch (ClientDiagnosticsRangeException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}
