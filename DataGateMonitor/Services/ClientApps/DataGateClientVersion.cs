using System.Text.RegularExpressions;

namespace DataGateMonitor.Services.ClientApps;

/// <summary>DataGate app platform and version parsed out of OpenVPN peer info.</summary>
public sealed partial record DataGateClientVersion(string Platform, Version Version, string Raw)
{
    /// <summary>Same major.minor: this many releases behind counts as far outdated.</summary>
    public const int OutdatedBuildLag = 5;

    // "3.11.7_datagate_android_1.0.17", "datagate_windows_1.0.26", "DataGateMac_1.0.6"
    [GeneratedRegex(@"(?:(?:^|_)datagate_(?<platform>[a-z]+)|^DataGate(?<platform>Mac))_(?<version>\d+(\.\d+){1,3})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static DataGateClientVersion? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var match = Pattern().Match(raw.Trim());
        return match.Success && System.Version.TryParse(match.Groups["version"].Value, out var version)
            ? new DataGateClientVersion(match.Groups["platform"].Value.ToLowerInvariant(), version, raw.Trim())
            : null;
    }

    /// <summary>
    /// The app version may sit in <c>IV_VER</c> (Android) or <c>IV_GUI_VER</c>, and on Windows the two
    /// can disagree, so the higher one wins.
    /// </summary>
    public static DataGateClientVersion? FromPeerInfo(string? ivVer, string? ivGuiVer)
    {
        var fromVer = Parse(ivVer);
        var fromGui = Parse(ivGuiVer);
        if (fromVer is null || fromGui is null)
            return fromVer ?? fromGui;

        return fromGui.Version > fromVer.Version ? fromGui : fromVer;
    }

    public bool IsFarBehind(Version latest) =>
        Version < latest
        && (Version.Major != latest.Major
            || Version.Minor != latest.Minor
            || latest.Build - Version.Build >= OutdatedBuildLag);
}
