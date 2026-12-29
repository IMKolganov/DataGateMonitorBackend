using System.Diagnostics.Metrics;

namespace DataGateMonitor.Services.ClientDiagnostics;

public interface IClientDiagnosticsMetrics
{
    void Record(string status, string? code = null);
    void RecordRequestRejected(int statusCode);
    void RecordRetentionDeleted(long reports, long attempts);
}

public sealed class ClientDiagnosticsMetrics : IClientDiagnosticsMetrics, IDisposable
{
    private readonly Meter _meter = new("DataGateMonitor.ClientDiagnostics", "1.0.0");
    private readonly Counter<long> _reports;
    private readonly Counter<long> _requestsRejected;
    private readonly Counter<long> _retentionDeleted;

    public ClientDiagnosticsMetrics()
    {
        _reports = _meter.CreateCounter<long>("client_diagnostics_reports");
        _requestsRejected = _meter.CreateCounter<long>("client_diagnostics_requests_rejected");
        _retentionDeleted = _meter.CreateCounter<long>("client_diagnostics_retention_deleted");
    }

    public void Record(string status, string? code = null) =>
        _reports.Add(1, new KeyValuePair<string, object?>("status", status), new KeyValuePair<string, object?>("code", code ?? ""));

    public void RecordRequestRejected(int statusCode) =>
        _requestsRejected.Add(1, new KeyValuePair<string, object?>("http_status", statusCode));

    public void RecordRetentionDeleted(long reports, long attempts)
    {
        _retentionDeleted.Add(reports, new KeyValuePair<string, object?>("table", "reports"));
        _retentionDeleted.Add(attempts, new KeyValuePair<string, object?>("table", "attempts"));
    }

    public void Dispose() => _meter.Dispose();
}
