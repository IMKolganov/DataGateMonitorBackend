using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.Middlewares;
using DataGateMonitor.Models;
using DataGateMonitor.Services.ClientApps;
using DataGateMonitor.SharedModels.ClientIdentity;
using DataGateMonitor.SharedModels.DataGateMonitor.XrayClientLinks.Requests;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DataGateMonitor.Tests.Services.ClientApps;

public class XrayClientAppFilterTests
{
    private readonly Mock<ICommandService<XrayClientApp, int>> _commands = new();

    private async Task Run(ClientInfo? identity, IActionResult result)
    {
        var http = new DefaultHttpContext();
        if (identity is not null)
            http.Items[ClientIdentityMiddleware.HttpContextItemKey] = identity;
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var request = new DownloadXrayClientLinkByCnRequest { VpnServerId = 1, CommonName = "adg-1-x" };
        var executing = new ActionExecutingContext(
            action, [], new Dictionary<string, object?> { ["request"] = request }, new object());

        await new XrayClientAppFilter(_commands.Object, NullLogger<XrayClientAppFilter>.Instance)
            .OnActionExecutionAsync(executing,
                () => Task.FromResult(new ActionExecutedContext(action, [], new object()) { Result = result }));
    }

    private void VerifyAdded(string? name, Times times) =>
        _commands.Verify(c => c.Add(
            It.Is<XrayClientApp>(a => a.CommonName == "adg-1-x" && a.ClientName == name),
            true, It.IsAny<CancellationToken>()), times);

    [Fact]
    public async Task Records_The_App_That_Downloaded_The_Link()
    {
        await Run(new ClientInfo("android", "1.0.14 (14)"), new OkObjectResult(null));

        VerifyAdded("android", Times.Once());
    }

    [Fact]
    public async Task Records_An_App_Without_Identity_Headers()
    {
        await Run(null, new OkObjectResult(null));

        VerifyAdded(null, Times.Once());
    }

    [Fact]
    public async Task Ignores_The_Dashboard_And_Failed_Downloads()
    {
        await Run(new ClientInfo(ClientNames.Frontend, "1.0"), new OkObjectResult(null));
        await Run(new ClientInfo("android", "1.0"), new BadRequestObjectResult("nope"));

        _commands.VerifyNoOtherCalls();
    }
}
