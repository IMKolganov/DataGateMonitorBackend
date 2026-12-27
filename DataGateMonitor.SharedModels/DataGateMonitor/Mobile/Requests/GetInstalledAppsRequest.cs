namespace DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;

/// <summary>Admin filters for the installed-apps reports; all filters are combined.</summary>
public class GetInstalledAppsRequest
{
    public const int MaxPageSize = 500;

    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;

    /// <summary>Case-insensitive part of the package name or label.</summary>
    public string? Search { get; set; }

    /// <summary>Case-insensitive part of the user's name or email, or the exact user id.</summary>
    public string? User { get; set; }

    /// <summary>Exact package name.</summary>
    public string? PackageName { get; set; }

    public bool IncludeSystem { get; set; }
}
