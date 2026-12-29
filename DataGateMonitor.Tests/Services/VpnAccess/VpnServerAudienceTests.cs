using DataGateMonitor.Services.VpnAccess;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Responses;

namespace DataGateMonitor.Tests.Services.VpnAccess;

public class VpnServerAudienceTests
{
    private static readonly VpnServerAudience Audience = new([1], [2]);

    [Fact]
    public void Scope_ReplacesServersWhoseClientDataIsHidden()
    {
        Assert.Null(Audience.Scope(null));
        Assert.Equal(VpnServerAudience.NoServerId, Audience.Scope(1));
        Assert.Equal(VpnServerAudience.NoServerId, Audience.Scope(2));
        Assert.Equal(3, Audience.Scope(3));
    }

    [Fact]
    public void Redact_ZeroesCountersOfServiceServersOnly()
    {
        var service = Item(2);
        var ordinary = Item(3);

        Audience.Redact(service);
        Audience.Redact(ordinary);

        Assert.Equal(0, service.CountConnectedClients);
        Assert.Equal(0, service.TotalBytesIn);
        Assert.Equal(5, ordinary.CountConnectedClients);
        Assert.Equal(100, ordinary.TotalBytesIn);
    }

    [Fact]
    public void CacheScopeSuffix_DiffersOnlyWhenSomethingIsRestricted()
    {
        Assert.Empty(VpnServerAudience.Admin.CacheScopeSuffix);
        Assert.NotEmpty(Audience.CacheScopeSuffix);
    }

    private static VpnServerWithStatusDto Item(int id) => new()
    {
        VpnServerResponses = new VpnServerResponse { VpnServer = new VpnServerDto { Id = id } },
        CountConnectedClients = 5,
        TotalBytesIn = 100,
    };
}
