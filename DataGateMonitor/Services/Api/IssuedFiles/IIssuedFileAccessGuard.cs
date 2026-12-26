using System.Security.Claims;

namespace DataGateMonitor.Services.Api.IssuedFiles;

public interface IIssuedFileAccessGuard
{
    Task<IssuedFileScope> GetScopeAsync(ClaimsPrincipal user, CancellationToken ct);

    /// <summary>
    /// False only when the file exists on that server and belongs to someone else. A missing file passes
    /// through so the service keeps returning its usual "not found" error (clients rely on it to issue a file).
    /// </summary>
    Task<bool> CanAccessOvpnFileAsync(IssuedFileScope scope, int vpnServerId, int? fileId, string? commonName,
        CancellationToken ct);

    Task<bool> CanAccessXrayLinkAsync(IssuedFileScope scope, int vpnServerId, int? linkId, string? commonName,
        CancellationToken ct);
}
