using System.Reflection;
using DataGateMonitor.Controllers;
using DataGateMonitor.Services.Api.Auth.Registers.Interfaces;
using DataGateMonitor.Services.Mobile;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;
using DataGateMonitor.SharedModels.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace DataGateMonitor.Tests.Controllers;

public class MobileControllerInstalledAppsReportTests
{
    private readonly Mock<IInstalledAppsReportService> _report = new(MockBehavior.Strict);

    private MobileController CreateSut() => new(
        Mock.Of<IDeviceService>(),
        Mock.Of<IInstalledAppsService>(),
        Mock.Of<IRecommendedBypassAppsService>(),
        _report.Object);

    [Fact]
    public async Task GetInstalledApps_PassesTheFiltersAndWrapsTheResult()
    {
        var request = new GetInstalledAppsRequest { User = "alice" };
        var expected = new InstalledAppsPageResponse();
        _report.Setup(s => s.GetAppsAsync(request, It.IsAny<CancellationToken>())).ReturnsAsync(expected);

        var result = await CreateSut().GetInstalledApps(request, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<ApiResponse<InstalledAppsPageResponse>>(ok.Value);
        Assert.True(body.Success);
        Assert.Same(expected, body.Data);
    }

    [Fact]
    public async Task GetInstalledAppsSummary_PassesTheFiltersAndWrapsTheResult()
    {
        var request = new GetInstalledAppsRequest { Search = "bank" };
        var expected = new InstalledAppsSummaryResponse();
        _report.Setup(s => s.GetSummaryAsync(request, It.IsAny<CancellationToken>())).ReturnsAsync(expected);

        var result = await CreateSut().GetInstalledAppsSummary(request, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<ApiResponse<InstalledAppsSummaryResponse>>(ok.Value);
        Assert.Same(expected, body.Data);
    }

    [Theory]
    [InlineData(nameof(MobileController.GetInstalledApps))]
    [InlineData(nameof(MobileController.GetInstalledAppsSummary))]
    public void ReportEndpoints_AreForAdminsOnly(string action)
    {
        // Other users' app lists are personal data: the controller-level [Authorize] is not enough.
        var roles = typeof(MobileController).GetMethod(action)!
            .GetCustomAttributes<AuthorizeAttribute>()
            .Select(a => a.Roles);

        Assert.Equal(["Admin"], roles);
    }
}
