using DataGateMonitor.Controllers;
using Microsoft.AspNetCore.Authorization;

namespace DataGateMonitor.Tests.Controllers;

public class AnnouncementsControllerTests
{
    [Theory]
    [InlineData(nameof(AnnouncementsController.GetLatest), null)]
    [InlineData(nameof(AnnouncementsController.MarkRead), null)]
    [InlineData(nameof(AnnouncementsController.Create), "Admin,App")]
    [InlineData(nameof(AnnouncementsController.Delete), "Admin,App")]
    public void Only_Publishing_Is_Restricted_To_Admins(string action, string? roles)
    {
        Assert.NotEmpty(typeof(AnnouncementsController).GetCustomAttributes(typeof(AuthorizeAttribute), true));

        var attribute = typeof(AnnouncementsController).GetMethod(action)!
            .GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.Equal(roles, attribute?.Roles);
    }
}
