namespace DataGateMonitor.Services.ClientApps;

public interface IDataGateClientReleaseService
{
    /// <summary>
    /// Latest published app version per platform (<c>android</c>, <c>windows</c>, ...). A platform with no
    /// release, or whose lookup failed, is absent.
    /// </summary>
    Task<IReadOnlyDictionary<string, Version>> GetLatestVersionsAsync(CancellationToken ct);
}
