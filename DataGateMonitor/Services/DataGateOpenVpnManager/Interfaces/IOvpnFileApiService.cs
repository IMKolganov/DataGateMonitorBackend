using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Responses;

namespace DataGateMonitor.Services.DataGateOpenVpnManager.Interfaces;

/// <summary>
/// Application service for issued OpenVPN client files (.ovpn via DataGateOpenVpnManager).
/// Persistence uses <see cref="IssuedOvpnFile"/>. Xray VLESS links use
/// <c>IXrayClientLinkService</c> and <see cref="IssuedXrayClientLink"/> instead.
/// </summary>
public interface IOvpnFileApiService
{
    Task<IssuedOvpnFile> GetByToken(string token, CancellationToken cancellationToken
        , bool isRevoked = false);
    Task<List<IssuedOvpnFile>> GetAllByVpnServerId(int vpnServerId, CancellationToken cancellationToken);
    Task<List<IssuedOvpnFile>> GetAllByExternalId(string externalId, 
        CancellationToken cancellationToken);

    Task<List<(IssuedOvpnFile File, IssuedOvpnFileToken? Token)>> GetAllByVpnServerIdWithToken(int vpnServerId,
        CancellationToken cancellationToken, bool isRevoked = false);

    Task<List<IssuedOvpnFile>> GetAllByExternalIdAndVpnServerId(int vpnServerId, string externalId,
        CancellationToken cancellationToken, bool isRevoked = false);
    Task<List<(IssuedOvpnFile File, IssuedOvpnFileToken? Token)>> 
        GetAllByExternalIdAndVpnServerIdWithToken(int vpnServerId, string externalId, 
            CancellationToken cancellationToken, bool isRevoked = false);
    
    Task<IssuedOvpnFile> AddOvpnFile(AddFileRequest request, 
        CancellationToken cancellationToken);
    Task<(IssuedOvpnFile File, IssuedOvpnFileToken Token)> AddOvpnFileWithToken(AddFileRequest request, 
        CancellationToken cancellationToken);
    
    Task<IssuedOvpnFile> RevokeOvpnFile(RevokeFileRequest request,
        CancellationToken cancellationToken);

    /// <summary>Same as <see cref="RevokeOvpnFile"/> but proceeds when the node has no certificate for the file.</summary>
    Task<IssuedOvpnFile> RevokeOvpnFileWithoutCertificate(RevokeFileRequest request,
        CancellationToken cancellationToken);

    Task<DownloadFileResponse> DownloadOvpnFile(DownloadFileRequest request,
        CancellationToken cancellationToken, bool isRevoked = false);
    
    Task<DownloadFileResponse> DownloadOvpnFileByCn(DownloadFileByCnRequest request,
        CancellationToken cancellationToken, bool isRevoked = false);
}