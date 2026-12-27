using DataGateMonitor.Services.GeoLite.Interfaces;

namespace DataGateMonitor.Services.ClientDiagnostics;

public sealed record ClientNetworkAttributionResult(string? CountryCode, int? Asn, string Source, string Confidence);

public static class ClientNetworkAttribution
{
    public const string SourceNone = "None";
    public const string SourceSkippedVpn = "SkippedUploadedThroughVpn";
    public const string SourceSkippedDelayed = "SkippedDelayedUpload";
    public const string SourceUploadAddressGeoLite = "UploadAddressGeoLite";
    public const string ConfidenceNone = "None";
    /// <summary>The upload address may be a VPN exit or a proxy: never better than Low.</summary>
    public const string ConfidenceLow = "Low";
}

public interface IClientNetworkAttributionResolver
{
    Task<ClientNetworkAttributionResult> ResolveAsync(string? remoteIp, CancellationToken cancellationToken);
}

/// <summary>
/// Country from the local GeoLite database for the upload address (no third-party lookups, nothing stored but the 2-letter code).
/// ASN is not available from the City database, so it stays null. Failure to resolve is never an error.
/// </summary>
public sealed class GeoLiteClientNetworkAttributionResolver(
    IGeoLiteQueryService geoLite,
    IClientDiagnosticsAsnLookup asnLookup,
    ILogger<GeoLiteClientNetworkAttributionResolver> logger) : IClientNetworkAttributionResolver
{
    private static readonly ClientNetworkAttributionResult None =
        new(null, null, ClientNetworkAttribution.SourceNone, ClientNetworkAttribution.ConfidenceNone);

    public async Task<ClientNetworkAttributionResult> ResolveAsync(string? remoteIp, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(remoteIp))
            return None;

        string? country = null;
        try
        {
            var info = await geoLite.GetGeoInfoAsync(remoteIp, cancellationToken);
            var code = info?.Country;
            if (code is { Length: 2 } && code.All(char.IsAsciiLetter))
                country = code.ToUpperInvariant();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Client diagnostics country lookup failed.");
        }

        // Optional and independent of the country lookup: either may be missing, neither may break ingestion.
        var asn = asnLookup.TryGetAsn(remoteIp);
        return country is null && asn is null
            ? None
            : new ClientNetworkAttributionResult(country, asn, ClientNetworkAttribution.SourceUploadAddressGeoLite, ClientNetworkAttribution.ConfidenceLow);
    }
}
