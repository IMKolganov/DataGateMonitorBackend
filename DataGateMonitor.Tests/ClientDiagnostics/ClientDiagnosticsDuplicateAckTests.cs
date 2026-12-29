using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;
using S = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.IngestStatuses;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>
/// Acknowledgement semantics: Accepted/Duplicate always mean "durably stored"; anything not stored is RetryLater (or Rejected),
/// in the original order, whatever else is in the batch.
/// </summary>
public class ClientDiagnosticsDuplicateAckTests : IAsyncLifetime
{
    private Microsoft.Data.Sqlite.SqliteConnection _conn = null!;
    private ApplicationDbContext _db = null!;
    private static readonly ClientDiagnosticsIngestContext Anon = new(null, "198.51.100.9");

    public async Task InitializeAsync() => (_conn, _db) = await ClientDiagnosticsDb.CreateSqliteAsync();

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _conn.DisposeAsync();
    }

    private Task<ClientDiagnosticBatchResponse> Send(params JObject[] reports) =>
        ClientDiagnosticsDb.Ingest(_db).IngestAsync(reports, Anon, CancellationToken.None);

    private async Task BreakStorageAsync()
    {
        await _db.Database.ExecuteSqlRawAsync("DROP TABLE \"ClientConnectionAttempts\"");
        await _db.Database.ExecuteSqlRawAsync("DROP TABLE \"ClientDiagnosticReports\"");
    }

    private static Guid Id(JObject o) => Guid.Parse(o["reportId"]!.Value<string>()!);

    private static JObject Clone(JObject o, Action<JObject>? edit = null)
    {
        var c = (JObject)o.DeepClone();
        edit?.Invoke(c);
        return c;
    }

    [Fact]
    public async Task DuplicateInsideOneSuccessfulBatch_FirstAccepted_RestDuplicate_OrderPreserved()
    {
        var a = Report();
        var b = Report();
        var res = await Send(a, b, Clone(a), Clone(b), Clone(a));

        Assert.Equal([S.Accepted, S.Accepted, S.Duplicate, S.Duplicate, S.Duplicate], res.Results.Select(r => r.Status));
        Assert.Equal([Id(a), Id(b), Id(a), Id(b), Id(a)], res.Results.Select(r => r.ReportId!.Value));
        Assert.Equal((2, 3, 0, 0), (res.Accepted, res.Duplicates, res.RetryLater, res.Rejected));
        Assert.Equal(2, await _db.ClientDiagnosticReports.CountAsync());
        Assert.All(res.Results.Where(r => r.Status == S.Duplicate), r => Assert.Null(r.Code)); // identical body: no conflict flag
    }

    [Fact]
    public async Task DuplicateWithConflictingPayload_IsDuplicate_WithCode_AndFirstBodyWins()
    {
        var a = Report(eventType: "ConnectionEstablished");
        var conflicting = Clone(a, o => o["eventType"] = "ConnectionFailed");
        var res = await Send(a, conflicting);

        Assert.Equal(S.Accepted, res.Results[0].Status);
        Assert.Equal(S.Duplicate, res.Results[1].Status);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.ConflictingPayload, res.Results[1].Code);
        Assert.Equal("ConnectionEstablished", (await _db.ClientDiagnosticReports.AsNoTracking().SingleAsync()).EventType);
    }

    [Fact]
    public async Task DuplicatesInsideBatch_WhenStorageFails_AreAllRetryLater_NeverDuplicate()
    {
        await BreakStorageAsync();
        var a = Report();
        var res = await Send(a, Clone(a), Clone(a, o => o["eventType"] = "ConnectionFailed"));

        Assert.All(res.Results, r =>
        {
            Assert.Equal(S.RetryLater, r.Status);
            Assert.NotNull(r.ReportId);
            Assert.InRange(r.RetryAfterSeconds ?? 0, 1, ClientDiagnosticLimits.MaxRetryAfterSeconds);
        });
        Assert.Equal((0, 0, 3, 0), (res.Accepted, res.Duplicates, res.RetryLater, res.Rejected));
    }

    [Fact]
    public async Task DuplicatesAcrossRequests_AreDuplicate_OnceStored()
    {
        var a = Report();
        Assert.Equal(S.Accepted, (await Send(a)).Results[0].Status);
        Assert.Equal(S.Duplicate, (await Send(Clone(a))).Results[0].Status);
        var both = await Send(Clone(a), Clone(a));
        Assert.Equal([S.Duplicate, S.Duplicate], both.Results.Select(r => r.Status));
        Assert.Equal(1, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task MixedBatch_DuplicateAcceptedRejected_KeepsOrder_AndPartialSuccess()
    {
        var a = Report();
        var b = Report();
        var bad = Report(edit: o => o.Remove("client"));
        var res = await Send(a, Clone(a), bad, b, Clone(b, o => o["severity"] = "Error"));

        Assert.Equal([S.Accepted, S.Duplicate, S.Rejected, S.Accepted, S.Duplicate], res.Results.Select(r => r.Status));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.MissingField, res.Results[2].Code);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.ConflictingPayload, res.Results[4].Code);
        Assert.Equal(2, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task MixedBatch_WhenStorageFails_RetryableStayRetryable_RejectedStayRejected()
    {
        await BreakStorageAsync();
        var a = Report();
        var b = Report();
        var bad = Report(edit: o => o.Remove("client"));
        var res = await Send(a, Clone(a), bad, b);

        Assert.Equal([S.RetryLater, S.RetryLater, S.Rejected, S.RetryLater], res.Results.Select(r => r.Status));
        Assert.Equal(bad["reportId"]!.Value<string>(), res.Results[2].ReportId?.ToString());
        Assert.Equal((0, 0, 3, 1), (res.Accepted, res.Duplicates, res.RetryLater, res.Rejected));
    }

    [Fact]
    public async Task InvalidFirstOccurrence_DoesNotBlock_ValidSecondOccurrence()
    {
        var id = Guid.NewGuid();
        var invalid = Report(reportId: id, edit: o => o.Remove("client"));
        var valid = Report(reportId: id);
        var res = await Send(invalid, valid);

        Assert.Equal([S.Rejected, S.Accepted], res.Results.Select(r => r.Status));
        Assert.Equal(1, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task GateRejectedOccurrence_DoesNotAffectAcceptedOne()
    {
        var o = Options(x => x.Platforms["Windows"] = new() { Enabled = false });
        var id = Guid.NewGuid();
        var android = Report(reportId: id);
        var windows = Report(reportId: id, edit: r => r["client"]!["platform"] = "Windows");
        var res = await ClientDiagnosticsDb.Ingest(_db, o).IngestAsync([windows, android], Anon, default);

        Assert.Equal([S.Rejected, S.Accepted], res.Results.Select(r => r.Status));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.PlatformDisabled, res.Results[0].Code);
    }

    [Fact]
    public async Task DuplicateOfAlreadyStoredReport_InsideBatch_IsDuplicateForEveryOccurrence()
    {
        var a = Report();
        await Send(a);
        var res = await Send(Clone(a), Clone(a), Report());
        Assert.Equal([S.Duplicate, S.Duplicate, S.Accepted], res.Results.Select(r => r.Status));
    }

    [Fact]
    public void RetryAfterSeconds_IsAlwaysPositive_AndBoundedByTheDocumentedLimit()
    {
        Assert.Equal(ClientDiagnosticLimits.MaxRetryAfterSeconds, Options(x => x.StorageRetryAfterSeconds = 999_999).StorageRetryAfterSeconds);
        Assert.Equal(1, Options(x => x.StorageRetryAfterSeconds = -5).StorageRetryAfterSeconds);
        Assert.Equal(1, ClientDiagnosticsIngestService.ClampRetryAfter(0));
        Assert.Equal(ClientDiagnosticLimits.MaxRetryAfterSeconds, ClientDiagnosticsIngestService.ClampRetryAfter(int.MaxValue));
    }

    [Fact]
    public async Task DisabledIngestion_PreservesValidReportIds_AndIgnoresInvalidOnes()
    {
        var o = Options(x => x.Enabled = false);
        var good = Report();
        var res = await ClientDiagnosticsDb.Ingest(_db, o).IngestAsync(
            [JToken.FromObject("not-an-object"), good, new JObject { ["reportId"] = "garbage" }], Anon, default);

        Assert.All(res.Results, r => Assert.Equal(S.Disabled, r.Status));
        Assert.Null(res.Results[0].ReportId);
        Assert.Equal(good["reportId"]!.Value<string>(), res.Results[1].ReportId?.ToString());
        Assert.Null(res.Results[2].ReportId);
        Assert.Equal(0, await _db.ClientDiagnosticReports.CountAsync());
    }

    [Fact]
    public async Task InvalidReportIds_NeverDisruptValidAcknowledgements()
    {
        var good = Report();
        var res = await Send(
            Report(edit: o => o["reportId"] = "garbage"),
            good,
            Report(edit: o => o["reportId"] = Guid.Empty.ToString()),
            Report(edit: o => o.Remove("reportId")),
            Report(edit: o => o["reportId"] = 12345));

        Assert.Equal(S.Rejected, res.Results[0].Status);
        Assert.Null(res.Results[0].ReportId);
        Assert.Equal(S.Accepted, res.Results[1].Status);
        Assert.Equal(good["reportId"]!.Value<string>(), res.Results[1].ReportId?.ToString());
        Assert.Equal(S.Rejected, res.Results[2].Status);
        Assert.Equal(S.Rejected, res.Results[3].Status);
        Assert.Equal(S.Rejected, res.Results[4].Status);
        Assert.Equal(5, res.Results.Count);
    }

    [Fact]
    public async Task RejectedReports_KeepTheirReportId_WhenItIsValid()
    {
        var id = Guid.NewGuid();
        var res = await Send(Report(reportId: id, occurred: Now.AddDays(-90)), Report(reportId: Guid.NewGuid(), edit: o => o["password"] = "x"));
        Assert.Equal(id, res.Results[0].ReportId);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.TooOld, res.Results[0].Code);
        Assert.NotNull(res.Results[1].ReportId);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.SensitiveField, res.Results[1].Code);
    }
}
