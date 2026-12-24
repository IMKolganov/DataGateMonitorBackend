namespace DataGateMonitor.Services.DataGateOpenVpnManager;

/// <summary>The VPN node reported that the client certificate is missing in its PKI, so there is nothing to revoke there.</summary>
public sealed class OvpnCertificateNotFoundException(string message) : InvalidOperationException(message)
{
    public const string ErrorCode = "CERTIFICATE_NOT_FOUND";
}
