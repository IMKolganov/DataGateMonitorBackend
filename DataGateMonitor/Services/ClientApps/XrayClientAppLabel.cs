using System.Text.RegularExpressions;
using DataGateMonitor.Models;

namespace DataGateMonitor.Services.ClientApps;

/// <summary>Builds the client string of an Xray session in the shape the dashboard already formats.</summary>
public static partial class XrayClientAppLabel
{
    // "1.0.17 (17)" -> "1.0.17"
    [GeneratedRegex(@"^\d+(\.\d+){1,3}", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingVersion();

    public static string? For(XrayClientApp seen)
    {
        if (seen.ClientName is null)
            return PlatformFromCommonName(seen.CommonName) is { } platform ? $"{platform} (old version)" : null;

        var version = LeadingVersion().Match(seen.ClientVersion ?? string.Empty);
        return version.Success ? $"datagate_{seen.ClientName}_{version.Value}" : $"datagate_{seen.ClientName}";
    }

    /// <summary>DataGate apps start the common name with a platform prefix, e.g. <c>adg-337-…</c>.</summary>
    public static string? PlatformFromCommonName(string commonName) =>
        commonName.Split('-', 2)[0] switch
        {
            "adg" => "DataGate Android",
            "adgtv" => "DataGate Android TV",
            "wdg" => "DataGate Windows",
            "mdg" => "DataGate macOS",
            "ldg" => "DataGate Linux",
            "idg" => "DataGate iOS",
            _ => null,
        };
}
