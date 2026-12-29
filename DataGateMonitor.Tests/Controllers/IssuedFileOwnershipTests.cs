using System.Security.Claims;
using Mapster;
using DataGateMonitor.Mapping.XrayClientLinks.Mappings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using DataGateMonitor.Controllers;
using DataGateMonitor.DataBase.Services.Query.IssuedOvpnFileTable;
using DataGateMonitor.DataBase.Services.Query.IssuedXrayClientLinkTable;
using DataGateMonitor.DataBase.Services.Query.QuotaPlanAllowedServerTable;
using DataGateMonitor.DataBase.Services.Query.UserIdentityLinkTable;
using DataGateMonitor.DataBase.Services.Query.UserQuotaPlanTable;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Api.Auth.Handlers.Interfaces;
using DataGateMonitor.Services.Api.IssuedFiles;
using DataGateMonitor.Services.DataGateOpenVpnManager.Interfaces;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.OpenVpnFiles.Responses;

namespace DataGateMonitor.Tests.Controllers;

/// <summary>A VpnUser must only see and act on issued files that belong to them.</summary>
public class IssuedFileOwnershipTests
{
    private const int CallerId = 7;
    private const int OtherId = 8;
    private const int ServerId = 5;

    private readonly Mock<IOvpnFileApiService> _service = new();
    private readonly Mock<IVpnServerAccessQueryService> _vpnAccess = new();
    private readonly Mock<IIssuedOvpnFileQueryService> _ovpnQuery = new();
    private readonly Mock<IIssuedXrayClientLinkQueryService> _xrayQuery = new();
    private readonly Mock<IUserIdentityLinkQueryService> _links = new();
    private readonly OpenVpnFilesController _controller;

    public IssuedFileOwnershipTests()
    {
        TypeAdapterConfig.GlobalSettings.Scan(typeof(XrayClientLinkMapping).Assembly);
        _vpnAccess.Setup(a => a.UserHasAccessAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _links.Setup(l => l.GetListByUserId(CallerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new UserIdentityLink { UserId = CallerId, ExternalId = "tg-7" }]);

        _controller = new OpenVpnFilesController(_service.Object, new Mock<ILogger<OpenVpnFilesController>>().Object,
            new Mock<IUserQuotaPlanQueryService>().Object, new Mock<IQuotaPlanAllowedServerQueryService>().Object,
            _vpnAccess.Object, TestIssuedFileGuard.Create(_ovpnQuery, _xrayQuery, _links))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = VpnUser() }
            }
        };
    }

    private static ClaimsPrincipal VpnUser() => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, CallerId.ToString()),
        new Claim(ClaimTypes.Role, "VpnUser"),
    ], "mock"));

    private static IssuedOvpnFile File(int id, int? owner, string externalId = "") => new()
    {
        Id = id, VpnServerId = ServerId, CommonName = $"cn-{id}", ExternalId = externalId, OwnerUserId = owner
    };

    [Fact]
    public void Scope_OwnedFile_IsOwned_AndForeignOwner_IsNot_EvenWithMatchingExternalId()
    {
        var scope = IssuedFileScope.ForUser(CallerId, ["tg-7"]);

        Assert.True(scope.Owns(File(1, CallerId)));
        Assert.False(scope.Owns(File(2, OtherId, "tg-7")));
    }

    [Fact]
    public void Scope_LegacyFileWithoutOwner_FallsBackToLinkedExternalId()
    {
        var scope = IssuedFileScope.ForUser(CallerId, ["tg-7"]);

        Assert.True(scope.Owns(File(1, null, "tg-7")));
        Assert.False(scope.Owns(File(2, null, "tg-other")));
        Assert.False(scope.Owns(File(3, null, "")));
    }

    [Fact]
    public void Scope_DenyAll_OwnsNothing_AndUnrestricted_OwnsEverything()
    {
        Assert.False(IssuedFileScope.DenyAll.Owns(File(1, CallerId)));
        Assert.True(IssuedFileScope.Unrestricted.Owns(File(1, OtherId)));
    }

    [Fact]
    public async Task Guard_Privileged_IsUnrestricted()
    {
        var admin = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "App")], "mock"));

        var scope = await TestIssuedFileGuard.Create().GetScopeAsync(admin, CancellationToken.None);

        Assert.True(scope.IsUnrestricted);
    }

    [Fact]
    public async Task RevokeFile_ForeignFile_Returns403_AndDoesNotRevoke()
    {
        _ovpnQuery.Setup(q => q.GetById(2, It.IsAny<CancellationToken>())).ReturnsAsync(File(2, OtherId));

        var result = await _controller.RevokeFile(
            new RevokeFileRequest { VpnServerId = ServerId, OvpnFileId = 2, CommonName = "cn-2" },
            CancellationToken.None);

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        _service.Verify(s => s.RevokeOvpnFile(It.IsAny<RevokeFileRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RevokeFileForce_ForeignFile_Returns403()
    {
        _ovpnQuery.Setup(q => q.GetById(2, It.IsAny<CancellationToken>())).ReturnsAsync(File(2, OtherId));

        var result = await _controller.RevokeFileForce(
            new RevokeFileRequest { VpnServerId = ServerId, OvpnFileId = 2, CommonName = "cn-2" },
            CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task RevokeFile_OwnFile_Proceeds()
    {
        _ovpnQuery.Setup(q => q.GetById(1, It.IsAny<CancellationToken>())).ReturnsAsync(File(1, CallerId));
        _service.Setup(s => s.RevokeOvpnFile(It.IsAny<RevokeFileRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(File(1, CallerId));

        var result = await _controller.RevokeFile(
            new RevokeFileRequest { VpnServerId = ServerId, OvpnFileId = 1, CommonName = "cn-1" },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [Fact]
    public async Task DownloadByCn_ForeignFile_Returns403_ButMissingFilePassesThrough()
    {
        _ovpnQuery.Setup(q => q.GetByCommonNameAndVpnServerIdAndIsRevoked("cn-2", ServerId, false,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(File(2, OtherId));
        _service.Setup(s => s.DownloadOvpnFileByCn(It.IsAny<DownloadFileByCnRequest>(),
                It.IsAny<CancellationToken>(), It.IsAny<bool>()))
            .ThrowsAsync(new InvalidOperationException("Issued OVPN file not found."));

        var foreign = await _controller.DownloadFileByCn(
            new DownloadFileByCnRequest { VpnServerId = ServerId, CommonName = "cn-2" }, CancellationToken.None);
        var missing = await _controller.DownloadFileByCn(
            new DownloadFileByCnRequest { VpnServerId = ServerId, CommonName = "cn-new" }, CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(foreign.Result).StatusCode);
        // Clients rely on this error to know they must issue the file first.
        Assert.IsType<BadRequestObjectResult>(missing.Result);
    }

    [Fact]
    public async Task GetAllByVpnServerId_ReturnsOnlyOwnFiles()
    {
        _service.Setup(s => s.GetAllByVpnServerId(ServerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([File(1, CallerId), File(2, OtherId), File(3, null, "tg-7"), File(4, null, "tg-other")]);

        var result = await _controller.GetAllByVpnServerId(
            new ByVpnServerIdRequest { VpnServerId = ServerId }, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<DataGateMonitor.SharedModels.Responses.ApiResponse<OvpnFilesResponse>>(ok.Value);
        Assert.Equal([1, 3], body.Data!.IssuedOvpnFiles.Select(f => f.Id).Order());
    }

    [Fact]
    public async Task GetAllByExternalId_ForAnotherUsersExternalId_Returns403()
    {
        var result = await _controller.GetAllByExternalIdAndVpnServerId(
            new ByExternalIdAndVpnServerIdRequest { VpnServerId = ServerId, ExternalId = "tg-other" },
            CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        _service.Verify(s => s.GetAllByExternalIdAndVpnServerId(It.IsAny<int>(), It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
