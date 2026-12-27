using DataGateMonitor.DataBase.Contexts;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.ClientDiagnostics;

public sealed record ClientDiagnosticsRetentionResult(long ReportsDeleted, long AttemptsDeleted, int Batches, bool Completed, long SnapshotsDeleted = 0);

public interface IClientDiagnosticsRetentionService
{
    Task<ClientDiagnosticsRetentionResult> CleanupAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Deletes expired rows of the two diagnostics tables only, in small independent transactions
/// (one DELETE per batch, keyed by primary key), so it can be stopped and restarted at any time.
/// </summary>
public sealed class ClientDiagnosticsRetentionService(
    ApplicationDbContext db,
    IClientDiagnosticsSettings settings,
    IClientDiagnosticsMetrics metrics,
    TimeProvider timeProvider,
    ILogger<ClientDiagnosticsRetentionService> logger) : IClientDiagnosticsRetentionService
{
    public async Task<ClientDiagnosticsRetentionResult> CleanupAsync(CancellationToken cancellationToken)
    {
        var r = settings.Current.Retention;
        if (!r.CleanupEnabled)
            return new ClientDiagnosticsRetentionResult(0, 0, 0, true);

        var now = timeProvider.GetUtcNow();
        var attemptCutoff = now.AddDays(-r.AttemptRetentionDays);
        var reportCutoff = now.AddDays(-r.ReportRetentionDays);

        long attempts = 0, reports = 0;
        var batches = 0;
        var completed = false;

        // Attempts first (independent retention; also keeps the cascade in the report delete cheap).
        while (batches < r.MaxBatchesPerRun)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ids = await db.ClientConnectionAttempts.AsNoTracking()
                .Where(a => a.ReceivedAtUtc < attemptCutoff)
                .OrderBy(a => a.Id).Select(a => a.Id).Take(r.BatchSize).ToListAsync(cancellationToken);
            if (ids.Count == 0) break;

            attempts += await db.ClientConnectionAttempts.Where(a => ids.Contains(a.Id)).ExecuteDeleteAsync(cancellationToken);
            batches++;
            if (r.PauseBetweenBatchesMs > 0)
                await Task.Delay(r.PauseBetweenBatchesMs, cancellationToken);
        }

        while (batches < r.MaxBatchesPerRun)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ids = await db.ClientDiagnosticReports.AsNoTracking()
                .Where(x => x.ReceivedAtUtc < reportCutoff)
                .OrderBy(x => x.Id).Select(x => x.Id).Take(r.BatchSize).ToListAsync(cancellationToken);
            if (ids.Count == 0)
            {
                completed = true;
                break;
            }

            // Remaining children (attempts with a longer retention than their report) go first, then the parents.
            attempts += await db.ClientConnectionAttempts.Where(a => ids.Contains(a.ReportRowId)).ExecuteDeleteAsync(cancellationToken);
            reports += await db.ClientDiagnosticReports.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(cancellationToken);
            batches++;
            if (r.PauseBetweenBatchesMs > 0)
                await Task.Delay(r.PauseBetweenBatchesMs, cancellationToken);
        }

        // Availability snapshots are small and independent: one bounded delete per run.
        long snapshots = 0;
        if (completed)
        {
            var snapshotCutoff = now.AddDays(-r.ReportRetentionDays);
            snapshots = await db.ClientDiagnosticServerAvailabilitySnapshots
                .Where(x => x.ObservedAtUtc < snapshotCutoff).ExecuteDeleteAsync(cancellationToken);
        }

        if (reports > 0 || attempts > 0 || snapshots > 0)
        {
            metrics.RecordRetentionDeleted(reports, attempts);
            logger.LogInformation("Client diagnostics retention removed {Reports} reports and {Attempts} attempts in {Batches} batches.",
                reports, attempts, batches);
        }

        return new ClientDiagnosticsRetentionResult(reports, attempts, batches, completed, snapshots);
    }
}
