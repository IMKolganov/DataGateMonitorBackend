using DataGateMonitor.Mapping.VpnServers;
using DataGateMonitor.Mapping.VpnServers.Mappings;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;
using DataGateMonitor.SharedModels.DataGateXRayManager.Info;
using DataGateMonitor.SharedModels.Enums;
using Mapster;

namespace DataGateMonitor.Tests.Services.VpnManagerReleases;

public class VpnServerXrayNodeMappingTests
{
    public VpnServerXrayNodeMappingTests() =>
        TypeAdapterConfig.GlobalSettings.Scan(typeof(VpnServerMapping).Assembly);

    [Fact]
    public void ServerWithStoredNodeConfig_MapsToDtoAndV2Dto()
    {
        var when = DateTimeOffset.UtcNow;
        var server = new VpnServer
        {
            Id = 1, ServerType = VpnServerType.Xray, ServerName = "x",
            XrayNodeConfigJson = XrayNodeConfigJson.Serialize(new XrayNodeConfigResponse
            {
                TransportMode = "reality",
                Xhttp = new XrayXhttpInfo { Requested = true, Present = true, Port = 2053 }
            }),
            XrayNodeConfigUpdatedAt = when
        };

        var dto = server.Adapt<VpnServerDto>();
        var v2 = dto.Adapt<VpnServerV2Dto>();

        Assert.Equal("reality", dto.XrayNode!.TransportMode);
        Assert.Equal(when, dto.XrayNodeConfigUpdatedAt);
        Assert.Equal(2053, v2.XrayNode!.Xhttp.Port);
    }

    [Fact]
    public void OldServerWithoutNodeConfig_MapsToNull_NotAnError()
    {
        var dto = new VpnServer { Id = 2, ServerType = VpnServerType.Xray }.Adapt<VpnServerDto>();
        Assert.Null(dto.XrayNode);
        Assert.Null(dto.XrayNodeConfigUpdatedAt);
    }

    [Fact]
    public void CorruptStoredJson_MapsToNull()
    {
        var dto = new VpnServer { Id = 3, XrayNodeConfigJson = "{broken" }.Adapt<VpnServerDto>();
        Assert.Null(dto.XrayNode);
    }
}
