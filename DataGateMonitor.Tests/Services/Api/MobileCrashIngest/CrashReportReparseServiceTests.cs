using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Api.MobileCrashIngest;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DataGateMonitor.Tests.Services.Api.MobileCrashIngest;

public class CrashReportReparseServiceTests
{
    private static ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DataBaseSettings:DefaultSchema"] = "public",
                ["DataBaseSettings:MigrationTable"] = "__EFMigrationsHistory"
            })
            .Build();

        return new ApplicationDbContext(options, config);
    }

    [Fact]
    public async Task ReparseFailedAsync_RepairsParsableRowsAndLeavesBrokenOnes()
    {
        await using var db = CreateContext();
        const string good = "process=app\nkind=nonfatal\nevent_info=\n\nstack";
        db.MobileCrashReports.AddRange(Mobile(good), Mobile("no header separator"));
        db.WindowsCrashReports.Add(new WindowsCrashReport
        {
            AppProcess = "app", FileName = "w.txt", PayloadRaw = good, ParseStatus = "failed"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var sut = new CrashReportReparseService(db, new CrashReportParser());

        var repaired = await sut.ReparseFailedAsync(CancellationToken.None);

        Assert.Equal(2, repaired);
        var mobile = await db.MobileCrashReports.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(new[] { "parsed", "failed" }, mobile.Select(x => x.ParseStatus));
        Assert.Equal("nonfatal", mobile[0].Kind);
        Assert.Equal("nonfatal", (await db.WindowsCrashReports.AsNoTracking().SingleAsync()).Kind);
    }

    private static MobileCrashReport Mobile(string payload) =>
        new() { AppProcess = "app", FileName = "m.txt", PayloadRaw = payload, ParseStatus = "failed" };
}
