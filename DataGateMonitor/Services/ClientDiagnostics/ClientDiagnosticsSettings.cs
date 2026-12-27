using DataGateMonitor.Configurations;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;

namespace DataGateMonitor.Services.ClientDiagnostics;

/// <summary>Always-valid view of <see cref="ClientDiagnosticsOptions"/>: a normalized copy, refreshed on appsettings reload.</summary>
public interface IClientDiagnosticsSettings
{
    ClientDiagnosticsOptions Current { get; }
}

public sealed class ClientDiagnosticsSettings : IClientDiagnosticsSettings, IDisposable
{
    private readonly ILogger<ClientDiagnosticsSettings> _logger;
    private readonly IDisposable? _subscription;
    private volatile ClientDiagnosticsOptions _current;

    public ClientDiagnosticsSettings(IOptionsMonitor<ClientDiagnosticsOptions> monitor, ILogger<ClientDiagnosticsSettings> logger)
    {
        _logger = logger;
        _current = Snapshot(monitor.CurrentValue);
        _subscription = monitor.OnChange(o => _current = Snapshot(o));
    }

    public ClientDiagnosticsOptions Current => _current;

    private ClientDiagnosticsOptions Snapshot(ClientDiagnosticsOptions source)
    {
        // Copy first so normalization never mutates the bound options object.
        ClientDiagnosticsOptions copy;
        try
        {
            copy = JsonConvert.DeserializeObject<ClientDiagnosticsOptions>(JsonConvert.SerializeObject(source)) ?? new();
            if (copy.Platforms.Comparer != StringComparer.OrdinalIgnoreCase)
                copy.Platforms = new Dictionary<string, ClientDiagnosticsPlatformOptions>(copy.Platforms, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ClientDiagnostics options could not be read; diagnostics stay disabled.");
            return new ClientDiagnosticsOptions { Enabled = false };
        }

        var changes = copy.Normalize();
        if (changes.Count > 0)
            _logger.LogWarning("ClientDiagnostics options corrected: {Changes}", string.Join(" ", changes));
        return copy;
    }

    public void Dispose() => _subscription?.Dispose();
}
