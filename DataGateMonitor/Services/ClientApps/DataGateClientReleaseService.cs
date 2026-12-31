using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using DataGateMonitor.Services.Cache;
using DataGateMonitor.Services.VpnManagerReleases;
using Microsoft.Extensions.Caching.Memory;
using StackExchange.Redis;

namespace DataGateMonitor.Services.ClientApps;

/// <summary>
/// Reads each app's latest GitHub release. Versions seen on connections are not used: unreleased test
/// builds would make every released app look outdated. Answers are shared through Redis, so restarts and
/// replicas do not ask GitHub again; without Redis they are cached in memory only.
/// </summary>
public sealed class DataGateClientReleaseService(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IRedisDatabaseProvider redis,
    ILogger<DataGateClientReleaseService> logger) : IDataGateClientReleaseService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan FailureCacheTtl = TimeSpan.FromMinutes(5);

    private static readonly IReadOnlyDictionary<string, string> Repositories = new Dictionary<string, string>
    {
        ["android"] = "IMKolganov/DataGateAndroid",
        ["ios"] = "IMKolganov/DataGateIOS",
        ["linux"] = "IMKolganov/DataGateLinux",
        ["mac"] = "IMKolganov/DataGateMac",
        ["windows"] = "IMKolganov/DataGateWin",
    };

    // Concurrent dashboard requests must not each ask GitHub while the cache is cold.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyDictionary<string, Version>> GetLatestVersionsAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var lookups = Repositories.Select(async r => (Platform: r.Key, Version: await GetLatestAsync(r.Value, ct)));

            return (await Task.WhenAll(lookups))
                .Where(r => r.Version is not null)
                .ToDictionary(r => r.Platform, r => r.Version!);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Version?> GetLatestAsync(string repository, CancellationToken ct)
    {
        var cacheKey = $"client-apps:latest-release:{repository}";
        if (cache.TryGetValue(cacheKey, out Version? cached))
            return cached;

        var db = await redis.GetDatabaseAsync(ct);
        if (db is not null)
        {
            try
            {
                var stored = await db.StringGetWithExpiryAsync(cacheKey);
                if (stored.Value.HasValue)
                {
                    // An empty value means "nothing to compare with".
                    System.Version.TryParse(stored.Value.ToString(), out cached);
                    cache.Set(cacheKey, cached, stored.Expiry ?? FailureCacheTtl);
                    return cached;
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Redis read failed for {Key}", cacheKey);
            }
        }

        Version? version = null;
        var ttl = FailureCacheTtl;
        try
        {
            var client = httpClientFactory.CreateClient(VpnManagerReleaseLatestService.HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"repos/{repository}/releases/latest");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                var release = await response.Content.ReadFromJsonAsync<ReleaseDto>(ct);
                var tag = VpnManagerReleaseLatestService.NormalizeVersionTag(release?.TagName);
                if (System.Version.TryParse(tag, out version))
                    ttl = CacheTtl;
                else
                    logger.LogWarning("Latest release of {Repository} has no usable tag_name", repository);
            }
            else if (response.StatusCode == HttpStatusCode.NotFound)
            {
                ttl = CacheTtl; // nothing released yet
            }
            else
            {
                logger.LogWarning("Latest release lookup for {Repository} failed: {StatusCode}",
                    repository, (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Latest release lookup for {Repository} threw", repository);
        }

        cache.Set(cacheKey, version, ttl);
        if (db is not null)
        {
            try
            {
                await db.StringSetAsync(cacheKey, version?.ToString() ?? string.Empty, ttl, When.Always, CommandFlags.None);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Redis write failed for {Key}", cacheKey);
            }
        }

        return version;
    }

    private sealed class ReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }
    }
}
