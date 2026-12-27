using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.DataBase.Repositories;
using DataGateMonitor.DataBase.Repositories.Queries;
using DataGateMonitor.DataBase.Services.Command;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.DataBase.UnitOfWork;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Mobile;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using Xunit;

namespace DataGateMonitor.Tests.Services.Mobile;

public class InstalledAppsServiceTests
{
    private readonly ApplicationDbContext _context = new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options,
        new ConfigurationBuilder().Build());

    private InstalledAppsService CreateSut()
    {
        var uow = new UnitOfWork(
            _context,
            Mock.Of<IDbContextFactory<ApplicationDbContext>>(),
            new RepositoryFactory(_context),
            new QueryFactory(_context));

        return new InstalledAppsService(
            new EfQueryService<DeviceInstalledApp, int>(uow),
            new EfCommandService<DeviceInstalledApp, int>(uow));
    }

    private static PutInstalledAppsRequest Snapshot(string installationId, params InstalledAppItem[] apps)
        => new() { InstallationId = installationId, Apps = [.. apps] };

    private static InstalledAppItem App(string packageName, string? label = null)
        => new() { PackageName = packageName, Label = label };

    private async Task<List<string>> StoredAsync(int userId, string installationId)
    {
        _context.ChangeTracker.Clear();
        return await _context.DeviceInstalledApps
            .Where(a => a.UserId == userId && a.InstallationId == installationId)
            .Select(a => a.PackageName)
            .OrderBy(p => p)
            .ToListAsync();
    }

    [Fact]
    public async Task Replace_FirstSnapshot_StoresEveryPackageOnce()
    {
        var result = await CreateSut().ReplaceAsync(
            Snapshot("inst", App("a.one"), App("b.two"), App("a.one")), 1, CancellationToken.None);

        Assert.Equal(2, result.Total);
        Assert.Equal(2, result.Added);
        Assert.Equal(["a.one", "b.two"], await StoredAsync(1, "inst"));
    }

    [Fact]
    public async Task Replace_NextSnapshot_AddsUpdatesAndRemoves()
    {
        await CreateSut().ReplaceAsync(
            Snapshot("inst", App("a.one", "One"), App("b.two"), App("c.three")), 1, CancellationToken.None);
        _context.ChangeTracker.Clear();

        var result = await CreateSut().ReplaceAsync(
            Snapshot("inst", App("a.one", "Renamed"), App("c.three"), App("d.four")), 1, CancellationToken.None);

        Assert.Equal((1, 1, 1), (result.Added, result.Updated, result.Removed));
        Assert.Equal(["a.one", "c.three", "d.four"], await StoredAsync(1, "inst"));
        Assert.Equal("Renamed", (await _context.DeviceInstalledApps.SingleAsync(a => a.PackageName == "a.one")).Label);
    }

    [Fact]
    public async Task Replace_LeavesOtherDevicesAndUsersAlone()
    {
        await CreateSut().ReplaceAsync(Snapshot("phone", App("a.one")), 1, CancellationToken.None);
        await CreateSut().ReplaceAsync(Snapshot("tv", App("b.two")), 1, CancellationToken.None);
        await CreateSut().ReplaceAsync(Snapshot("phone", App("c.three")), 2, CancellationToken.None);
        _context.ChangeTracker.Clear();

        await CreateSut().ReplaceAsync(Snapshot("phone"), 1, CancellationToken.None);

        Assert.Empty(await StoredAsync(1, "phone"));
        Assert.Equal(["b.two"], await StoredAsync(1, "tv"));
        Assert.Equal(["c.three"], await StoredAsync(2, "phone"));
    }

    [Fact]
    public async Task Replace_SkipsNullAndBlankEntries()
    {
        var result = await CreateSut().ReplaceAsync(
            Snapshot("inst", null!, App("  "), App(null!), App(" a.one ")), 1, CancellationToken.None);

        Assert.Equal(1, result.Total);
        Assert.Equal(["a.one"], await StoredAsync(1, "inst"));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("inst", PutInstalledAppsRequest.MaxApps + 1)]
    public void Request_OutsideTheLimits_FailsValidation(string installationId, int count)
    {
        var request = Snapshot(installationId, [.. Enumerable.Range(0, count).Select(i => App($"p{i}"))]);

        Assert.False(System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            request, new(request), null, validateAllProperties: true));
    }
}
