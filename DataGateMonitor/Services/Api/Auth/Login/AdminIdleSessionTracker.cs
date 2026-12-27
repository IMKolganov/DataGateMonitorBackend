using Microsoft.Extensions.Caching.Memory;

namespace DataGateMonitor.Services.Api.Auth.Login;

public sealed class AdminIdleSessionTracker(
    IAdminIdleTimeoutProvider idleTimeoutProvider,
    IMemoryCache memoryCache)
    : IAdminIdleSessionTracker
{
    private const string AdminRole = "Admin";

    // Touch runs on every admin request, so it must not read the configurable timeout (a DB query).
    // Entries only need to outlive the largest timeout; IsExpiredAsync applies the current one.
    private static readonly TimeSpan EntryLifetime = TimeSpan.FromMinutes(AdminIdleTimeoutProvider.MaxMinutes);

    public void Touch(int userId)
    {
        if (userId <= 0) return;

        var cacheKey = CacheKey(userId);
        memoryCache.Set(cacheKey, DateTimeOffset.UtcNow, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = EntryLifetime,
        });
    }

    public async Task<bool> IsExpiredAsync(int userId, CancellationToken cancellationToken = default)
    {
        if (userId <= 0) return true;

        if (!memoryCache.TryGetValue(CacheKey(userId), out DateTimeOffset lastActivity))
            return true;

        var minutes = await idleTimeoutProvider.GetMinutesAsync(cancellationToken);
        return DateTimeOffset.UtcNow - lastActivity >= TimeSpan.FromMinutes(minutes);
    }

    public void Clear(int userId)
    {
        if (userId <= 0) return;
        memoryCache.Remove(CacheKey(userId));
    }

    public static bool IsAdminRole(string? role) =>
        string.Equals(role, AdminRole, StringComparison.OrdinalIgnoreCase);

    private static string CacheKey(int userId) => $"admin-session-idle:{userId}";
}
