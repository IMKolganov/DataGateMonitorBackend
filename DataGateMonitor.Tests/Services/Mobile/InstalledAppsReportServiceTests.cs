using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.DataBase.Repositories;
using DataGateMonitor.DataBase.Repositories.Queries;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.DataBase.UnitOfWork;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Mobile;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using Xunit;

namespace DataGateMonitor.Tests.Services.Mobile;

public class InstalledAppsReportServiceTests
{
    private readonly ApplicationDbContext _context = new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options,
        new ConfigurationBuilder().Build());

    public InstalledAppsReportServiceTests()
    {
        _context.Users.AddRange(
            new User { Id = 1, DisplayName = "Alice", Email = "alice@example.test" },
            new User { Id = 2, DisplayName = "Bob" });
        _context.DeviceInstalledApps.AddRange(
            App(1, "phone-1", "org.bank", "Bank"),
            App(1, "tablet-1", "org.bank", "Bank"),
            App(2, "phone-2", "org.bank", "Bank"),
            App(2, "phone-2", "org.chat", "Messenger"),
            App(1, "phone-1", "android.settings", "Settings", isSystem: true));
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    private static DeviceInstalledApp App(
        int userId, string installationId, string packageName, string label, bool isSystem = false) => new()
    {
        UserId = userId,
        InstallationId = installationId,
        PackageName = packageName,
        Label = label,
        IsSystemApp = isSystem,
    };

    private InstalledAppsReportService CreateSut()
    {
        var uow = new UnitOfWork(
            _context,
            Mock.Of<IDbContextFactory<ApplicationDbContext>>(),
            new RepositoryFactory(_context),
            new QueryFactory(_context));

        return new InstalledAppsReportService(
            new EfQueryService<DeviceInstalledApp, int>(uow),
            new EfQueryService<User, int>(uow));
    }

    [Fact]
    public async Task GetApps_ByDefault_HidesSystemAppsAndAddsTheOwner()
    {
        var result = await CreateSut().GetAppsAsync(new GetInstalledAppsRequest(), CancellationToken.None);

        Assert.Equal(4, result.Apps.TotalCount);
        Assert.DoesNotContain(result.Apps.Items, a => a.IsSystemApp);
        Assert.Equal("alice@example.test", result.Apps.Items[0].UserEmail);
    }

    [Theory]
    [InlineData("bob", null, 2)]
    [InlineData("ALICE@", null, 2)]
    [InlineData("2", null, 2)]
    [InlineData(null, "messen", 1)]
    [InlineData(null, "ORG.BANK", 3)]
    [InlineData("alice", "chat", 0)]
    public async Task GetApps_CombinesUserAndAppFilters(string? user, string? search, int expected)
    {
        var result = await CreateSut().GetAppsAsync(
            new GetInstalledAppsRequest { User = user, Search = search }, CancellationToken.None);

        Assert.Equal(expected, result.Apps.TotalCount);
    }

    [Fact]
    public async Task GetApps_ClampsPaging()
    {
        var result = await CreateSut().GetAppsAsync(
            new GetInstalledAppsRequest { Page = 0, PageSize = 100_000, IncludeSystem = true },
            CancellationToken.None);

        Assert.Equal(1, result.Apps.Page);
        Assert.Equal(GetInstalledAppsRequest.MaxPageSize, result.Apps.PageSize);
        Assert.Equal(5, result.Apps.Items.Count);
    }

    [Fact]
    public async Task GetSummary_CountsUsersAndDevicesPerPackage_MostPopularFirst()
    {
        var result = await CreateSut().GetSummaryAsync(new GetInstalledAppsRequest(), CancellationToken.None);

        Assert.Equal(2, result.Apps.TotalCount);
        var bank = result.Apps.Items[0];
        Assert.Equal(("org.bank", 2, 3), (bank.PackageName, bank.UsersCount, bank.DevicesCount));
        Assert.Equal("org.chat", result.Apps.Items[1].PackageName);
    }

    [Fact]
    public async Task GetApps_PackageName_MatchesExactlyNotByPart()
    {
        var sut = CreateSut();

        var exact = await sut.GetAppsAsync(
            new GetInstalledAppsRequest { PackageName = " org.bank " }, CancellationToken.None);
        var partial = await sut.GetAppsAsync(
            new GetInstalledAppsRequest { PackageName = "org" }, CancellationToken.None);

        Assert.Equal(3, exact.Apps.TotalCount);
        Assert.Equal(0, partial.Apps.TotalCount);
    }

    [Fact]
    public async Task GetApps_BlankFilters_AreIgnored()
    {
        var result = await CreateSut().GetAppsAsync(
            new GetInstalledAppsRequest { Search = " ", User = "  ", PackageName = "" }, CancellationToken.None);

        Assert.Equal(4, result.Apps.TotalCount);
    }

    [Fact]
    public async Task GetApps_SecondPage_ContinuesInStableOrder()
    {
        var sut = CreateSut();

        var first = await sut.GetAppsAsync(new GetInstalledAppsRequest { PageSize = 3 }, CancellationToken.None);
        var second = await sut.GetAppsAsync(
            new GetInstalledAppsRequest { Page = 2, PageSize = 3 }, CancellationToken.None);

        Assert.Equal(4, second.Apps.TotalCount);
        Assert.Equal(("org.chat", 2), (Assert.Single(second.Apps.Items).PackageName, second.Apps.Items[0].UserId));
        Assert.DoesNotContain(first.Apps.Items, a => a.Id == second.Apps.Items[0].Id);
    }

    [Fact]
    public async Task GetApps_RowWithoutUser_IsStillListed()
    {
        _context.DeviceInstalledApps.Add(App(99, "phone-99", "org.orphan", "Orphan"));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var result = await CreateSut().GetAppsAsync(
            new GetInstalledAppsRequest { PackageName = "org.orphan" }, CancellationToken.None);

        var row = Assert.Single(result.Apps.Items);
        Assert.Null(row.UserName);
        Assert.Null(row.UserEmail);
    }

    [Fact]
    public async Task GetSummary_AppliesFiltersSystemFlagAndPaging()
    {
        var sut = CreateSut();

        var system = await sut.GetSummaryAsync(
            new GetInstalledAppsRequest { IncludeSystem = true, Search = "settings" }, CancellationToken.None);
        var paged = await sut.GetSummaryAsync(
            new GetInstalledAppsRequest { Page = 2, PageSize = 1 }, CancellationToken.None);
        var ofBob = await sut.GetSummaryAsync(
            new GetInstalledAppsRequest { User = "bob" }, CancellationToken.None);

        Assert.True(Assert.Single(system.Apps.Items).IsSystemApp);
        Assert.Equal(2, paged.Apps.TotalCount);
        Assert.Equal("org.chat", Assert.Single(paged.Apps.Items).PackageName);
        Assert.All(ofBob.Apps.Items, a => Assert.Equal(1, a.UsersCount));
    }
}
