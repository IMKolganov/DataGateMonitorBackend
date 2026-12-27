using System.Linq.Expressions;
using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Announcements;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.Responses;
using Moq;

namespace DataGateMonitor.Tests.Services.Announcements;

public class AnnouncementServiceTests
{
    private readonly Mock<IQueryService<Announcement, int>> _query = new();
    private readonly Mock<ICommandService<Announcement, int>> _command = new();

    private AnnouncementService CreateSut() => new(_query.Object, _command.Object,
        Mock.Of<IQueryService<AnnouncementRead, int>>(), Mock.Of<ICommandService<AnnouncementRead, int>>());

    [Theory]
    [InlineData(0, GetAnnouncementsRequest.DefaultLimit)]
    [InlineData(5, 5)]
    [InlineData(1000, GetAnnouncementsRequest.MaxLimit)]
    public async Task GetLatestAsync_Clamps_Limit_And_Orders_Newest_First(int requested, int expected)
    {
        Func<IQueryable<Announcement>, IOrderedQueryable<Announcement>>? order = null;
        _query.Setup(q => q.Page(1, expected, null, It.IsAny<Func<IQueryable<Announcement>,
                    IOrderedQueryable<Announcement>>>(), true, It.IsAny<CancellationToken>(),
                It.IsAny<Expression<Func<Announcement, object>>[]>()))
            .Callback((int _, int _, Expression<Func<Announcement, bool>>? _,
                Func<IQueryable<Announcement>, IOrderedQueryable<Announcement>>? orderBy, bool _,
                CancellationToken _, Expression<Func<Announcement, object>>[] _) => order = orderBy)
            .ReturnsAsync(new PagedResponse<Announcement>
            {
                Items = [new Announcement { Id = 2, Title = "t", Message = "m" }]
            });

        var result = await CreateSut().GetLatestAsync(requested, null, false, CancellationToken.None);

        Assert.Equal(2, Assert.Single(result.Items).Id);
        var ordered = order!(new[] { new Announcement { Id = 1 }, new Announcement { Id = 3 } }.AsQueryable());
        Assert.Equal([3, 1], ordered.Select(a => a.Id).ToArray());
    }

    [Fact]
    public async Task CreateAsync_Trims_And_Saves()
    {
        _command.Setup(c => c.Add(It.IsAny<Announcement>(), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Announcement a, bool _, CancellationToken _) => a);

        var dto = await CreateSut().CreateAsync(
            new CreateAnnouncementRequest { Title = " Title ", Message = " line1\nline2 " }, 7,
            CancellationToken.None);

        Assert.Equal("Title", dto.Title);
        Assert.Equal("line1\nline2", dto.Message);
        _command.Verify(c => c.Add(It.Is<Announcement>(a => a.CreatedByUserId == 7), true,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(" ", "message")]
    [InlineData("title", "")]
    public async Task CreateAsync_Rejects_Empty_Fields(string title, string message)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => CreateSut().CreateAsync(
            new CreateAnnouncementRequest { Title = title, Message = message }, null, CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_Rejects_Too_Long_Title()
    {
        var title = new string('a', CreateAnnouncementRequest.MaxTitleLength + 1);

        await Assert.ThrowsAsync<ArgumentException>(() => CreateSut().CreateAsync(
            new CreateAnnouncementRequest { Title = title, Message = "m" }, null, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteAsync_Returns_False_When_Missing()
    {
        Assert.False(await CreateSut().DeleteAsync(1, CancellationToken.None));
        _command.VerifyNoOtherCalls();
    }
}
