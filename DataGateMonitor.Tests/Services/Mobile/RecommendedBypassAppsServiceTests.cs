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
using Xunit;

namespace DataGateMonitor.Tests.Services.Mobile;

public class RecommendedBypassAppsServiceTests
{
    private readonly ApplicationDbContext _context = new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options,
        new ConfigurationBuilder().Build());

    private RecommendedBypassAppsService CreateSut()
    {
        _context.ChangeTracker.Clear();
        var uow = new UnitOfWork(
            _context,
            Mock.Of<IDbContextFactory<ApplicationDbContext>>(),
            new RepositoryFactory(_context),
            new QueryFactory(_context));

        return new RecommendedBypassAppsService(
            new EfQueryService<RecommendedBypassApp, int>(uow),
            new EfCommandService<RecommendedBypassApp, int>(uow));
    }

    [Fact]
    public async Task Replace_StoresTrimmedUniqueNames_AndDropsTheRest()
    {
        await CreateSut().ReplaceAsync(["b.two", "a.one"], CancellationToken.None);

        await CreateSut().ReplaceAsync([" b.two ", "c.three", "c.three", ""], CancellationToken.None);

        var result = await CreateSut().GetAsync(CancellationToken.None);
        Assert.Equal(["b.two", "c.three"], result.PackageNames);
    }

    [Fact]
    public async Task Replace_TooLongName_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateSut().ReplaceAsync([new string('a', 256)], CancellationToken.None));
    }
}
