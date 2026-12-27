using DataGateMonitor.Configurations;
using DataGateMonitor.SharedModels.ClientDiagnostics;

namespace DataGateMonitor.Services.ClientDiagnostics;

public interface IClientDiagnosticsPolicyService
{
    /// <param name="platform">Client platform (e.g. from X-Client-Name or ?platform=). null = global policy.</param>
    /// <param name="clientVersion">Client version (e.g. from X-Client-Version). null = no version gating.</param>
    ClientDiagnosticPolicyResponse GetPolicy(string? platform, string? clientVersion);
}

/// <summary>
/// Read-only description of what clients may do. Pure configuration: no database, no side effects, cannot fail because of storage.
/// The policy never widens authorization, quota, subscription or server-eligibility rules.
/// </summary>
public sealed class ClientDiagnosticsPolicyService(IClientDiagnosticsSettings settings) : IClientDiagnosticsPolicyService
{
    public ClientDiagnosticPolicyResponse GetPolicy(string? platform, string? clientVersion)
    {
        var o = settings.Current;
        var p = o.Policy;

        var enabled = o.Enabled;
        var autoFailover = p.AutomaticFailoverEnabled;
        var manualFailover = p.ManualSelectionFailoverEnabled;

        var canonicalPlatform = CanonicalPlatform(platform);
        if (canonicalPlatform is not null && o.Platforms.TryGetValue(canonicalPlatform, out var po))
        {
            if (po.Enabled is bool pe)
                enabled = enabled && pe;
            if (po.AutomaticFailoverEnabled is bool pa)
                autoFailover = pa;
            if (po.ManualSelectionFailoverEnabled is bool pm)
                manualFailover = pm;

            if (!MeetsMinimum(clientVersion, po.MinClientVersion))
            {
                enabled = false;
                autoFailover = false;
                manualFailover = false;
            }
        }

        // Failover is meaningless (and unsafe) without diagnostics; never offer it when the feature is off.
        if (!enabled)
        {
            autoFailover = false;
            manualFailover = false;
        }

        return new ClientDiagnosticPolicyResponse
        {
            SchemaVersion = ClientDiagnosticWire.CurrentSchemaVersion,
            PolicyVersion = p.PolicyVersion,
            DiagnosticsEnabled = enabled,
            ConnectionReportsEnabled = enabled && o.ConnectionReportsEnabled,
            FailureReportsEnabled = enabled && o.FailureReportsEnabled,
            AutomaticFailoverEnabled = autoFailover,
            ManualSelectionFailoverEnabled = manualFailover,
            SameServerRetryCount = p.SameServerRetryCount,
            TransportTimeoutMs = p.TransportTimeoutMs,
            VpnHandshakeTimeoutMs = p.VpnHandshakeTimeoutMs,
            MaxAlternativeServers = p.MaxAlternativeServers,
            ServerCooldownSeconds = p.ServerCooldownSeconds,
            MaxRecoveryDurationSeconds = p.MaxRecoveryDurationSeconds,
            InitialRecoveryDelaySeconds = p.InitialRecoveryDelaySeconds,
            MaxRecoveryDelaySeconds = p.MaxRecoveryDelaySeconds,
            RetryJitterPercent = p.RetryJitterPercent,
            PolicyCacheSeconds = p.PolicyCacheSeconds,
            SuccessfulSessionSampleRate = p.SuccessfulSessionSampleRate,
            MaxBatchReports = Math.Min(o.MaxBatchReports, ClientDiagnosticLimits.MaxBatchReports),
            MaxReportBytes = Math.Min(o.MaxReportBytes, ClientDiagnosticLimits.MaxReportBytes),
            ImportedProfilesAutoReplacementAllowed = false
        };
    }

    private static string? CanonicalPlatform(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform))
            return null;
        var p = platform.Trim();
        // X-Client-Name values are lower-case ("mac"); the wire platform names are not.
        if (p.Equals("mac", StringComparison.OrdinalIgnoreCase))
            return ClientDiagnosticWire.Platforms.MacOS;
        foreach (var known in ClientDiagnosticWire.Platforms.All)
            if (known.Equals(p, StringComparison.OrdinalIgnoreCase))
                return known;
        return p;
    }

    /// <summary>
    /// True when <paramref name="version"/> is at least <paramref name="minimum"/>. A missing or unparseable version
    /// does NOT meet a configured minimum (same rule for policy and ingest). No minimum = always true.
    /// </summary>
    public static bool MeetsMinimum(string? version, string? minimum)
    {
        if (string.IsNullOrWhiteSpace(minimum))
            return true;
        if (string.IsNullOrWhiteSpace(version) || Parse(version).Length == 0)
            return false;
        return CompareVersions(version, minimum) >= 0;
    }

    /// <summary>Dotted numeric comparison ("1.0.13" &gt; "1.0.9"); non-numeric suffixes ("(123)", "-beta") are ignored. Unparseable = equal.</summary>
    public static int CompareVersions(string left, string right)
    {
        var a = Parse(left);
        var b = Parse(right);
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y)
                return x.CompareTo(y);
        }
        return 0;
    }

    private static long[] Parse(string v)
    {
        var parts = new List<long>();
        foreach (var segment in v.Trim().Split('.'))
        {
            var digits = new string(segment.TakeWhile(char.IsAsciiDigit).ToArray());
            if (digits.Length == 0 || !long.TryParse(digits, out var n))
                break;
            parts.Add(n);
        }
        return parts.ToArray();
    }
}
