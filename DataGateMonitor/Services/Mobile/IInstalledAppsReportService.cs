using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Mobile.Responses;

namespace DataGateMonitor.Services.Mobile;

public interface IInstalledAppsReportService
{
    Task<InstalledAppsPageResponse> GetAppsAsync(GetInstalledAppsRequest request, CancellationToken ct);
    Task<InstalledAppsSummaryResponse> GetSummaryAsync(GetInstalledAppsRequest request, CancellationToken ct);
}
