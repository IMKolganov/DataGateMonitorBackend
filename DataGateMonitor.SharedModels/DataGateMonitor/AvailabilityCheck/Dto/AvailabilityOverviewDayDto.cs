namespace DataGateMonitor.SharedModels.DataGateMonitor.AvailabilityCheck.Dto;

public sealed class AvailabilityOverviewDayDto
{
    public DateOnly Date { get; set; }

    public int ServersCreated { get; set; }

    public int Incidents { get; set; }

    public int Blocked { get; set; }
}
