using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using DataGateMonitor.Services.Api.Auth.Registers.Interfaces;
using DataGateMonitor.Services.Mobile;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;
using DataGateMonitor.SharedModels.Responses;

namespace DataGateMonitor.Controllers;

[Route("api/mobile")]
[ApiController]
[Authorize]
public class MobileController(IDeviceService deviceService, IInstalledAppsService installedAppsService,
    IRecommendedBypassAppsService recommendedBypassAppsService,
    IInstalledAppsReportService installedAppsReportService)
    : BaseController
{
    [HttpPost("add-android-installation-id")]
    [ProducesResponseType(typeof(ApiResponse<InstallationIdResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<InstallationIdResponse>>> AddAndroidInstallationId(
        [FromBody] InstallationIdRequest request,
        CancellationToken ct)
    {
        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdRaw, out var userId))
            return Unauthorized(ApiResponse<InstallationIdResponse>.ErrorResponse("Invalid token user id."));

        var result = await deviceService.AddAndroidInstallationId(request, userId, ct);

        return Ok(ApiResponse<InstallationIdResponse>.SuccessResponse(result));
    }

    [HttpPut("installed-apps")]
    [ProducesResponseType(typeof(ApiResponse<PutInstalledAppsResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PutInstalledAppsResponse>>> PutInstalledApps(
        [FromBody] PutInstalledAppsRequest request,
        CancellationToken ct)
    {
        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdRaw, out var userId))
            return Unauthorized(ApiResponse<PutInstalledAppsResponse>.ErrorResponse("Invalid token user id."));

        var result = await installedAppsService.ReplaceAsync(request, userId, ct);

        return Ok(ApiResponse<PutInstalledAppsResponse>.SuccessResponse(result));
    }

    [HttpGet("installed-apps")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ApiResponse<InstalledAppsPageResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<InstalledAppsPageResponse>>> GetInstalledApps(
        [FromQuery] GetInstalledAppsRequest request,
        CancellationToken ct)
    {
        var result = await installedAppsReportService.GetAppsAsync(request, ct);
        return Ok(ApiResponse<InstalledAppsPageResponse>.SuccessResponse(result));
    }

    [HttpGet("installed-apps/summary")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ApiResponse<InstalledAppsSummaryResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<InstalledAppsSummaryResponse>>> GetInstalledAppsSummary(
        [FromQuery] GetInstalledAppsRequest request,
        CancellationToken ct)
    {
        var result = await installedAppsReportService.GetSummaryAsync(request, ct);
        return Ok(ApiResponse<InstalledAppsSummaryResponse>.SuccessResponse(result));
    }

    [HttpGet("recommended-bypass-apps")]
    [ProducesResponseType(typeof(ApiResponse<RecommendedBypassAppsResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<RecommendedBypassAppsResponse>>> GetRecommendedBypassApps(
        CancellationToken ct)
    {
        var result = await recommendedBypassAppsService.GetAsync(ct);
        return Ok(ApiResponse<RecommendedBypassAppsResponse>.SuccessResponse(result));
    }

    [HttpPut("recommended-bypass-apps")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ApiResponse<RecommendedBypassAppsResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<RecommendedBypassAppsResponse>>> PutRecommendedBypassApps(
        [FromBody] PutRecommendedBypassAppsRequest request,
        CancellationToken ct)
    {
        var result = await recommendedBypassAppsService.ReplaceAsync(request.PackageNames, ct);
        return Ok(ApiResponse<RecommendedBypassAppsResponse>.SuccessResponse(result));
    }
}
