using DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Dto;

namespace DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Responses;

public sealed class AvailabilityOverviewResponse
{
    public DateTimeOffset FromUtc { get; set; }

    public DateTimeOffset ToUtc { get; set; }

    public int ServersCreated { get; set; }

    public int Incidents { get; set; }

    /// <summary>Servers with an unrecovered <c>blocked_for_probe</c> incident started in the period.</summary>
    public int BlockedServers { get; set; }

    /// <summary>Median age of a server at the moment it was blocked; null when none was.</summary>
    public double? MedianHoursToBlock { get; set; }

    public Dictionary<string, int> ByVerdict { get; set; } = [];

    public Dictionary<string, int> ByCause { get; set; } = [];

    public List<AvailabilityOverviewDayDto> Days { get; set; } = [];

    public List<AvailabilityIncidentDto> Items { get; set; } = [];
}
