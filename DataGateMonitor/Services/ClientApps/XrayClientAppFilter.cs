using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.Middlewares;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.ClientIdentity;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.XrayClientLinks.Requests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace DataGateMonitor.Services.ClientApps;

/// <summary>
/// Remembers which app downloaded an Xray link by common name, which DataGate apps do when they connect.
/// Put on an action with <c>[TypeFilter]</c>. Never fails the download.
/// </summary>
public sealed class XrayClientAppFilter(
    ICommandService<XrayClientApp, int> commands,
    ILogger<XrayClientAppFilter> logger) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Result is not OkObjectResult)
            return;

        (int VpnServerId, string CommonName)? link = context.ActionArguments.Values.FirstOrDefault() switch
        {
            DownloadFileByCnRequest r => (r.VpnServerId, r.CommonName),
            DownloadXrayClientLinkByCnRequest r => (r.VpnServerId, r.CommonName),
            _ => null,
        };
        if (link is not { } target)
            return;

        var identity = context.HttpContext.Items[ClientIdentityMiddleware.HttpContextItemKey] as ClientInfo;
        // The dashboard downloading someone's link says nothing about the app that will connect with it.
        if (identity?.Name == ClientNames.Frontend)
            return;

        try
        {
            await RecordAsync(target.VpnServerId, target.CommonName, identity, context.HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to record the client app for server {VpnServerId}", target.VpnServerId);
        }
    }

    private async Task RecordAsync(int vpnServerId, string commonName, ClientInfo? identity, CancellationToken ct)
    {
        var name = identity?.Name;
        var version = identity?.Version;
        var now = DateTimeOffset.UtcNow;

        var updated = await commands.UpdateWhere(
            x => x.VpnServerId == vpnServerId && x.CommonName == commonName,
            s => s
                .SetProperty(x => x.ClientName, name)
                .SetProperty(x => x.ClientVersion, version)
                .SetProperty(x => x.LastUpdate, now),
            ct);
        if (updated > 0)
            return;

        await commands.Add(
            new XrayClientApp
            {
                VpnServerId = vpnServerId,
                CommonName = commonName,
                ClientName = name,
                ClientVersion = version,
                CreateDate = now,
                LastUpdate = now,
            },
            saveChanges: true,
            ct);
    }
}
