using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using DataGateMonitor.Services.Api;

namespace DataGateMonitor.Hubs;

[Authorize]
public sealed class OpenVpnStatusHub : Hub
{
    internal const string GroupName = "status-stream";
    internal const string AdminGroupName = "status-stream-admin";

    private string AudienceGroupName =>
        Context.User is { } user && HttpUserContext.IsAdmin(user) ? AdminGroupName : GroupName;

    public override async Task OnConnectedAsync()
    {
        var token = Context.GetHttpContext()?.Request.Query["access_token"].ToString();
        await Groups.AddToGroupAsync(Context.ConnectionId, AudienceGroupName);
        Console.WriteLine($"Hub connected: {Context.ConnectionId}, hasToken={(string.IsNullOrEmpty(token) ? "no" : "yes")}");
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        Console.WriteLine($"Hub disconnected: {Context.ConnectionId}, err={exception?.Message}");
        return base.OnDisconnectedAsync(exception);
    }

    public async Task SubscribeStatuses()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, AudienceGroupName);
    }

    public async Task UnsubscribeStatuses()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, AudienceGroupName);
    }
}