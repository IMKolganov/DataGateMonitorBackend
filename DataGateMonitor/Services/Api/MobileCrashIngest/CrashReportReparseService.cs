using DataGateMonitor.DataBase.Contexts;
using Microsoft.EntityFrameworkCore;

namespace DataGateMonitor.Services.Api.MobileCrashIngest;

public interface ICrashReportReparseService
{
    /// <summary>Parses stored "failed" reports again and fills the fields of those that now parse.</summary>
    /// <returns>Number of repaired reports.</returns>
    Task<int> ReparseFailedAsync(CancellationToken cancellationToken);
}

public sealed class CrashReportReparseService(
    ApplicationDbContext dbContext,
    ICrashReportParser parser) : ICrashReportReparseService
{
    private const string Failed = "failed";
    private const string Parsed = "parsed";
    private const int BatchSize = 500;

    public async Task<int> ReparseFailedAsync(CancellationToken cancellationToken) =>
        await ReparseMobileAsync(cancellationToken) + await ReparseWindowsAsync(cancellationToken);

    private async Task<int> ReparseMobileAsync(CancellationToken cancellationToken)
    {
        var repaired = 0;
        long lastId = 0;
        while (true)
        {
            var rows = await dbContext.MobileCrashReports
                .AsTracking()
                .Where(x => x.ParseStatus == Failed && x.Id > lastId)
                .OrderBy(x => x.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (rows.Count == 0)
                return repaired;

            foreach (var row in rows)
            {
                var result = parser.Parse(row.PayloadRaw);
                if (!result.IsParsed)
                    continue;

                row.ParseStatus = Parsed;
                row.TimestampUtc = result.TimestampUtc;
                row.Process = result.Process;
                row.Thread = result.Thread;
                row.Sdk = result.Sdk;
                row.Device = result.Device;
                row.Kind = result.Kind;
                row.Exception = result.Exception;
                row.Message = result.Message;
                row.Tag = result.Tag;
                row.AppVersion = result.AppVersion;
                row.Stacktrace = result.Stacktrace;
                repaired++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            lastId = rows[^1].Id;
            dbContext.ChangeTracker.Clear();
        }
    }

    private async Task<int> ReparseWindowsAsync(CancellationToken cancellationToken)
    {
        var repaired = 0;
        long lastId = 0;
        while (true)
        {
            var rows = await dbContext.WindowsCrashReports
                .AsTracking()
                .Where(x => x.ParseStatus == Failed && x.Id > lastId)
                .OrderBy(x => x.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (rows.Count == 0)
                return repaired;

            foreach (var row in rows)
            {
                var result = parser.Parse(row.PayloadRaw);
                if (!result.IsParsed)
                    continue;

                row.ParseStatus = Parsed;
                row.TimestampUtc = result.TimestampUtc;
                row.Process = result.Process;
                row.Thread = result.Thread;
                row.Sdk = result.Sdk;
                row.Device = result.Device;
                row.Kind = result.Kind;
                row.Exception = result.Exception;
                row.Message = result.Message;
                row.Tag = result.Tag;
                row.Stacktrace = result.Stacktrace;
                repaired++;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            lastId = rows[^1].Id;
            dbContext.ChangeTracker.Clear();
        }
    }
}
