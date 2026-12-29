using DataGateMonitor.DataBase.Services.Query.IssuedOvpnFileTable;
using DataGateMonitor.DataBase.Services.Query.IssuedXrayClientLinkTable;
using DataGateMonitor.DataBase.Services.Query.UserIdentityLinkTable;
using DataGateMonitor.Services.Api.IssuedFiles;
using Moq;

namespace DataGateMonitor.Tests.Controllers;

internal static class TestIssuedFileGuard
{
    /// <summary>Real guard over loose mocks: Admin/App callers never reach the query services.</summary>
    public static IssuedFileAccessGuard Create(
        Mock<IIssuedOvpnFileQueryService>? ovpn = null,
        Mock<IIssuedXrayClientLinkQueryService>? xray = null,
        Mock<IUserIdentityLinkQueryService>? links = null)
    {
        if (links is null)
        {
            links = new Mock<IUserIdentityLinkQueryService>();
            links.Setup(l => l.GetListByUserId(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);
        }

        return new IssuedFileAccessGuard((ovpn ?? new Mock<IIssuedOvpnFileQueryService>()).Object,
            (xray ?? new Mock<IIssuedXrayClientLinkQueryService>()).Object,
            links.Object);
    }
}
