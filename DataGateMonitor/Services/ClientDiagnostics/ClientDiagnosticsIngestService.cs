using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.GeoLite.Interfaces;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using W = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire;

namespace DataGateMonitor.Services.ClientDiagnostics;

/// <param name="UserId">From validated JWT claims only (null for anonymous callers).</param>
/// <param name="RemoteIp">Used transiently for coarse country attribution; never stored.</param>
public sealed record ClientDiagnosticsIngestContext(int? UserId, string? RemoteIp);

public interface IClientDiagnosticsIngestService
{
    Task<ClientDiagnosticBatchResponse> IngestAsync(
        IReadOnlyList<JToken> reports,
        ClientDiagnosticsIngestContext context,
        CancellationToken cancellationToken);
}

public sealed class ClientDiagnosticsIngestService(
    ApplicationDbContext db,
    IClientDiagnosticsSettings settings,
    IClientDiagnosticReportValidator validator,
    IClientNetworkAttributionResolver attribution,
    IClientDiagnosticsMetrics metrics,
    TimeProvider timeProvider,
    ILogger<ClientDiagnosticsIngestService> logger) : IClientDiagnosticsIngestService
{
    public async Task<ClientDiagnosticBatchResponse> IngestAsync(
        IReadOnlyList<JToken> reports,
        ClientDiagnosticsIngestContext context,
        CancellationToken cancellationToken)
    {
        var options = settings.Current;
        var now = timeProvider.GetUtcNow();
        var results = new ClientDiagnosticIngestResponse?[reports.Count];

        if (!options.Enabled)
        {
            for (var i = 0; i < reports.Count; i++)
                results[i] = Result(ClientDiagnosticReportValidator.TryReadReportId(reports[i]), W.IngestStatuses.Disabled,
                    W.RejectCodes.DiagnosticsDisabled, "Diagnostics ingestion is disabled. Stop sending and re-read the policy.");
            return Finish(results, options);
        }

        // 1) Validate everything; a bad report never affects its neighbours.
        //    Valid occurrences of one reportId are grouped: only the first one is persisted, the others follow its fate (step 5).
        var pending = new List<(int Index, ClientDiagnosticReport Entity, ClientDiagnosticReportRequest Request)>();
        var canonicalIndex = new Dictionary<Guid, int>();
        var followers = new List<(int Index, Guid ReportId, bool Conflicting)>();
        for (var i = 0; i < reports.Count; i++)
        {
            var v = validator.Validate(reports[i], options, now);
            if (!v.IsValid)
            {
                results[i] = Result(v.Failure!.ReportId, W.IngestStatuses.Rejected, v.Failure.Code, v.Failure.Message);
                continue;
            }

            var gate = Gate(v.Report!, options);
            if (gate is not null)
            {
                results[i] = Result(v.Report!.ReportId, W.IngestStatuses.Rejected, gate, "Reports of this kind are currently not accepted.");
                continue;
            }

            var reportId = v.Report!.ReportId;
            if (canonicalIndex.TryGetValue(reportId, out var first))
            {
                followers.Add((i, reportId, !JToken.DeepEquals(reports[first], reports[i])));
                continue;
            }

            canonicalIndex[reportId] = i;
            pending.Add((i, v.Report, v.Request!));
        }

        if (pending.Count > 0)
        {
            try
            {
                await StoreAsync(pending, results, context, now, options, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Diagnostics storage must never surface as a 500 to the client: ask it to retry later.
                logger.LogWarning(ex, "Client diagnostics storage failed ({Count} reports).", pending.Count);
                foreach (var p in pending.Where(p => results[p.Index] is null))
                    results[p.Index] = RetryLater(p.Entity.ReportId, options);
            }
        }

        // 5) A repeated occurrence is acknowledged only as strongly as the first one: Duplicate means "stored", never "seen".
        foreach (var f in followers)
        {
            var first = results[canonicalIndex[f.ReportId]];
            results[f.Index] = first?.Status switch
            {
                W.IngestStatuses.Accepted or W.IngestStatuses.Duplicate => Result(f.ReportId, W.IngestStatuses.Duplicate,
                    f.Conflicting ? W.RejectCodes.ConflictingPayload : null,
                    f.Conflicting ? "A different body with the same reportId was sent in this batch; the first one was kept." : null),
                null or W.IngestStatuses.RetryLater => RetryLater(f.ReportId, options, first?.RetryAfterSeconds),
                _ => Result(f.ReportId, first.Status, first.Code, first.Message)
            };
        }

        return Finish(results, options);
    }

    private async Task StoreAsync(
        List<(int Index, ClientDiagnosticReport Entity, ClientDiagnosticReportRequest Request)> pending,
        ClientDiagnosticIngestResponse?[] results,
        ClientDiagnosticsIngestContext context,
        DateTimeOffset now,
        ClientDiagnosticsOptions options,
        CancellationToken ct)
    {
        // 2) Cheap duplicate pre-check. The unique index is still the real guard (see the slow path).
        var ids = pending.Select(p => p.Entity.ReportId).ToList();
        var existing = (await db.ClientDiagnosticReports.AsNoTracking()
                .Where(r => ids.Contains(r.ReportId)).Select(r => r.ReportId).ToListAsync(ct))
            .ToHashSet();

        var toInsert = new List<(int Index, ClientDiagnosticReport Entity)>();
        foreach (var p in pending)
        {
            if (existing.Contains(p.Entity.ReportId))
                results[p.Index] = Result(p.Entity.ReportId, W.IngestStatuses.Duplicate);
            else
                toInsert.Add((p.Index, p.Entity));
        }

        if (toInsert.Count == 0)
            return;

        // 3) Server-side fields. Attempts that were already stored (same attemptId re-reported) are not stored twice.
        var attemptIds = toInsert.SelectMany(t => t.Entity.Attempts).Where(a => a.AttemptId.HasValue)
            .Select(a => a.AttemptId!.Value).Distinct().ToList();
        var knownAttempts = await KnownAttemptIdsAsync(attemptIds, ct);

        var requestByIndex = pending.ToDictionary(p => p.Index, p => p.Request);
        var geo = await attribution.ResolveAsync(context.RemoteIp, ct);
        var seenAttempts = new HashSet<Guid>(knownAttempts);
        var maxDelay = TimeSpan.FromMinutes(options.Network.MaxAttributionDelayMinutes);

        foreach (var (index, entity) in toInsert)
        {
            entity.ReceivedAtUtc = now;
            entity.UserId = context.UserId;

            var viaVpn = requestByIndex[index].Network?.UploadedThroughVpn == true ||
                         string.Equals(entity.NetworkType, W.NetworkTypes.Vpn, StringComparison.Ordinal);
            if (viaVpn)
            {
                entity.NetworkAttributionSource = ClientNetworkAttribution.SourceSkippedVpn;
                entity.NetworkAttributionConfidence = ClientNetworkAttribution.ConfidenceNone;
            }
            else if (now - entity.OccurredAtUtc > maxDelay)
            {
                // Delayed offline upload: the upload address is not the network the event happened on.
                entity.NetworkAttributionSource = ClientNetworkAttribution.SourceSkippedDelayed;
                entity.NetworkAttributionConfidence = ClientNetworkAttribution.ConfidenceNone;
            }
            else
            {
                entity.CountryCode = geo.CountryCode;
                entity.Asn = geo.Asn;
                entity.NetworkAttributionSource = geo.Source;
                entity.NetworkAttributionConfidence = geo.Confidence;
            }

            entity.Attempts = entity.Attempts
                .Where(a => a.AttemptId is null || seenAttempts.Add(a.AttemptId.Value))
                .ToList();
            foreach (var a in entity.Attempts)
            {
                a.ReceivedAtUtc = now;
                if (a.OccurredAtUtc == default)
                    a.OccurredAtUtc = entity.OccurredAtUtc;
            }
        }

        // Attempts are always written in ascending AttemptId order: concurrent transactions then take their unique-index locks in the
        // same order, which rules out lock-order deadlocks between requests that share attempts.
        foreach (var (_, entity) in toInsert)
            entity.Attempts = SortedByAttemptId(entity.Attempts);

        // 4) Fast path: one round trip for the whole batch.
        foreach (var (_, entity) in toInsert)
            db.ClientDiagnosticReports.Add(entity);

        try
        {
            await db.SaveChangesAsync(ct);
            foreach (var (index, entity) in toInsert)
                results[index] = Result(entity.ReportId, W.IngestStatuses.Accepted);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ClassifyUnique(ex) != UniqueViolationKind.None)
        {
            if (ClassifyUnique(ex) == UniqueViolationKind.None)
                throw;
            // A concurrent request inserted one of our reportIds or attemptIds between the pre-check and now (or the database
            // picked this transaction as a deadlock victim). Each report is retried on its own.
            db.ChangeTracker.Clear();
        }

        // 5) Slow path: one report at a time, so a collision only affects the report that has it.
        foreach (var (index, entity) in toInsert)
            results[index] = await StoreSingleAsync(entity, options, ct);
    }

    /// <summary>
    /// Stores one report. A reportId collision means "already stored" (Duplicate). An attemptId collision never turns the report
    /// into a duplicate: the already-known attempts are dropped and the report is stored without them.
    /// </summary>
    private async Task<ClientDiagnosticIngestResponse> StoreSingleAsync(ClientDiagnosticReport entity, ClientDiagnosticsOptions options, CancellationToken ct)
    {
        const int maxTries = 4;
        for (var attempt = 0; attempt < maxTries; attempt++)
        {
            ResetForRetry(entity);
            db.ClientDiagnosticReports.Add(entity);
            try
            {
                await db.SaveChangesAsync(ct);
                return Result(entity.ReportId, W.IngestStatuses.Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ClassifyUnique(ex) != UniqueViolationKind.None)
            {
                var kind = ClassifyUnique(ex);
                db.ChangeTracker.Clear();
                if (kind == UniqueViolationKind.Deadlock)
                {
                    await Task.Delay(Random.Shared.Next(10, 60), ct);
                    continue;
                }
                if (kind == UniqueViolationKind.Report)
                    return Result(entity.ReportId, W.IngestStatuses.Duplicate);

                if (kind == UniqueViolationKind.Other)
                    return RetryLater(entity.ReportId, options);

                // Attempt collision: someone stored one of our attempts meanwhile. Drop exactly the known ones and retry.
                var ours = entity.Attempts.Where(a => a.AttemptId.HasValue).Select(a => a.AttemptId!.Value).ToList();
                var known = await KnownAttemptIdsAsync(ours, ct);
                if (known.Count == 0)
                    return RetryLater(entity.ReportId, options);
                entity.Attempts = entity.Attempts.Where(a => a.AttemptId is null || !known.Contains(a.AttemptId.Value)).ToList();
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        return RetryLater(entity.ReportId, options);
    }

    private async Task<HashSet<Guid>> KnownAttemptIdsAsync(List<Guid> attemptIds, CancellationToken ct)
    {
        if (attemptIds.Count == 0)
            return [];
        var known = await db.ClientConnectionAttempts.AsNoTracking()
            .Where(a => a.AttemptId != null && attemptIds.Contains(a.AttemptId.Value))
            .Select(a => a.AttemptId!.Value).Distinct().ToListAsync(ct);
        return known.ToHashSet();
    }

    private static List<ClientConnectionAttempt> SortedByAttemptId(List<ClientConnectionAttempt> attempts) =>
        attempts.OrderBy(a => a.AttemptId ?? Guid.Empty).ThenBy(a => a.Ordinal).ToList();

    private static void ResetForRetry(ClientDiagnosticReport entity)
    {
        entity.Id = 0;
        foreach (var a in entity.Attempts)
        {
            a.Id = 0;
            a.ReportRowId = 0;
        }
    }

    internal enum UniqueViolationKind { None, Report, Attempt, Other, Deadlock }

    /// <summary>
    /// Which unique rule was violated. PostgreSQL 23505 is read by constraint/index name; SQLite (tests) by the column list in the message.
    /// Anything unrecognised is <see cref="UniqueViolationKind.Other"/>, never mistaken for a duplicate report.
    /// </summary>
    internal static UniqueViolationKind ClassifyUnique(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            var type = e.GetType().Name;
            if (type == "PostgresException")
            {
                var state = e.GetType().GetProperty("SqlState")?.GetValue(e) as string;
                if (state == "23505")
                    return Kind(e.GetType().GetProperty("ConstraintName")?.GetValue(e) as string ?? string.Empty);
                if (state is "40P01" or "40001")   // deadlock_detected / serialization_failure: safe to retry the report
                    return UniqueViolationKind.Deadlock;
            }
            if (type == "SqliteException" && e.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase))
                return Kind(e.Message);
        }
        return UniqueViolationKind.None;

        static UniqueViolationKind Kind(string text) =>
            text.Contains("AttemptId", StringComparison.OrdinalIgnoreCase) ? UniqueViolationKind.Attempt
            : text.Contains("ReportId", StringComparison.OrdinalIgnoreCase) ? UniqueViolationKind.Report
            : UniqueViolationKind.Other;
    }

    /// <summary>True for any unique violation (kept for callers that only need yes/no).</summary>
    internal static bool IsUniqueViolation(Exception ex) =>
        ClassifyUnique(ex) is UniqueViolationKind.Report or UniqueViolationKind.Attempt or UniqueViolationKind.Other;

    /// <summary>Returns a reject code when options or platform rollout say this kind of report is not wanted.</summary>
    private static string? Gate(ClientDiagnosticReport r, ClientDiagnosticsOptions options)
    {
        if (options.Platforms.TryGetValue(r.Platform, out var platform))
        {
            if (platform.Enabled == false)
                return W.RejectCodes.PlatformDisabled;
            if (!ClientDiagnosticsPolicyService.MeetsMinimum(r.ClientVersion, platform.MinClientVersion))
                return W.RejectCodes.PlatformDisabled;
        }

        var isSuccess = ClientDiagnosticEventKinds.IsSuccess(r.EventType);
        if (isSuccess && !options.ConnectionReportsEnabled)
            return W.RejectCodes.ConnectionReportsDisabled;
        if (ClientDiagnosticEventKinds.IsFailure(r) && !options.FailureReportsEnabled)
            return W.RejectCodes.FailureReportsDisabled;
        return null;
    }

    private ClientDiagnosticBatchResponse Finish(ClientDiagnosticIngestResponse?[] results, ClientDiagnosticsOptions options)
    {
        var response = new ClientDiagnosticBatchResponse();
        foreach (var r in results)
        {
            // Defensive: an unresolved slot is retried, with a positive delay, never silently acknowledged.
            var item = r ?? RetryLater(null, options);
            if (item.Status == W.IngestStatuses.RetryLater)
                item.RetryAfterSeconds = ClampRetryAfter(item.RetryAfterSeconds ?? options.StorageRetryAfterSeconds);
            response.Results.Add(item);
            switch (item.Status)
            {
                case W.IngestStatuses.Accepted: response.Accepted++; break;
                case W.IngestStatuses.Duplicate: response.Duplicates++; break;
                case W.IngestStatuses.RetryLater: response.RetryLater++; break;
                default: response.Rejected++; break; // Rejected and Disabled: do not retry
            }
            metrics.Record(item.Status, item.Code);
        }
        return response;
    }

    internal static int ClampRetryAfter(int seconds) => Math.Clamp(seconds, 1, ClientDiagnosticLimits.MaxRetryAfterSeconds);

    private static ClientDiagnosticIngestResponse Result(Guid? id, string status, string? code = null, string? message = null) =>
        new() { ReportId = id, Status = status, Code = code, Message = message };

    private static ClientDiagnosticIngestResponse RetryLater(Guid? id, ClientDiagnosticsOptions options, int? retryAfterSeconds = null) =>
        new()
        {
            ReportId = id,
            Status = W.IngestStatuses.RetryLater,
            Code = W.RejectCodes.StorageUnavailable,
            RetryAfterSeconds = ClampRetryAfter(retryAfterSeconds ?? options.StorageRetryAfterSeconds)
        };
}

/// <summary>Classifies stored events for gating and analytics.</summary>
public static class ClientDiagnosticEventKinds
{
    private static readonly HashSet<string> Success = new(StringComparer.Ordinal)
    {
        W.EventTypes.ConnectionEstablished, W.EventTypes.TunnelEstablished, W.EventTypes.TunnelRecovered,
        W.EventTypes.ConnectionRestored, W.EventTypes.ReconnectSucceeded, W.EventTypes.FailoverSucceeded,
        W.EventTypes.ConfigurationReceived
    };

    public static bool IsSuccess(string eventType) => Success.Contains(eventType);

    public static bool IsFailure(ClientDiagnosticReport r) =>
        !IsSuccess(r.EventType) &&
        (W.EventTypes.InfrastructureFailure.Contains(r.EventType) ||
         W.EventTypes.PolicyRejection.Contains(r.EventType) ||
         W.EventTypes.UnexpectedDisconnect.Contains(r.EventType) ||
         r.EventType is W.EventTypes.ConnectionAttemptFailed or W.EventTypes.ReconnectFailed or W.EventTypes.FailoverFailed
             or W.EventTypes.NonFatalError ||
         r.Severity is W.Severities.Error or W.Severities.Critical);
}
