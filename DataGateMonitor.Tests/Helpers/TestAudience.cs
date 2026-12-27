using Moq;
using DataGateMonitor.Services.VpnAccess;

namespace DataGateMonitor.Tests.Helpers;

internal static class TestAudience
{
    /// <summary>No server is admin-only or excluded from statistics.</summary>
    public static IVpnServerAudienceService Unrestricted() => Restricted([], []);

    /// <summary>Non-admin callers get the given restrictions; admins see everything.</summary>
    public static IVpnServerAudienceService Restricted(int[] hidden, int[] noClientData)
    {
        var restricted = new VpnServerAudience([.. hidden], [.. noClientData]);
        var mock = new Mock<IVpnServerAudienceService>();
        mock.Setup(x => x.GetAsync(It.IsAny<System.Security.Claims.ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Security.Claims.ClaimsPrincipal user, CancellationToken _) =>
                user?.IsInRole("Admin") == true ? VpnServerAudience.Admin : restricted);
        mock.Setup(x => x.GetForNonAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(restricted);
        return mock.Object;
    }
}
