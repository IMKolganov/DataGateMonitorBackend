namespace DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;

public class PutInstalledAppsResponse
{
    public int Total { get; set; }
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Removed { get; set; }
}
