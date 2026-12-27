using DataGateMonitor.DataBase.Services.Query.UserVpnServerAccessRuleTable;
using DataGateMonitor.DataBase.Services.Query.VpnServerTable;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Api.Auth.Registers.Interfaces;
using DataGateMonitor.Services.BackgroundServices;
using DataGateMonitor.Services.DataGateOpenVpnManager.Interfaces;
using DataGateMonitor.Services.DataGateOpenVpnManager.OpenVpnProxy;
using DataGateMonitor.Services.DataGateOpenVpnManager.OpenVpnProxy.Hubs.Interfaces;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;
using DataGateMonitor.SharedModels.DataGateXRayManager.Info;
using DataGateMonitor.SharedModels.Enums;
using DataGateMonitor.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DataGateMonitor.Tests.Services.DataGateOpenVpnManager.OpenVpnProxy;

public class XrayTrafficFlowRelayTests
{
    private static VpnServer XrayServer()
    {
        var server = OpenVpnHubTestHelpers.OpenVpnServer();
        server.ServerType = VpnServerType.Xray;
        return server;
    }

    [Theory]
    [InlineData("1.1.2.36", true)]
    [InlineData("1.1.3.0", true)]
    [InlineData("1.1.2.35", false)]
    [InlineData("", false)]
    public async Task SupportChecker_GatesXrayNodeByItsOwnVersion(string version, bool expected)
    {
        var info = new Mock<IMicroserviceInfoService>();
        info.Setup(x => x.GetInfoByUrlAsync(It.IsAny<string>(), VpnServerType.Xray, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VpnMicroserviceDiagnosticsDto
            {
                ServerType = VpnServerType.Xray,
                Xray = new RootXrayInfoResponse { Version = version }
            });
        var provider = new ServiceCollection().AddSingleton(info.Object).BuildServiceProvider();
        var sut = new OpenVpnProxyTrafficFlowSupportChecker(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<OpenVpnProxyTrafficFlowSupportChecker>.Instance);

        Assert.Equal(expected, await sut.ShouldListenAsync(XrayServer(), CancellationToken.None));
    }

    [Theory]
    [InlineData(VpnServerType.Xray, "DataGateXRayManager")]
    [InlineData(VpnServerType.OpenVpn, "DataGateOpenVpnManager")]
    public async Task Client_SignsTokenForTheNodeKind(VpnServerType type, string audience)
    {
        var server = OpenVpnHubTestHelpers.OpenVpnServer();
        server.ServerType = type;
        var tokens = new Mock<IMicroserviceTokenService>();
        Func<Task<string?>>? tokenProvider = null;
        string? url = null;
        var proxy = new FakeHubConnectionFactory().Create("unused", () => Task.FromResult<string?>(null));
        var factory = new Mock<IHubConnectionFactory>();
        factory.Setup(x => x.Create(It.IsAny<string>(), It.IsAny<Func<Task<string?>>>()))
            .Callback<string, Func<Task<string?>>>((u, provider) => (url, tokenProvider) = (u, provider))
            .Returns(proxy);
        var sut = new OpenVpnProxyTrafficFlowClient(server, NullLogger<OpenVpnProxyTrafficFlowClient>.Instance,
            OpenVpnHubTestHelpers.CreateTrafficFlowHubMock(server.Id).Hub.Object, tokens.Object, factory.Object);

        await sut.StartListeningAsync(CancellationToken.None);
        await tokenProvider!();

        Assert.EndsWith("/hubs/proxy-traffic-flow", url);
        tokens.Verify(x => x.GenerateToken("vpn-cert-issuer", "cert-create", "backend", audience), Times.Once);
    }

    [Fact]
    public async Task BackgroundService_ListensToXrayServers_ButNotDisabledOnes()
    {
        var server = XrayServer();
        var disabled = XrayServer();
        disabled.Id = 76;
        disabled.IsDisable = true;
        var listening = new TaskCompletionSource();
        var client = new Mock<IOpenVpnProxyTrafficFlowClient>();
        client.Setup(x => x.StartListeningAsync(It.IsAny<CancellationToken>()))
            .Callback(() => listening.TrySetResult())
            .Returns(Task.CompletedTask);
        var factory = new Mock<IOpenVpnProxyTrafficFlowClientFactory>();
        factory.Setup(x => x.Create(server)).Returns(client.Object);
        var checker = new Mock<IOpenVpnProxyTrafficFlowSupportChecker>();
        checker.Setup(x => x.ShouldListenAsync(It.IsAny<VpnServer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var query = new Mock<IVpnServerQueryService>();
        query.Setup(x => x.GetAll(false, false, null, It.IsAny<UserVpnServerAccessOverrides?>(),
            It.IsAny<CancellationToken>())).ReturnsAsync([server, disabled]);
        var provider = new ServiceCollection().AddSingleton(query.Object).BuildServiceProvider();
        var sut = new OpenVpnProxyTrafficFlowBackgroundService(
            NullLogger<OpenVpnProxyTrafficFlowBackgroundService>.Instance, factory.Object, checker.Object,
            provider.GetRequiredService<IServiceScopeFactory>());

        await sut.StartAsync(CancellationToken.None);
        await listening.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await sut.StopAsync(CancellationToken.None);

        factory.Verify(x => x.Create(server), Times.Once);
        factory.Verify(x => x.Create(disabled), Times.Never);
    }
}
