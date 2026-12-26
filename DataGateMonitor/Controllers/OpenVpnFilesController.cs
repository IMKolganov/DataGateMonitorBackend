using Mapster;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using DataGateMonitor.DataBase.Services.Query.QuotaPlanAllowedServerTable;
using DataGateMonitor.DataBase.Services.Query.UserQuotaPlanTable;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Api;
using DataGateMonitor.Services.Api.Auth.Handlers.Interfaces;
using DataGateMonitor.Services.Api.IssuedFiles;
using DataGateMonitor.Services.DataGateOpenVpnManager;
using DataGateMonitor.Services.DataGateOpenVpnManager.Interfaces;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Responses;
using DataGateMonitor.SharedModels.Responses;

namespace DataGateMonitor.Controllers;

/// <summary>
/// HTTP API for listing, issuing, revoking, and downloading client exports stored as <see cref="IssuedOvpnFile"/>.
/// Route and DTO names say &quot;open-vpn&quot; for historical reasons; the same endpoints serve Xray (VLESS) links
/// when the target <c>VpnServer</c> is an Xray stack. Prefer neutral wording in user-facing docs and in API v2.
/// </summary>
[ApiController]
[Route("api/open-vpn-files")]
[Authorize]
[Authorize(Roles = "Admin,VpnUser,App")]
public class OpenVpnFilesController(
    IOvpnFileApiService ovpnFileApiService,
    ILogger<OpenVpnFilesController> logger,
    IUserQuotaPlanQueryService userQuotaPlanQueryService,
    IQuotaPlanAllowedServerQueryService quotaPlanAllowedServerQueryService,
    IVpnServerAccessQueryService vpnServerAccessQueryService,
    IIssuedFileAccessGuard issuedFileAccessGuard) : BaseController
{
    [HttpGet("by-token/{token}")]
    public async Task<ActionResult<ApiResponse<OvpnFileResponse>>> GetByToken([FromRoute] ByTokenRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
            return BadRequest(ApiResponse<OvpnFileResponse>.ErrorResponse("Token is required"));

        try
        {
            var result = await ovpnFileApiService.GetByToken(request.Token, cancellationToken);
            if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileResponse>(User,
                    vpnServerAccessQueryService, result.VpnServerId, cancellationToken) is { } deny)
                return deny;
            var response = result.Adapt<OvpnFileResponse>();
            return Ok(ApiResponse<OvpnFileResponse>.SuccessResponse(response));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get OVPN file by token {Token}", request.Token);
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
            var result = await ovpnFileApiService.GetAllByVpnServerId(request.VpnServerId,
                cancellationToken);
            result = scope.Filter(result);
            var response = result.Adapt<OvpnFilesResponse>();
            return Ok(ApiResponse<OvpnFilesResponse>.SuccessResponse(response));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all ovpn files on server {VpnServerId}", request.VpnServerId);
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
            var result = await ovpnFileApiService.GetAllByExternalIdAndVpnServerId(
                request.VpnServerId, request.ExternalId, cancellationToken);
            result = scope.Filter(result);

            var response = result.Adapt<OvpnFilesResponse>();

            return Ok(ApiResponse<OvpnFilesResponse>.SuccessResponse(response));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all ovpn files on server {VpnServerId} and {ExternalId}",
                request.VpnServerId, request.ExternalId);
            return BadRequest(ApiResponse<OvpnFilesResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-all-with-token/{vpnServerId:int}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesWithTokensResponse>>> GetAllWithToken(
        [FromRoute] ByVpnServerIdRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFilesWithTokensResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);

        try
        {
            var result = await ovpnFileApiService.GetAllByVpnServerIdWithToken(
                request.VpnServerId, cancellationToken);
            result = scope.FilterWithTokens(result);

            return Ok(ApiResponse<OvpnFilesWithTokensResponse>.SuccessResponse(
                result.Adapt<OvpnFilesWithTokensResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all ovpn files with token on server {VpnServerId}",
                request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFilesWithTokensResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-all-with-token/{vpnServerId:int}/{externalId}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesWithTokensResponse>>> GetAllWithToken(
        [FromRoute] ByExternalIdAndVpnServerIdRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFilesWithTokensResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!scope.OwnsExternalId(request.ExternalId))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFilesWithTokensResponse>();

        try
        {
            var result = await ovpnFileApiService.GetAllByExternalIdAndVpnServerIdWithToken(
                request.VpnServerId, request.ExternalId, cancellationToken);
            result = scope.FilterWithTokens(result);

            var response = result.Adapt<OvpnFilesWithTokensResponse>();

            return Ok(ApiResponse<OvpnFilesWithTokensResponse>.SuccessResponse(response));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all ovpn files with token on server " +
                                "{VpnServerId} and {ExternalId}",
                request.VpnServerId, request.ExternalId);
            return BadRequest(ApiResponse<OvpnFilesWithTokensResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpGet("get-files/{externalId}")]
    public async Task<ActionResult<ApiResponse<OvpnFilesResponse>>> GetFiles([FromRoute] ByExternalIdRequest request,
        CancellationToken cancellationToken)
    {
        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!scope.OwnsExternalId(request.ExternalId))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFilesResponse>();

        try
        {
            var result = await ovpnFileApiService.GetAllByExternalId(
                request.ExternalId, cancellationToken);
            result = scope.Filter(result);
            result = await FilterIssuedFilesByQuotaPlanAsync(result, cancellationToken);

            var response = result.Adapt<OvpnFilesResponse>();

            return Ok(ApiResponse<OvpnFilesResponse>.SuccessResponse(response));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get all ovpn files {ExternalId}", request.ExternalId);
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
            var result = await ovpnFileApiService.AddOvpnFile(request, cancellationToken);

            return Ok(ApiResponse<OvpnFileResponse>.SuccessResponse(result.Adapt<OvpnFileResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to add OVPN file for {CommonName} on server {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFileResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("add-with-token")]
    public async Task<ActionResult<ApiResponse<OvpnFileWithTokenResponse>>> AddFileWithToken(
        [FromBody] AddFileRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileWithTokenResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        try
        {
            var (file, token) = await ovpnFileApiService.AddOvpnFileWithToken(request, cancellationToken);

            var response = (file, token).Adapt<OvpnFileWithTokenResponse>();

            return Ok(ApiResponse<OvpnFileWithTokenResponse>.SuccessResponse(response));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to add OVPN file for {CommonName} on server {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFileWithTokenResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("revoke-file")]
    public async Task<ActionResult<ApiResponse<OvpnFileResponse>>> RevokeFile([FromBody] RevokeFileRequest request,
        CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!await issuedFileAccessGuard.CanAccessOvpnFileAsync(scope, request.VpnServerId, request.OvpnFileId, request.CommonName,
                cancellationToken))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFileResponse>();

        try
        {
            var result = await ovpnFileApiService.RevokeOvpnFile(request, cancellationToken);
            var response = result.Adapt<OvpnFileResponse>();
            return Ok(ApiResponse<OvpnFileResponse>.SuccessResponse(response));
        }
        catch (OvpnCertificateNotFoundException ex)
        {
            logger.LogWarning(ex, "Certificate not found on node while revoking OVPN for {CommonName} on server {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return Conflict(ApiResponse<OvpnFileResponse>.ErrorResponse(
                $"{OvpnCertificateNotFoundException.ErrorCode}: certificate for {request.CommonName} was not found on the VPN server."));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to revoke OVPN for {CommonName} on server {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<OvpnFileResponse>.ErrorResponse(ex.Message));
        }
    }

    /// <summary>
    /// Dashboard only (not for bots/other clients): revokes even when the VPN node has no certificate for the file.
    /// Call it only after <c>revoke-file</c> returned 409 CERTIFICATE_NOT_FOUND and the user confirmed "Revoke anyway".
    /// </summary>
    [HttpPost("revoke-file-force")]
    public async Task<ActionResult<ApiResponse<OvpnFileResponse>>> RevokeFileForce(
        [FromBody] RevokeFileRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<OvpnFileResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!await issuedFileAccessGuard.CanAccessOvpnFileAsync(scope, request.VpnServerId, request.OvpnFileId, request.CommonName,
                cancellationToken))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<OvpnFileResponse>();

        try
        {
            var result = await ovpnFileApiService.RevokeOvpnFileWithoutCertificate(request, cancellationToken);
            return Ok(ApiResponse<OvpnFileResponse>.SuccessResponse(result.Adapt<OvpnFileResponse>()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to force revoke OVPN for {CommonName} on server {VpnServerId}",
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
        if (!await issuedFileAccessGuard.CanAccessOvpnFileAsync(scope, request.VpnServerId, request.IssuedOvpnFileId, null,
                cancellationToken))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<DownloadFileResponse>();

        try
        {
            var content = await ovpnFileApiService.DownloadOvpnFile(request,
                cancellationToken);
            return Ok(ApiResponse<DownloadFileResponse>.SuccessResponse(content));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to download OVPN file {IssuedOvpnFileId} for {VpnServerId}",
                request.IssuedOvpnFileId, request.VpnServerId);
            return BadRequest(ApiResponse<DownloadFileResponse>.ErrorResponse(ex.Message));
        }
    }

    [HttpPost("download-file-by-cn")]
    public async Task<ActionResult<ApiResponse<DownloadFileResponse>>> DownloadFileByCn(
        [FromBody] DownloadFileByCnRequest request, CancellationToken cancellationToken)
    {
        if (await VpnServerAuthorizationHelper.RequireVpnServerAccessOrForbidAsync<DownloadFileResponse>(User,
                vpnServerAccessQueryService, request.VpnServerId, cancellationToken) is { } deny)
            return deny;

        var scope = await issuedFileAccessGuard.GetScopeAsync(User, cancellationToken);
        if (!await issuedFileAccessGuard.CanAccessOvpnFileAsync(scope, request.VpnServerId, null, request.CommonName,
                cancellationToken))
            return IssuedFileAuthorizationHelper.ForbidNotOwner<DownloadFileResponse>();

        try
        {
            var content = await ovpnFileApiService.DownloadOvpnFileByCn(request,
                cancellationToken);
            return Ok(ApiResponse<DownloadFileResponse>.SuccessResponse(content));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to download OVPN file {CommonName} for {VpnServerId}",
                request.CommonName, request.VpnServerId);
            return BadRequest(ApiResponse<DownloadFileResponse>.ErrorResponse(ex.Message));
        }
    }

    private async Task<List<IssuedOvpnFile>> FilterIssuedFilesByQuotaPlanAsync(List<IssuedOvpnFile> files,
        CancellationToken ct)
    {
        if (HttpUserContext.IsPrivileged(User))
            return files;
        if (!HttpUserContext.TryGetUserId(User, out var userId))
            return files;
        var uqp = await userQuotaPlanQueryService.GetActiveByUserId(userId, ct);
        if (uqp is null)
            return files;
        var allowed = await quotaPlanAllowedServerQueryService.GetVpnServerIdsByQuotaPlanId(uqp.QuotaPlanId, ct);
        return files.Where(f => allowed.Contains(f.VpnServerId)).ToList();
    }
}
