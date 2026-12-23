using System.Text.Json;
using DataGateMonitor.SharedModels.DataGateXRayManager.Info;

namespace DataGateMonitor.Mapping.VpnServers;

/// <summary>Round-trips <see cref="XrayNodeConfigResponse"/> through the <c>VpnServer.XrayNodeConfigJson</c> column.</summary>
public static class XrayNodeConfigJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(XrayNodeConfigResponse node) => JsonSerializer.Serialize(node, Options);

    /// <summary>Returns null for empty or unreadable JSON so an old/odd row never breaks a server list.</summary>
    public static XrayNodeConfigResponse? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<XrayNodeConfigResponse>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
