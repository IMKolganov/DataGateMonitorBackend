using System.Linq.Expressions;
using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.Mapping.VpnServers;
using DataGateMonitor.Models;
using DataGateMonitor.Services.DataGateOpenVpnManager.Interfaces;
using DataGateMonitor.Services.VpnManagerReleases;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;
using DataGateMonitor.SharedModels.DataGateXRayManager.Info;
using DataGateMonitor.SharedModels.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore.Query;
using Moq;

namespace DataGateMonitor.Tests.Services.VpnManagerReleases;

public class VpnServerManagerVersionPersisterXrayNodeTests
{
    private readonly Mock<IMicroserviceInfoService> _info = new();
    private readonly Mock<ICommandService<VpnServer, int>> _commands = new();

    private VpnServerManagerVersionPersister Create()
    {
        _commands
            .Setup(c => c.UpdateWhere(It.IsAny<Expression<Func<VpnServer, bool>>>(),
                It.IsAny<Action<UpdateSettersBuilder<VpnServer>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        return new VpnServerManagerVersionPersister(_info.Object, _commands.Object,
            NullLogger<VpnServerManagerVersionPersister>.Instance);
    }

    private static VpnServer Server() => new() { Id = 7, ServerType = VpnServerType.Xray, ApiUrl = "https://x:5010/" };

    private void Reports(VpnMicroserviceDiagnosticsDto dto) =>
        _info.Setup(i => i.GetInfoAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(dto);

    private static VpnMicroserviceDiagnosticsDto XrayInfo(XrayNodeConfigResponse? node, string version = "1.1.2.40") => new()
    {
        ServerType = VpnServerType.Xray,
        Xray = new RootXrayInfoResponse { Version = version, Config = new ConfigInfoResponse { Node = node } }
    };

    private static XrayNodeConfigResponse Node(string mode = "tls", bool xhttp = true) => new()
    {
        TransportMode = mode,
        CoreVersion = "26.10.21",
        Xhttp = new XrayXhttpInfo { Requested = xhttp, Present = xhttp, Port = 2053, Path = "/api/v1/update", Mode = "auto" },
        ClientLinkTransportConfigured = "xhttp",
        ClientLinkTransportEffective = "xhttp"
    };

    [Fact]
    public async Task TryPersist_NewNodeConfig_IsStoredAndRoundTrips()
    {
        var server = Server();
        Reports(XrayInfo(Node()));

        await Create().TryPersistAsync(server, CancellationToken.None);

        Assert.NotNull(server.XrayNodeConfigJson);
        Assert.NotNull(server.XrayNodeConfigUpdatedAt);
        var back = XrayNodeConfigJson.Deserialize(server.XrayNodeConfigJson);
        Assert.Equal("tls", back!.TransportMode);
        Assert.True(back.Xhttp.Present);
        Assert.Equal(2053, back.Xhttp.Port);
        // version + config → two UpdateWhere calls
        _commands.Verify(c => c.UpdateWhere(It.IsAny<Expression<Func<VpnServer, bool>>>(),
            It.IsAny<Action<UpdateSettersBuilder<VpnServer>>>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task TryPersist_UnchangedNodeConfig_DoesNotWriteAgain()
    {
        var server = Server();
        server.ManagerVersion = "1.1.2.40";
        server.XrayNodeConfigJson = XrayNodeConfigJson.Serialize(Node());
        Reports(XrayInfo(Node()));

        await Create().TryPersistAsync(server, CancellationToken.None);

        Assert.Null(server.XrayNodeConfigUpdatedAt);
        _commands.Verify(c => c.UpdateWhere(It.IsAny<Expression<Func<VpnServer, bool>>>(),
            It.IsAny<Action<UpdateSettersBuilder<VpnServer>>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task TryPersist_ChangedNodeConfig_UpdatesSnapshot()
    {
        var server = Server();
        server.ManagerVersion = "1.1.2.40";
        server.XrayNodeConfigJson = XrayNodeConfigJson.Serialize(Node(xhttp: false));
        Reports(XrayInfo(Node(xhttp: true)));

        await Create().TryPersistAsync(server, CancellationToken.None);

        Assert.True(XrayNodeConfigJson.Deserialize(server.XrayNodeConfigJson)!.Xhttp.Present);
        Assert.NotNull(server.XrayNodeConfigUpdatedAt);
    }

    [Fact]
    public async Task TryPersist_OldNodeWithoutReport_KeepsPreviousSnapshot()
    {
        var server = Server();
        server.ManagerVersion = "1.1.2.40";
        var previous = XrayNodeConfigJson.Serialize(Node());
        server.XrayNodeConfigJson = previous;
        Reports(XrayInfo(null));

        await Create().TryPersistAsync(server, CancellationToken.None);

        Assert.Equal(previous, server.XrayNodeConfigJson);
    }

    [Fact]
    public async Task TryPersist_OpenVpnServer_NeverStoresXrayConfig()
    {
        var server = new VpnServer { Id = 7, ServerType = VpnServerType.OpenVpn, ApiUrl = "https://o:5011/" };
        Reports(new VpnMicroserviceDiagnosticsDto
        {
            ServerType = VpnServerType.OpenVpn,
            OpenVpn = new SharedModels.DataGateOpenVpnManager.Info.RootOpenVpnInfoResponse { Version = "1.2.5.1" },
            Xray = XrayInfo(Node()).Xray
        });

        await Create().TryPersistAsync(server, CancellationToken.None);

        Assert.Null(server.XrayNodeConfigJson);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    public void Deserialize_EmptyOrCorrupt_ReturnsNull(string? json) =>
        Assert.Null(XrayNodeConfigJson.Deserialize(json));
}
