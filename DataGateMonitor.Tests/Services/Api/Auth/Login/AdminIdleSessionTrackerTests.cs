using DataGateMonitor.Services.Api.Auth.Login;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace DataGateMonitor.Tests.Services.Api.Auth.Login;

public class AdminIdleSessionTrackerTests
{
    private static AdminIdleSessionTracker CreateSut(int minutes = 15)
    {
        var provider = new Mock<IAdminIdleTimeoutProvider>();
        provider.Setup(p => p.GetMinutesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(minutes);
        return new AdminIdleSessionTracker(provider.Object, new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public async Task IsExpired_WhenUserIdInvalid_ReturnsTrue()
    {
        Assert.True(await CreateSut().IsExpiredAsync(0));
    }

    [Fact]
    public async Task IsExpired_WhenNeverTouched_ReturnsTrue()
    {
        Assert.True(await CreateSut().IsExpiredAsync(7));
    }

    [Fact]
    public async Task Touch_ThenIsExpired_ReturnsFalse()
    {
        var sut = CreateSut();
        sut.Touch(42);
        Assert.False(await sut.IsExpiredAsync(42));
    }

    [Fact]
    public void Touch_DoesNotResolveTimeout()
    {
        var provider = new Mock<IAdminIdleTimeoutProvider>(MockBehavior.Strict);
        var sut = new AdminIdleSessionTracker(provider.Object, new MemoryCache(new MemoryCacheOptions()));

        sut.Touch(42);

        provider.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Clear_MakesSessionExpiredAgain()
    {
        var sut = CreateSut();
        sut.Touch(9);
        Assert.False(await sut.IsExpiredAsync(9));
        sut.Clear(9);
        Assert.True(await sut.IsExpiredAsync(9));
    }

    [Fact]
    public void IsAdminRole_MatchesAdminCaseInsensitive()
    {
        Assert.True(AdminIdleSessionTracker.IsAdminRole("admin"));
        Assert.True(AdminIdleSessionTracker.IsAdminRole("Admin"));
        Assert.False(AdminIdleSessionTracker.IsAdminRole("user"));
        Assert.False(AdminIdleSessionTracker.IsAdminRole("VpnUser"));
        Assert.False(AdminIdleSessionTracker.IsAdminRole(null));
    }
}
