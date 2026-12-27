using Microsoft.AspNetCore.Mvc.Routing;
using System.Reflection;
using DataGateMonitor.Configurations;
using DataGateMonitor.Controllers;
using DataGateMonitor.Middlewares;
using DataGateMonitor.SharedModels.DataGateMonitor.MobileCrashIngest.Dto;
using DataGateMonitor.SharedModels.DataGateMonitor.WindowsCrashIngest.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>Pins the contracts that existed before client diagnostics and proves legacy requests are unaffected.</summary>
public class ClientDiagnosticsCompatibilityTests
{
    [Theory]
    [InlineData(typeof(MobileCrashIngestController), "api/v1/mobile/crash-ingest")]
    [InlineData(typeof(WindowsCrashIngestController), "api/v1/windows/crash-ingest")]
    public void CrashEndpoints_KeepRoutesAuthAndStatusCodes(Type controller, string route)
    {
        Assert.Equal(route, controller.GetCustomAttribute<RouteAttribute>()!.Template);

        var ingest = controller.GetMethod("Ingest")!;
        Assert.IsType<HttpPostAttribute>(ingest.GetCustomAttributes<HttpMethodAttribute>().Single());
        Assert.NotNull(ingest.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Equal(new[] { "text/plain" }, ingest.GetCustomAttribute<ConsumesAttribute>()!.ContentTypes.ToArray());
        var codes = ingest.GetCustomAttributes<ProducesResponseTypeAttribute>().Select(a => a.StatusCode).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { 204, 400, 413, 429, 500 }, codes);

        var recent = controller.GetMethod("Recent")!;
        Assert.Equal("recent", recent.GetCustomAttribute<HttpGetAttribute>()!.Template);
        Assert.Equal("Admin", recent.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
    }

    [Fact]
    public void CrashDtos_KeepTheirWireShape()
    {
        var expected = new[] { "Id", "ReceivedAt", "AppProcess", "FileName", "ParseStatus", "TimestampUtc", "Process", "Thread", "Sdk", "Device",
            "Kind", "Exception", "Message", "Tag", "AppVersion", "Stacktrace", "PayloadRaw" };
        Assert.Equal(expected.OrderBy(x => x), typeof(RecentCrashReportDto).GetProperties().Select(p => p.Name).OrderBy(x => x));
    }

    [Fact]
    public void CrashOptions_AreNotSharedWithDiagnostics()
    {
        Assert.Equal("CrashIngest", CrashIngestOptions.SectionName);
        Assert.Equal("ClientDiagnostics", ClientDiagnosticsOptions.SectionName);
        Assert.Empty(typeof(ClientDiagnosticsOptions).GetProperties().Where(p => p.PropertyType == typeof(CrashIngestOptions)));
    }

    [Theory]
    [InlineData("/api/v1/client-diagnostics/policy", "GET")]
    [InlineData("/api/v1/client-diagnostics/ingest", "POST")]
    [InlineData("/api/v1/client-diagnostics/batch", "POST")]
    public async Task LegacyRequest_WithoutIdentityHeaders_PassesThrough_WhenEnforcementIsOff(string path, string method)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Method = method;
        var called = false;
        var monitor = new Mock<IOptionsMonitor<ClientIdentityOptions>>();
        monitor.Setup(m => m.CurrentValue).Returns(new ClientIdentityOptions { Enforce = false });
        await new ClientIdentityMiddleware(_ => { called = true; return Task.CompletedTask; }, monitor.Object,
            NullLogger<ClientIdentityMiddleware>.Instance).InvokeAsync(context);
        Assert.True(called);
        Assert.NotEqual(400, context.Response.StatusCode);
    }

    [Fact]
    public void DiagnosticsDisabledByDefault_AndFailoverOffByDefault()
    {
        var o = new ClientDiagnosticsOptions();
        Assert.False(o.Enabled);
        Assert.False(o.Policy.AutomaticFailoverEnabled);
        Assert.False(o.Policy.ManualSelectionFailoverEnabled);
    }

    [Fact]
    public void SharedModelsEnums_ForExistingFeatures_AreUnchanged_ByThisFeature()
    {
        // The diagnostics contract adds only strings/constants, never members to existing enums.
        var wire = typeof(DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire);
        Assert.DoesNotContain(wire.Assembly.GetTypes().Where(t => t.Namespace == "DataGateMonitor.SharedModels.ClientDiagnostics"), t => t.IsEnum);
    }

    [Fact]
    public void ExistingCrashServices_DoNotReferenceDiagnostics()
    {
        foreach (var t in new[] { typeof(DataGateMonitor.Services.Api.MobileCrashIngest.MobileCrashIngestService),
                                  typeof(DataGateMonitor.Services.Api.WindowsCrashIngest.WindowsCrashIngestService),
                                  typeof(DataGateMonitor.Services.Api.MobileCrashIngest.CrashReportParser) })
        {
            var deps = t.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType.Namespace ?? "");
            Assert.DoesNotContain(deps, ns => ns.Contains("ClientDiagnostics"));
        }
    }
}
