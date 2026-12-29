using System.Security.Claims;
using DataGateMonitor.Controllers;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.DataBase.Repositories;
using DataGateMonitor.DataBase.Repositories.Queries;
using DataGateMonitor.DataBase.Services.Command;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.DataBase.UnitOfWork;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Announcements;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;
using DataGateMonitor.SharedModels.Responses;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Moq;

namespace DataGateMonitor.Tests.Controllers;

/// <summary>Read marks end to end: controller, service and a real (SQLite) database.</summary>
public sealed class AnnouncementReadStateTests : IDisposable
{
    private const int Alice = 10;
    private const int Bob = 20;

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly OtherDeviceFirst _race = new();
    private readonly ApplicationDbContext _context;
    private readonly AnnouncementService _service;

    public AnnouncementReadStateTests()
    {
        _connection.Open();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DataBaseSettings:DefaultSchema"] = "test" })
            .Build();
        _context = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).AddInterceptors(_race).Options,
            configuration);
        _context.Database.EnsureCreated();

        var uow = new UnitOfWork(_context, Mock.Of<IDbContextFactory<ApplicationDbContext>>(),
            new RepositoryFactory(_context), new QueryFactory(_context));
        _service = new AnnouncementService(
            new EfQueryService<Announcement, int>(uow), new EfCommandService<Announcement, int>(uow),
            new EfQueryService<AnnouncementRead, int>(uow), new EfCommandService<AnnouncementRead, int>(uow));

        for (var id = 1; id <= 3; id++)
            _context.Announcements.Add(new Announcement { Id = id, Title = $"t{id}", Message = "m" });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private AnnouncementsController As(int? userId, string role = "User")
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (userId != null)
            claims.Add(new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()));

        return new AnnouncementsController(_service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))
                }
            }
        };
    }

    private async Task<List<AnnouncementDto>> List(int? userId, string role = "User")
    {
        var result = await As(userId, role).GetLatest(new GetAnnouncementsRequest(), CancellationToken.None);
        var body = Assert.IsType<ApiResponse<GetAnnouncementsResponse>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        return body.Data!.Items;
    }

    private async Task<int[]> ReadIds(int userId) =>
        (await List(userId)).Where(i => i.IsRead).Select(i => i.Id).Order().ToArray();

    private async Task<IActionResult> Mark(int? userId, params int[] ids) =>
        (await As(userId).MarkRead(new MarkAnnouncementsReadRequest { Ids = [..ids] }, CancellationToken.None)).Result!;

    private Task<List<AnnouncementRead>> Stored() =>
        _context.AnnouncementReads.AsNoTracking().OrderBy(r => r.Id).ToListAsync();

    [Fact]
    public async Task Get_Reports_Unread_Before_And_Read_After_Marking()
    {
        Assert.Empty(await ReadIds(Alice));

        Assert.IsType<OkObjectResult>(await Mark(Alice, 1, 3));

        Assert.Equal(new[] { 1, 3 }, await ReadIds(Alice));
        var listed = await List(Alice);
        Assert.Equal(new[] { 3, 2, 1 }, listed.Select(i => i.Id).ToArray());
        Assert.All(await Stored(), r => Assert.Equal(TimeSpan.Zero, r.ReadAt.Offset));
    }

    [Fact]
    public async Task Marking_Again_Keeps_The_First_Read_Time()
    {
        await Mark(Alice, 1);
        var first = Assert.Single(await Stored());
        await Task.Delay(20);

        Assert.IsType<OkObjectResult>(await Mark(Alice, 1, 1, 2));

        var stored = await Stored();
        Assert.Equal([1, 2], stored.Select(r => r.AnnouncementId).ToArray());
        Assert.Equal(first.ReadAt, stored[0].ReadAt);
    }

    [Fact]
    public async Task Read_Marks_Are_Per_User()
    {
        await Mark(Alice, 1);
        await Mark(Bob, 1, 2);

        Assert.Equal(new[] { 1 }, await ReadIds(Alice));
        Assert.Equal(new[] { 1, 2 }, await ReadIds(Bob));
    }

    [Fact]
    public async Task Only_Admins_Get_The_Number_Of_Readers()
    {
        await Mark(Alice, 1, 2);
        await Mark(Bob, 1);
        await Mark(Bob, 1);

        var forAdmin = await List(30, "Admin");

        Assert.Equal(new int?[] { 0, 1, 2 }, forAdmin.Select(i => i.ReadCount).ToArray());
        Assert.All(await List(Alice), i => Assert.Null(i.ReadCount));
        Assert.All(await List(null, "App"), i => Assert.Null(i.ReadCount));
    }

    [Fact]
    public async Task Unknown_Ids_Are_Ignored()
    {
        Assert.IsType<OkObjectResult>(await Mark(Alice, -1, 0, 2, 999));
        Assert.IsType<OkObjectResult>(await Mark(Alice));

        Assert.Equal(2, Assert.Single(await Stored()).AnnouncementId);
    }

    [Fact]
    public async Task Too_Many_Ids_Are_Rejected()
    {
        var ids = Enumerable.Range(1, MarkAnnouncementsReadRequest.MaxIds + 1).ToArray();

        Assert.IsType<BadRequestObjectResult>(await Mark(Alice, ids));
        Assert.Empty(await Stored());
    }

    [Fact]
    public async Task Token_Without_A_User_Cannot_Mark_And_Sees_Everything_Unread()
    {
        await Mark(Alice, 1);

        var result = Assert.IsType<ObjectResult>(await Mark(null, 2));

        Assert.Equal(StatusCodes.Status403Forbidden, result.StatusCode);
        Assert.Single(await Stored());
        Assert.All(await List(null, "App"), i => Assert.False(i.IsRead));
    }

    [Fact]
    public async Task Concurrent_Mark_Of_The_Same_Announcement_Is_Not_An_Error()
    {
        _race.AnnouncementId = 1;

        Assert.IsType<OkObjectResult>(await Mark(Alice, 1, 2));

        Assert.Equal(new[] { 1, 2 }, await ReadIds(Alice));
        Assert.Equal(2, (await Stored()).Count);
    }

    /// <summary>Inserts Alice's mark just before the service saves its own, as a second device would.</summary>
    private sealed class OtherDeviceFirst : SaveChangesInterceptor
    {
        public int? AnnouncementId { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (AnnouncementId is { } id)
            {
                AnnouncementId = null;
                var table = eventData.Context!.Model.FindEntityType(typeof(AnnouncementRead))!.GetTableName();
                await eventData.Context.Database.ExecuteSqlRawAsync(
                    $"""INSERT INTO "{table}" ("UserId", "AnnouncementId", "ReadAt") VALUES ({Alice}, {id}, '2026-01-01 00:00:00+00:00')""",
                    cancellationToken);
            }

            return result;
        }
    }
}
