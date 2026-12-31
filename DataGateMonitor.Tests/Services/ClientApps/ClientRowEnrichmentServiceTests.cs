using DataGateMonitor.DataBase.Services.Query.IssuedOvpnFileTable;
using DataGateMonitor.DataBase.Services.Query.QuotaPlanTable;
using DataGateMonitor.DataBase.Services.Query.UserQuotaPlanTable;
using DataGateMonitor.DataBase.Services.Query.UserTable;
using DataGateMonitor.DataBase.Services.Query.VpnServerEventLogTable;
using DataGateMonitor.DataBase.Services.Query.IssuedXrayClientLinkTable;
using DataGateMonitor.DataBase.Services.Query.XrayClientAppTable;
using DataGateMonitor.Models;
using DataGateMonitor.Services.ClientApps;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServerClients.Dto;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace DataGateMonitor.Tests.Services.ClientApps;

public class ClientRowEnrichmentServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IVpnServerEventLogQueryService> _events = new();
    private readonly Mock<IIssuedOvpnFileQueryService> _files = new();
    private readonly Mock<IUserQueryService> _users = new();
    private readonly Mock<IUserQuotaPlanQueryService> _assignments = new();
    private readonly Mock<IQuotaPlanQueryService> _plans = new();
    private readonly Mock<IXrayClientAppQueryService> _xrayApps = new();
    private readonly Mock<IIssuedXrayClientLinkQueryService> _xrayLinks = new();
    private readonly ClientRowEnrichmentService _sut;

    public ClientRowEnrichmentServiceTests()
    {
        _users.Setup(u => u.GetByExternalIds(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, User> { ["ext-1"] = new() { Id = 7 } });
        _assignments.Setup(a => a.GetAllActive(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new UserQuotaPlan { UserId = 7, QuotaPlanId = 4 }]);
        _plans.Setup(p => p.GetAll(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new QuotaPlan { Id = 4, Name = "Pro" }]);
        _events.Setup(e => e.GetClientVersionStringsSinceAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([("3.11.7_datagate_android_1.0.21", null), (null, "datagate_windows_1.0.26")]);

        SetupXrayApps();
        _xrayLinks.Setup(x => x.GetAllByExternalIds(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        _sut = new ClientRowEnrichmentService(
            _events.Object, _files.Object, _users.Object, _assignments.Object, _plans.Object,
            new MemoryCache(new MemoryCacheOptions()), _xrayApps.Object, _xrayLinks.Object);
    }

    private void SetupXrayApps(params XrayClientApp[] rows) =>
        _xrayApps.Setup(x => x.GetByPairs(
                It.IsAny<IReadOnlyCollection<(int, string)>>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows.ToList());

    [Theory]
    [InlineData("android", "1.0.14 (14)", "datagate_android_1.0.14", true)]
    [InlineData("windows", "1.0.26", "datagate_windows_1.0.26", false)]
    [InlineData(null, null, "DataGate Android (old version)", false)]
    public async Task EnrichSessions_Names_Xray_App_From_Link_Download(
        string? name, string? version, string raw, bool outdated)
    {
        SetupEvents();
        SetupXrayApps(new XrayClientApp
        {
            VpnServerId = 1, CommonName = "adg-1-x", ClientName = name, ClientVersion = version, LastUpdate = Now,
        });
        var row = new VpnClientInfoDto { VpnServerId = 1, CommonName = "adg-1-x" };

        await _sut.EnrichSessionsAsync([row], CancellationToken.None);

        var app = Assert.Single(row.ClientApps);
        Assert.Equal(raw, app.Raw);
        Assert.Equal(outdated, app.IsOutdated);
    }

    [Fact]
    public async Task EnrichSessions_Shows_Only_Platform_Before_Any_Link_Download()
    {
        SetupEvents();
        var row = new VpnClientInfoDto { VpnServerId = 1, CommonName = "wdg-1-x" };

        await _sut.EnrichSessionsAsync([row], CancellationToken.None);

        Assert.Equal("DataGate Windows", Assert.Single(row.ClientApps).Raw);
    }

    private void SetupEvents(params VpnServerEventLog[] rows) =>
        _events.Setup(e => e.GetLatestClientVersionEventsAsync(
                It.IsAny<IReadOnlyCollection<(int, string)>>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows.ToList());

    private static VpnServerEventLog Connect(string commonName, string ivVer, DateTimeOffset at) =>
        new() { VpnServerId = 1, CommonName = commonName, EventType = "ClientConnected", IvVer = ivVer, EventTimeUtc = at };

    [Fact]
    public async Task EnrichSessions_Fills_Client_And_Plan_And_Flags_Old_App()
    {
        SetupEvents(Connect("cn-old", "3.11.7_datagate_android_1.0.14", Now));
        var old = new VpnClientInfoDto { VpnServerId = 1, CommonName = "cn-old", ExternalId = "ext-1" };
        var unknown = new VpnClientInfoDto { VpnServerId = 1, CommonName = "cn-none", ExternalId = "ext-2" };

        await _sut.EnrichSessionsAsync([old, unknown], CancellationToken.None);

        var app = Assert.Single(old.ClientApps);
        Assert.True(app.IsOutdated);
        Assert.Equal("1.0.21", app.LatestVersion);
        Assert.Equal("Pro", old.QuotaPlanName);
        Assert.Empty(unknown.ClientApps);
        Assert.Null(unknown.QuotaPlanName);
    }

    [Fact]
    public async Task EnrichSessions_Never_Flags_Other_Clients_And_Caches_Latest_Versions()
    {
        SetupEvents(Connect("cn", "3.12_git:master", Now));
        var row = new VpnClientInfoDto { VpnServerId = 1, CommonName = "cn" };

        await _sut.EnrichSessionsAsync([row], CancellationToken.None);
        await _sut.EnrichSessionsAsync([row], CancellationToken.None);

        var app = Assert.Single(row.ClientApps);
        Assert.Equal("3.12_git:master", app.Raw);
        Assert.False(app.IsOutdated);
        Assert.Null(app.LatestVersion);
        _events.Verify(e => e.GetClientVersionStringsSinceAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task EnrichOverviewUsers_Keeps_Most_Recent_Client_Per_Platform_On_Selected_Server()
    {
        _files.Setup(f => f.GetAllByExternalIds(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, List<IssuedOvpnFile>>
            {
                ["ext-1"] =
                [
                    new() { VpnServerId = 1, CommonName = "phone-old" },
                    new() { VpnServerId = 1, CommonName = "phone-new" },
                    new() { VpnServerId = 1, CommonName = "desktop" },
                    new() { VpnServerId = 2, CommonName = "other-server" },
                ],
            });
        SetupEvents(
            Connect("phone-old", "datagate_android_1.0.10", Now.AddDays(-5)),
            Connect("phone-new", "datagate_android_1.0.21", Now.AddDays(-1)),
            Connect("desktop", "datagate_windows_1.0.26", Now));
        var row = new OverviewUserDto { ExternalId = "ext-1" };

        await _sut.EnrichOverviewUsersAsync([row], 1, Now, CancellationToken.None);

        Assert.Equal(["datagate_windows_1.0.26", "datagate_android_1.0.21"], row.ClientApps.Select(a => a.Raw));
        Assert.Equal("Pro", row.QuotaPlanName);
        _events.Verify(e => e.GetLatestClientVersionEventsAsync(
            It.Is<IReadOnlyCollection<(int, string)>>(p => p.Count == 3), Now, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Empty_Input_Does_Not_Query()
    {
        await _sut.EnrichSessionsAsync([], CancellationToken.None);
        await _sut.EnrichOverviewUsersAsync([new OverviewUserDto()], null, Now, CancellationToken.None);

        _events.VerifyNoOtherCalls();
        _files.VerifyNoOtherCalls();
    }
}
