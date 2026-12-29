using Microsoft.EntityFrameworkCore;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.Enums;
using DataGateMonitor.Tests.Helpers;

namespace DataGateMonitor.Tests.Services.Users;

/// <summary>VPN artifacts, sessions, notifications, and ancillary tables.</summary>
public class UserMergeServiceRelatedDataTests
{
    private const string TelegramExternalId = "555666777";
    private const string GoogleExternalId = "google-sub-related";

    [Fact]
    public async Task KeepsGoogleExternalId_OnMergedUserOvpnRecords()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        await harness.SeedIssuedOvpnFileAsync(GoogleExternalId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(0, response.Stats.IssuedOvpnFilesExternalIdUpdated);
        Assert.Equal(GoogleExternalId, (await harness.Context.IssuedOvpnFiles.SingleAsync()).ExternalId);
    }

    [Fact]
    public async Task RewritesSurvivorTelegramExternalId_ToGoogleSub()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        await harness.SeedIssuedOvpnFileAsync(TelegramExternalId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.IssuedOvpnFilesExternalIdUpdated);
        Assert.Equal(GoogleExternalId, (await harness.Context.IssuedOvpnFiles.SingleAsync()).ExternalId);
    }

    [Fact]
    public async Task KeepsGoogleExternalId_OnAllMergedUserOvpnRows()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        await harness.SeedIssuedOvpnFileAsync(GoogleExternalId, vpnServerId: 1);
        await harness.SeedIssuedOvpnFileAsync(GoogleExternalId, vpnServerId: 2);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(0, response.Stats.IssuedOvpnFilesExternalIdUpdated);
        Assert.All(await harness.Context.IssuedOvpnFiles.ToListAsync(), f =>
            Assert.Equal(GoogleExternalId, f.ExternalId));
    }

    [Fact]
    public async Task MovesAnnouncementReads_KeepingTheEarliestTime()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var early = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var late = early.AddDays(1);
        for (var id = 1; id <= 4; id++)
            harness.Context.Announcements.Add(new Announcement { Id = id, Title = "t", Message = "m" });
        void Read(int userId, int announcementId, DateTimeOffset at) => harness.Context.AnnouncementReads.Add(
            new AnnouncementRead { UserId = userId, AnnouncementId = announcementId, ReadAt = at });
        Read(telegram.Id, 1, late);
        Read(google.Id, 1, early);
        Read(telegram.Id, 2, early);
        Read(google.Id, 2, late);
        Read(telegram.Id, 3, early);
        Read(google.Id, 4, late);
        await harness.Context.SaveChangesAsync();

        await harness.MergeAsync(telegram, google);

        var reads = await harness.Context.AnnouncementReads.AsNoTracking().OrderBy(r => r.AnnouncementId).ToListAsync();
        Assert.All(reads, r => Assert.Equal(telegram.Id, r.UserId));
        Assert.Equal([1, 2, 3, 4], reads.Select(r => r.AnnouncementId).ToArray());
        Assert.Equal([early, early, early, late], reads.Select(r => r.ReadAt).ToArray());
    }

    [Fact]
    public async Task ReassignsPersonalAccessRules_ToSurvivor()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        await harness.SeedAccessRuleAsync(google.Id, vpnServerId: 7, VpnServerAccessRuleMode.Allow);
        await harness.SeedAccessRuleAsync(google.Id, vpnServerId: 8, VpnServerAccessRuleMode.Deny);

        var response = await harness.MergeAsync(telegram, google);

        var rules = await harness.Context.UserVpnServerAccessRules.ToListAsync();
        Assert.Equal(2, rules.Count);
        Assert.All(rules, r => Assert.Equal(telegram.Id, r.UserId));
        Assert.Contains(rules, r => r.VpnServerId == 7 && r.Mode == VpnServerAccessRuleMode.Allow);
        Assert.Contains(rules, r => r.VpnServerId == 8 && r.Mode == VpnServerAccessRuleMode.Deny);
        Assert.DoesNotContain(response.Warnings, w => w.Contains("overlapping", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task KeepsSurvivorAccessRule_WhenBothUsersHaveTheSameServer()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        await harness.SeedAccessRuleAsync(telegram.Id, vpnServerId: 3, VpnServerAccessRuleMode.Allow);
        await harness.SeedAccessRuleAsync(google.Id, vpnServerId: 3, VpnServerAccessRuleMode.Deny);
        await harness.SeedAccessRuleAsync(google.Id, vpnServerId: 4, VpnServerAccessRuleMode.Allow);

        var response = await harness.MergeAsync(telegram, google);

        var rules = await harness.Context.UserVpnServerAccessRules
            .OrderBy(r => r.VpnServerId)
            .ToListAsync();
        Assert.Equal(2, rules.Count);
        Assert.All(rules, r => Assert.Equal(telegram.Id, r.UserId));
        Assert.Equal(VpnServerAccessRuleMode.Allow, rules[0].Mode);
        Assert.Equal(3, rules[0].VpnServerId);
        Assert.Equal(4, rules[1].VpnServerId);
        Assert.Contains(response.Warnings, w => w.Contains("overlapping server", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task KeepsGoogleExternalId_OnMergedUserXrayLink()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        await harness.SeedIssuedXrayClientLinkAsync(GoogleExternalId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(0, response.Stats.IssuedXrayClientLinksExternalIdUpdated);
        Assert.Equal(GoogleExternalId, (await harness.Context.IssuedXrayClientLinks.SingleAsync()).ExternalId);
    }

    [Fact]
    public async Task RewritesSurvivorTelegramExternalId_OnXrayLinks_ToGoogleSub()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        await harness.SeedIssuedXrayClientLinkAsync(TelegramExternalId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.IssuedXrayClientLinksExternalIdUpdated);
        Assert.Equal(GoogleExternalId, (await harness.Context.IssuedXrayClientLinks.SingleAsync()).ExternalId);
    }

    [Fact]
    public async Task UpdatesVpnServerClient_UserId_KeepsGoogleExternalId()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var client = await harness.SeedVpnServerClientAsync(google.Id, GoogleExternalId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.VpnServerClientsUserIdUpdated);
        Assert.Equal(0, response.Stats.VpnServerClientsExternalIdUpdated);

        var updated = await harness.Context.VpnServerClients.SingleAsync(c => c.Id == client.Id);
        Assert.Equal(telegram.Id, updated.UserId);
        Assert.Equal(GoogleExternalId, updated.ExternalId);
    }

    [Fact]
    public async Task UpdatesVpnServerClientTraffic_UserId_KeepsGoogleExternalId()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var traffic = await harness.SeedVpnServerClientTrafficAsync(google.Id, GoogleExternalId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.VpnServerClientTrafficsUserIdUpdated);
        Assert.Equal(0, response.Stats.VpnServerClientTrafficsExternalIdUpdated);

        var updated = await harness.Context.VpnServerClientTraffics.SingleAsync(t => t.Id == traffic.Id);
        Assert.Equal(telegram.Id, updated.UserId);
        Assert.Equal(GoogleExternalId, updated.ExternalId);
    }

    [Fact]
    public async Task UpdatesVpnServerClientTrafficDaily_UserId_KeepsGoogleExternalId()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var daily = await harness.SeedVpnServerClientTrafficDailyAsync(google.Id, GoogleExternalId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.VpnServerClientTrafficDailiesUserIdUpdated);
        Assert.Equal(0, response.Stats.VpnServerClientTrafficDailiesExternalIdUpdated);

        var updated = await harness.Context.VpnServerClientTrafficDailies.SingleAsync(t => t.Id == daily.Id);
        Assert.Equal(telegram.Id, updated.UserId);
        Assert.Equal(GoogleExternalId, updated.ExternalId);
    }

    [Fact]
    public async Task SkipsExternalIdRewrite_WhenGoogleAndTelegramIdsAreEqual()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        const string sharedId = "same-external-id";
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(sharedId, sharedId);
        await harness.SeedIssuedOvpnFileAsync(sharedId);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(0, response.Stats.IssuedOvpnFilesExternalIdUpdated);
        Assert.Equal(sharedId, (await harness.Context.IssuedOvpnFiles.SingleAsync()).ExternalId);
    }

    [Fact]
    public async Task ReassignsDevice_AndRemovesRefreshTokens()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var device = await harness.SeedDeviceAsync(google.Id, "inst-42");
        await harness.SeedRefreshTokenAsync(google.Id, "rt-hash");

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.DevicesReassigned);
        Assert.Equal(1, response.Stats.UserRefreshTokensRemoved);
        Assert.Equal(telegram.Id, (await harness.Context.Set<Device>().SingleAsync(d => d.Id == device.Id)).UserId);
        Assert.Empty(await harness.Context.Set<UserRefreshToken>().ToListAsync());
    }

    [Fact]
    public async Task UpdatesNotificationActor_AndRecipientAdminUserIds()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var notification = await harness.SeedNotificationAsync(google.Id);
        var recipient = await harness.SeedNotificationRecipientAsync(notification.Id, google.Id);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.NotificationsActorUserIdUpdated);
        Assert.Equal(1, response.Stats.NotificationRecipientsAdminUserIdUpdated);

        Assert.Equal(telegram.Id, (await harness.Context.Notifications.SingleAsync(n => n.Id == notification.Id)).ActorUserId);
        Assert.Equal(telegram.Id, (await harness.Context.Set<NotificationRecipient>()
            .SingleAsync(r => r.Id == recipient.Id)).AdminUserId);
    }

    [Fact]
    public async Task UpdatesSentEmailLogs_ForRecipientAndSender()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var asRecipient = await harness.SeedSentEmailLogAsync(google.Id, sentByUserId: null);
        var asSender = await harness.SeedSentEmailLogAsync(recipientUserId: null, sentByUserId: google.Id);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(2, response.Stats.SentEmailLogsUpdated);
        Assert.Equal(telegram.Id, (await harness.Context.SentEmailLogs.SingleAsync(l => l.Id == asRecipient.Id)).RecipientUserId);
        Assert.Equal(telegram.Id, (await harness.Context.SentEmailLogs.SingleAsync(l => l.Id == asSender.Id)).SentByUserId);
    }

    [Fact]
    public async Task UpdatesEmailBroadcastTemplateCreatedByUserId()
    {
        await using var harness = UserMergeServiceTestHarness.Create();
        var (telegram, google) = await harness.SeedTelegramGooglePairAsync(TelegramExternalId, GoogleExternalId);
        var template = await harness.SeedEmailTemplateAsync(google.Id);

        var response = await harness.MergeAsync(telegram, google);

        Assert.Equal(1, response.Stats.EmailBroadcastTemplatesUpdated);
        Assert.Equal(telegram.Id, (await harness.Context.Set<EmailBroadcastTemplate>()
            .SingleAsync(t => t.Id == template.Id)).CreatedByUserId);
    }
}
