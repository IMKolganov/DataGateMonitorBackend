using System.Security.Claims;
using DataGateMonitor.DataBase.Services.Query.IssuedOvpnFileTable;
using DataGateMonitor.DataBase.Services.Query.IssuedXrayClientLinkTable;
using DataGateMonitor.DataBase.Services.Query.UserIdentityLinkTable;
using DataGateMonitor.Models;

namespace DataGateMonitor.Services.Api.IssuedFiles;

public sealed class IssuedFileAccessGuard(
    IIssuedOvpnFileQueryService issuedOvpnFileQueryService,
    IIssuedXrayClientLinkQueryService issuedXrayClientLinkQueryService,
    IUserIdentityLinkQueryService userIdentityLinkQueryService) : IIssuedFileAccessGuard
{
    private const string ExternalIdClaim = "externalId";

    public async Task<IssuedFileScope> GetScopeAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (HttpUserContext.IsPrivileged(user))
            return IssuedFileScope.Unrestricted;
        if (!HttpUserContext.TryGetUserId(user, out var userId) || userId <= 0)
            return IssuedFileScope.DenyAll;

        var externalIds = (await userIdentityLinkQueryService.GetListByUserId(userId, ct))
            .Select(l => l.ExternalId)
            .ToList();
        var claim = user.FindFirstValue(ExternalIdClaim);
        if (!string.IsNullOrWhiteSpace(claim))
            externalIds.Add(claim);

        return IssuedFileScope.ForUser(userId, externalIds);
    }

    public Task<bool> CanAccessOvpnFileAsync(IssuedFileScope scope, int vpnServerId, int? fileId,
        string? commonName, CancellationToken ct) =>
        CanAccessAsync(scope, vpnServerId, fileId, commonName,
            async id => await issuedOvpnFileQueryService.GetById(id, ct) is { } f
                ? (f.VpnServerId, f.CommonName, f)
                : null,
            async cn => new IOwnedIssuedFile?[]
            {
                await issuedOvpnFileQueryService.GetByCommonNameAndVpnServerIdAndIsRevoked(cn, vpnServerId, false, ct),
                await issuedOvpnFileQueryService.GetByCommonNameAndVpnServerIdAndIsRevoked(cn, vpnServerId, true, ct),
            });

    public Task<bool> CanAccessXrayLinkAsync(IssuedFileScope scope, int vpnServerId, int? linkId,
        string? commonName, CancellationToken ct) =>
        CanAccessAsync(scope, vpnServerId, linkId, commonName,
            async id => await issuedXrayClientLinkQueryService.GetById(id, ct) is { } f
                ? (f.VpnServerId, f.CommonName, f)
                : null,
            async cn => new IOwnedIssuedFile?[]
            {
                await issuedXrayClientLinkQueryService.GetByCommonNameAndVpnServerIdAndIsRevoked(cn, vpnServerId, false, ct),
                await issuedXrayClientLinkQueryService.GetByCommonNameAndVpnServerIdAndIsRevoked(cn, vpnServerId, true, ct),
            });

    private static async Task<bool> CanAccessAsync(
        IssuedFileScope scope,
        int vpnServerId,
        int? fileId,
        string? commonName,
        Func<int, Task<(int VpnServerId, string CommonName, IOwnedIssuedFile File)?>> loadById,
        Func<string, Task<IOwnedIssuedFile?[]>> loadByCommonName)
    {
        if (scope.IsUnrestricted)
            return true;

        if (fileId is { } id)
        {
            if (await loadById(id) is not { } found)
                return true;
            // Mismatching server / common name: the service will report "not found" for this request.
            if (found.VpnServerId != vpnServerId
                || (commonName is not null && !string.Equals(found.CommonName, commonName, StringComparison.Ordinal)))
                return true;
            return scope.Owns(found.File);
        }

        if (string.IsNullOrWhiteSpace(commonName))
            return true;

        foreach (var file in await loadByCommonName(commonName))
        {
            if (file is not null && !scope.Owns(file))
                return false;
        }

        return true;
    }
}
