using System.Text;
using DataGateMonitor.Services.Others;
using DataGateMonitor.Services.TelegramBot.Interfaces;
using DataGateMonitor.Services.Users.Interfaces;
using DataGateMonitor.SharedModels.DataGateMonitor.FreeTierEnforcement.Dto;
using DataGateMonitor.SharedModels.DataGateMonitor.FreeTierEnforcement.Responses;
using Microsoft.Extensions.Caching.Memory;

namespace DataGateMonitor.Services.Users;

public sealed class FreeTierUnsubscribedVpnUsersDailyDigestService(
    ISettingsService settingsService,
    IFreeTierEnforcementOverviewService overviewService,
    ITelegramUserService telegramUserService,
    ITelegramDirectMessageSender telegramDirectMessageSender,
    IMemoryCache memoryCache,
    ILogger<FreeTierUnsubscribedVpnUsersDailyDigestService> logger)
    : IFreeTierUnsubscribedVpnUsersDailyDigestService
{
    private const string LastSentUtcDateCacheKey = "free-tier-unsub-admin-digest:last-utc-date";
    private const string DigestResultCacheKey = "free-tier-unsub-admin-digest:result";
    private static readonly TimeSpan DigestResultTtl = TimeSpan.FromSeconds(30);

    /// <summary>Everyone who used VPN within this window is listed, not only those online right now.</summary>
    internal static readonly TimeSpan ActivityWindow = TimeSpan.FromDays(30);

    /// <summary>Telegram caps a message at 4096 chars; the bot truncates at 4090.</summary>
    private const int MaxMessageChars = 3800;

    public async Task TrySendDailyDigestAsync(CancellationToken ct = default)
    {
        try
        {
            if (!await IsEnabledAsync(ct))
            {
                logger.LogDebug("Daily unsubscribed VPN-users admin digest is disabled.");
                return;
            }

            var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
            if (WasDailyDigestAlreadySent(todayUtc))
                return;

            var digest = await BuildDigestAsync(ct);
            var message = digest.Text;

            var admins = await telegramUserService.GetAdminsAsync(ct);
            if (admins.Count == 0)
            {
                logger.LogWarning("No Telegram bot admins configured; skipping unsubscribed VPN digest.");
                return;
            }

            var anySent = false;
            foreach (var admin in admins)
            {
                if (await telegramDirectMessageSender.TrySendMessageAsync(admin.TelegramId, message, ct))
                    anySent = true;
            }

            if (!anySent)
            {
                logger.LogWarning("Failed to deliver unsubscribed VPN digest to any admin.");
                return;
            }

            MarkDailyDigestSent(todayUtc);
            logger.LogInformation("Sent daily unsubscribed VPN digest to admins.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send daily unsubscribed VPN-users admin digest.");
        }
    }

    public async Task<string> BuildDigestTextAsync(CancellationToken ct = default)
        => (await BuildDigestAsync(ct)).Text;

    public async Task<FreeTierUnsubscribedVpnDigestResponse> BuildDigestAsync(CancellationToken ct = default)
    {
        if (memoryCache.TryGetValue(DigestResultCacheKey, out FreeTierUnsubscribedVpnDigestResponse? cached) &&
            cached is not null)
        {
            return cached;
        }

        var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
        var overview = await overviewService.GetUnsubscribedRecentlyActiveAsync(ActivityWindow, ct);
        var candidates = overview.Candidates
            .OrderByDescending(c => c.IsConnected)
            .ThenBy(c => c.DisplayName)
            .ToList();

        var result = new FreeTierUnsubscribedVpnDigestResponse
        {
            Text = BuildDigestMessage(todayUtc, candidates),
            Candidates = candidates,
        };
        memoryCache.Set(DigestResultCacheKey, result, DigestResultTtl);
        return result;
    }

    /// <summary>
    /// Treat a live admin digest fetch as the once-per-UTC-day delivery so the background job
    /// does not re-send the same list after a deploy / process restart.
    /// </summary>
    public void MarkDailyDigestSatisfiedForToday()
        => MarkDailyDigestSent(DateOnly.FromDateTime(DateTime.UtcNow));

    private bool WasDailyDigestAlreadySent(DateOnly todayUtc)
        => memoryCache.TryGetValue(LastSentUtcDateCacheKey, out DateOnly lastSent) && lastSent == todayUtc;

    private void MarkDailyDigestSent(DateOnly todayUtc)
    {
        var untilTomorrow = todayUtc.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) - DateTime.UtcNow;
        if (untilTomorrow < TimeSpan.FromMinutes(1))
            untilTomorrow = TimeSpan.FromMinutes(1);

        memoryCache.Set(LastSentUtcDateCacheKey, todayUtc, untilTomorrow);
    }

    internal static string BuildDigestMessage(
        DateOnly dayUtc,
        IReadOnlyList<FreeTierEnforcementCandidateDto> users)
    {
        var merged = users.Where(u => u.IsMergedAccount).OrderByDescending(u => u.IsConnected).ThenBy(u => u.DisplayName).ToList();
        var notMerged = users.Where(u => !u.IsMergedAccount).OrderByDescending(u => u.IsConnected).ThenBy(u => u.DisplayName).ToList();
        var totalActive = users.Count;
        var onlineNow = users.Count(u => u.IsConnected);

        var sb = new StringBuilder();
        sb.AppendLine("📅 Daily digest");
        sb.AppendLine("📋 Free/Default VPN without Telegram channel subscription");
        sb.AppendLine($"Date (UTC): {dayUtc:yyyy-MM-dd}");
        sb.AppendLine($"Used VPN in last {(int)ActivityWindow.TotalDays} days: {totalActive}");
        sb.AppendLine($"Online now: {onlineNow}");
        sb.AppendLine($"Merged (linked): {merged.Count}");
        sb.AppendLine($"Not merged: {notMerged.Count}");

        if (totalActive == 0)
        {
            sb.AppendLine();
            sb.AppendLine("No Free/Default users without channel subscription used VPN in this period.");
            return sb.ToString();
        }

        AppendUserSection(sb, "🔗 Merged (linked accounts)", merged);
        AppendUserSection(sb, "👤 Not merged", notMerged);

        sb.AppendLine();
        sb.AppendLine("Remind: /remind_channel_subscribe <userId|tgId> | /remind_channel_email <userId>");
        sb.AppendLine("Buttons (TG # / Email #): /unsubscribed_vpn_users");

        return sb.ToString();
    }

    internal static string FormatUserLine(FreeTierEnforcementCandidateDto user)
    {
        var tg = user.TelegramId is > 0 ? user.TelegramId.ToString() : "—";
        var server = string.IsNullOrWhiteSpace(user.VpnServerName) ? "?" : user.VpnServerName;
        var accountType = user.IdentityProviders is { Count: > 0 }
            ? string.Join("+", user.IdentityProviders)
            : "unknown";
        var parts = new List<string>
        {
            $"#{user.UserId} {user.DisplayName}",
            accountType,
        };
        if (!string.IsNullOrWhiteSpace(user.Email))
            parts.Add(user.Email.Trim());
        parts.Add($"TG:{tg}");
        parts.Add(server);
        return (user.IsConnected ? "🟢 " : "• ") + string.Join(" | ", parts);
    }

    private static void AppendUserSection(
        StringBuilder sb,
        string title,
        IReadOnlyList<FreeTierEnforcementCandidateDto> users)
    {
        sb.AppendLine();
        sb.AppendLine(title);
        if (users.Count == 0)
        {
            sb.AppendLine("— none —");
            return;
        }

        var shown = 0;
        foreach (var user in users)
        {
            var line = FormatUserLine(user);
            if (sb.Length + line.Length + 40 > MaxMessageChars)
            {
                sb.AppendLine($"… and {users.Count - shown} more (use the buttons / TG all / Email all)");
                break;
            }

            sb.AppendLine(line);
            shown++;
        }
    }

    private async Task<bool> IsEnabledAsync(CancellationToken ct)
    {
        var typeKey = $"{FreeTierAccessSettingsKeys.DailyUnsubscribedAdminDigest}_Type";
        var type = await settingsService.GetValueAsync<string>(typeKey, ct);
        if (!string.Equals(type, "bool", StringComparison.OrdinalIgnoreCase))
            return true;

        return await settingsService.GetValueAsync<bool>(
            FreeTierAccessSettingsKeys.DailyUnsubscribedAdminDigest,
            ct);
    }
}
