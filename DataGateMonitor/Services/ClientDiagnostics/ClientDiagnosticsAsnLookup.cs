using System.Net;
using DataGateMonitor.Configurations;
using MaxMind.GeoIP2;

namespace DataGateMonitor.Services.ClientDiagnostics;

/// <summary>Optional offline ASN lookup. Never throws; null means "unknown".</summary>
public interface IClientDiagnosticsAsnLookup
{
    int? TryGetAsn(string? ipAddress);
}

/// <summary>
/// Reads an operator-supplied MaxMind GeoLite2-ASN .mmdb from <c>ClientDiagnostics:Network:AsnDatabasePath</c>.
/// Nothing is downloaded, no address leaves the process, and a missing/corrupt/unconfigured file simply yields null
/// (the file is re-checked at most every few minutes, so dropping it in later works without a restart).
/// </summary>
public sealed class MaxMindClientDiagnosticsAsnLookup(
    IClientDiagnosticsSettings settings,
    ILogger<MaxMindClientDiagnosticsAsnLookup> logger,
    TimeProvider timeProvider) : IClientDiagnosticsAsnLookup, IDisposable
{
    private static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(10);
    private readonly object _gate = new();
    private DatabaseReader? _reader;
    private string? _openedPath;
    private DateTimeOffset _nextAttempt = DateTimeOffset.MinValue;

    public int? TryGetAsn(string? ipAddress)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(ipAddress) || !IPAddress.TryParse(ipAddress, out var ip))
                return null;
            var reader = GetReader();
            if (reader is null)
                return null;
            return reader.TryAsn(ip, out var response) && response?.AutonomousSystemNumber is { } asn && asn is > 0 and <= int.MaxValue
                ? (int)asn
                : null;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Client diagnostics ASN lookup failed.");
            return null;
        }
    }

    private DatabaseReader? GetReader()
    {
        var path = settings.Current.Network.AsnDatabasePath;
        lock (_gate)
        {
            if (!string.Equals(path, _openedPath, StringComparison.Ordinal))
            {
                _reader?.Dispose();
                _reader = null;
                _openedPath = path;
                _nextAttempt = DateTimeOffset.MinValue;
            }

            if (_reader is not null || string.IsNullOrWhiteSpace(path))
                return _reader;

            var now = timeProvider.GetUtcNow();
            if (now < _nextAttempt)
                return null;
            _nextAttempt = now + RetryEvery;

            try
            {
                if (!File.Exists(path))
                {
                    logger.LogWarning("Client diagnostics ASN database not found at the configured path; ASN stays empty.");
                    return null;
                }
                _reader = new DatabaseReader(path);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Client diagnostics ASN database could not be opened; ASN stays empty.");
                _reader = null;
            }
            return _reader;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _reader?.Dispose();
            _reader = null;
        }
    }
}
