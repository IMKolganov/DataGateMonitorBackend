using System.Security.Claims;

namespace DataGateMonitor.Services.Api;

/// <summary>JWT / role helpers for API controllers.</summary>
public static class HttpUserContext
{
    /// <summary>Admin and service accounts — full server list and no per-server quota checks.</summary>
    public static bool IsPrivileged(ClaimsPrincipal user) =>
        user.IsInRole("Admin") || user.IsInRole("App");

    /// <summary>
    /// Dashboard admin, not a service account: only admins see admin-only servers and service-server client data.
    /// The bot calls the API as App on behalf of ordinary users.
    /// </summary>
    public static bool IsAdmin(ClaimsPrincipal user) => user.IsInRole("Admin");

    public static bool TryGetUserId(ClaimsPrincipal user, out int userId)
    {
        var raw = user.FindFirstValue(ClaimTypes.NameIdentifier);
        userId = 0;
        return !string.IsNullOrEmpty(raw) && int.TryParse(raw, out userId);
    }
}
