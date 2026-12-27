using DataGateMonitor.SharedModels.Responses;

namespace DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;

/// <summary>One app on one device of one user.</summary>
public class InstalledAppRow
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string? UserName { get; set; }
    public string? UserEmail { get; set; }
    public string InstallationId { get; set; } = string.Empty;
    public string PackageName { get; set; } = string.Empty;
    public string? Label { get; set; }
    public bool IsSystemApp { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
}

/// <summary>One package with the number of users and devices that have it.</summary>
public class InstalledAppSummary
{
    public string PackageName { get; set; } = string.Empty;
    public string? Label { get; set; }
    public bool IsSystemApp { get; set; }
    public int UsersCount { get; set; }
    public int DevicesCount { get; set; }
}

public class InstalledAppsPageResponse
{
    public PagedResponse<InstalledAppRow> Apps { get; set; } = new();
}

public class InstalledAppsSummaryResponse
{
    public PagedResponse<InstalledAppSummary> Apps { get; set; } = new();
}
