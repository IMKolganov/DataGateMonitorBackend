using Mapster;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using DataGateMonitor.DataBase.Services.Query.QuotaPlanAllowedServerTable;
using DataGateMonitor.DataBase.Services.Query.UserQuotaPlanTable;
using DataGateMonitor.Services.Api.Auth.Handlers.Interfaces;
using DataGateMonitor.Services.Api.IssuedFiles;
using DataGateMonitor.Services.ClientApps;
using DataGateMonitor.Services.DataGateXRayManager.ClientLinks;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.XrayClientLinks.Requests;
using DataGateMonitor.SharedModels.Responses;

namespace DataGateMonitor.Controllers;

/// <summary>
/// HTTP API v1 for Xray (VLESS) client links. Wire contract stays OpenVPN-shaped
/// (<c>issuedOvpn</c> / <c>issuedOvpnFiles</c>) for existing clients (Android).
/// New callers should use <see cref="XrayClientLinksV2Controller"/> (<c>/api/v2/xray-client-links</c>).
/// </summary>
[ApiController]
[Route("api/xray-client-links")]
[Authorize]
[Authorize(Roles = "Admin,VpnUser,App")]
public class XrayClientLinksController(
    IXrayClientLinkService xrayClientLinkService,
    ILogger<XrayClientLinksController> logger,
    IUserQuotaPlanQueryService userQuotaPlanQueryService,
    IQuotaPlanAllowedServerQueryService quotaPlanAllowedServerQueryService,
    IVpnServerAccessQueryService vpnServerAccessQueryService,
    IIssuedFileAccessGuard issuedFileAccessGuard) : BaseController
{
    [HttpGet("by-token/{token}")]
    public async Task<ActionResult<ApiResponse<OvpnFileResponse>>> GetByToken(
        [FromRoute] ByTokenRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
            return BadRequest(ApiResponse<OvpnFileResponse>.ErrorResponse("Token is required"));

        try
        {
            var result = await xrayClientLinkService.GetByToken(request.Token, cancellationToken);
            if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileResponse>(User,
                    vpnServerAccessQueryService, result.VpnServerId, cancellationToken) is { } deny)
                return deny;
            return Ok(ApiResponse<OvpnFileResponse>.SuccessResponse(result.Adapt<OvpnFileResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get Xray client link by token {Token}", request.Token);
            return BadRequest(ApiResponse<OvpnFileResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-all/{vpnServerId:int}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesResponse>>> GetAllByVpnServerId(
        [FromRoute] ByVpnServerIdRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFilesResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);

        try
        {
            var result = await xrayClientLinkService.GetAllByVpnServerId(request.VpnServerId, cancellationToken);
            result = scope.Filter(result);
            return Ok(ApiResponse<OvpnFilesResponse>.SuccessResponse(result.Adapt<OvpnFilesResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all Xray client links on server {VpnServerId}", request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFilesResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-all/{vpnServerId:int}/{externalId}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesResponse>>> GetAllByExternalIdAndVpnServerId(
        [FromRoute] ByExternalIdAndVpnServerIdRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFilesResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!scope.OwnsExternalId(request.ExternalId))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFilesResponse>();

        try
        {
            var result = await xrayClientLinkService.GetAllByExternalIdAndVpnServerId(
                request.VpnServerId, request.ExternalId, cancellationToken);
            result = scope.Filter(result);
            return Ok(ApiResponse<OvpnFilesResponse>.SuccessResponse(result.Adapt<OvpnFilesResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all Xray client links on server {VpnServerId} and {ExternalId}",
                request.VpnServerId, request.ExternalId);
            return BadRequest(ApiResponse<OvpnFilesResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-all-with-token/{vpnServerId:int}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesWithTokensResponse>>> GetAllWithToken(
        [FromRoute] ByVpnServerIdRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFilesWithTokensResponse>(
                User, vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);

        try
        {
            var result = await xrayClientLinkService.GetAllByVpnServerIdWithToken(
                request.VpnServerId, cancellationToken);
            result = scope.FilterWithTokens(result);
            return Ok(ApiResponse<OvpnFilesWithTokensResponse>.SuccessResponse(
                result.Adapt<OvpnFilesWithTokensResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all Xray client links with token on server {VpnServerId}",
                request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFilesWithTokensResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-all-with-token/{vpnServerId:int}/{externalId}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesWithTokensResponse>>> GetAllWithToken(
        [FromRoute] ByExternalIdAndVpnServerIdRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFilesWithTokensResponse>(
                User, vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!scope.OwnsExternalId(request.ExternalId))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFilesWithTokensResponse>();

        try
        {
            var result = await xrayClientLinkService.GetAllByExternalIdAndVpnServerIdWithToken(
                request.VpnServerId, request.ExternalId, cancellationToken);
            result = scope.FilterWithTokens(result);
            return Ok(ApiResponse<OvpnFilesWithTokensResponse>.SuccessResponse(
                result.Adapt<OvpnFilesWithTokensResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all Xray client links with token on server {VpnServerId} and {ExternalId}",
                request.VpnServerId, request.ExternalId);
            return BadRequest(ApiResponse<OvpnFilesWithTokensResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-files/{externalId}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesResponse>>> GetFiles(
        [FromRoute] ByExternalIdRequest request, CancellationToken cancellationToken)
    {
        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!scope.OwnsExternalId(request.ExternalId))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFilesResponse>();

        try
        {
            var result = await xrayClientLinkService.GetAllByExternalId(request.ExternalId, cancellationToken);
            result = scope.Filter(result);
            result = await XrayClientLinkQuotaFilter.FilterForCurrentUserAsync(
                User, userQuotaPlanQueryService, quotaPlanAllowedServerQueryService, result, cancellationToken);
            return Ok(ApiResponse<OvpnFilesResponse>.SuccessResponse(result.Adapt<OvpnFilesResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all Xray client links for {ExternalId}", request.ExternalId);
            return BadRequest(ApiResponse<OvpnFilesResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("add")]
    public async Task<ActionResult<ApiResponse<OvpnFileResponse>>> AddFile(
        [FromBody] AddFileRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        try
        {
            var result = await xrayClientLinkService.AddClientLink(
                request.Adapt<AddXrayClientLinkRequest>(), cancellationToken);
            return Ok(ApiResponse<OvpnFileResponse>.SuccessResponse(result.Adapt<OvpnFileResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to add Xray client link for {CommonName} on server {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFileResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("add-with-token")]
    public async Task<ActionResult<ApiResponse<OvpnFileWithTokenResponse>>> AddFileWithToken(
        [FromBody] AddFileRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileWithTokenResponse>(
                User, vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        try
        {
            var (file, token) = await xrayClientLinkService.AddClientLinkWithToken(
                request.Adapt<AddXrayClientLinkRequest>(), cancellationToken);
            return Ok(ApiResponse<OvpnFileWithTokenResponse>.SuccessResponse(
                (file, token).Adapt<OvpnFileWithTokenResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to add Xray client link with token for {CommonName} on server {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFileWithTokenResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("revoke-file")]
    public async Task<ActionResult<ApiResponse<OvpnFileResponse>>> RevokeFile(
        [FromBody] RevokeFileRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!await issuedFileAccessGuard.CanAccessXrayLinkAsync(scope, request.VpnServerId, request.OvpnFileId, request.CommonName,
                cancellationToken))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFileResponse>();

        try
        {
            var result = await xrayClientLinkService.RevokeClientLink(
                request.Adapt<RevokeXrayClientLinkRequest>(), cancellationToken);
            return Ok(ApiResponse<OvpnFileResponse>.SuccessResponse(result.Adapt<OvpnFileResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to revoke Xray client link for {CommonName} on server {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFileResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("download-file")]
    public async Task<ActionResult<ApiResponse<DownloadFileResponse>>> DownloadFile(
        [FromBody] DownloadFileRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<DownloadFileResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!await issuedFileAccessGuard.CanAccessXrayLinkAsync(scope, request.VpnServerId, request.IssuedOvpnFileId, null,
                cancellationToken))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<DownloadFileResponse>();

        try
        {
            var content = await xrayClientLinkService.DownloadClientLink(
                request.Adapt<DownloadXrayClientLinkRequest>(), cancellationToken);
            return Ok(ApiResponse<DownloadFileResponse>.SuccessResponse(content.Adapt<DownloadFileResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to download Xray client link {IssuedOvpnFileId} for {VpnServerId}",
                request.IssuedOvpnFileId, request.VpnServerId);
            return BadRequest(ApiResponse<DownloadFileResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("download-file-by-cn")]
    [TypeFilter(typeof(XrayClientAppFilter))]
    public async Task<ActionResult<ApiResponse<DownloadFileResponse>>> DownloadFileByCn(
        [FromBody] DownloadFileByCnRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<DownloadFileResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!await issuedFileAccessGuard.CanAccessXrayLinkAsync(scope, request.VpnServerId, null, request.CommonName,
                cancellationToken))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<DownloadFileResponse>();

        try
        {
            var content = await xrayClientLinkService.DownloadClientLinkByCn(
                request.Adapt<DownloadXrayClientLinkByCnRequest>(), cancellationToken);
            return Ok(ApiResponse<DownloadFileResponse>.SuccessResponse(content.Adapt<DownloadFileResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to download Xray client link {CommonName} for {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<DownloadFileResponse>.ErrorResponse(ex.Message));
        }
    }
}
