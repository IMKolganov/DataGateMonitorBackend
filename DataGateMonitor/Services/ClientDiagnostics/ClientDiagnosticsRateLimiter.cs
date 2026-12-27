using DataGateMonitor.Configurations;
using Microsoft.Extensions.Caching.Memory;

namespace DataGateMonitor.Services.ClientDiagnostics;

/// <summary>Rate limiter dedicated to diagnostics: its own counters, never shared with crash ingestion.</summary>
public interface IClientDiagnosticsRateLimiter
{
    bool TryConsume(string key, int maxRequests, int windowSeconds, out int retryAfterSeconds);
}

public sealed class ClientDiagnosticsRateLimiter(IMemoryCache cache) : IClientDiagnosticsRateLimiter
{
    private sealed class Bucket
    {
        public DateTimeOffset WindowStart;
        public int Count;
    }

    private readonly object _gate = new();

    public bool TryConsume(string key, int maxRequests, int windowSeconds, out int retryAfterSeconds)
    {
        var cacheKey = "cd-rl:" + key;
        var now = DateTimeOffset.UtcNow;
        retryAfterSeconds = windowSeconds;

        lock (_gate)
        {
            if (!cache.TryGetValue(cacheKey, out Bucket? bucket) || bucket is null ||
                (now - bucket.WindowStart).TotalSeconds >= windowSeconds)
            {
                // Size-limited by expiry: an idle key disappears after one window.
                bucket = new Bucket { WindowStart = now, Count = 0 };
                cache.Set(cacheKey, bucket, TimeSpan.FromSeconds(windowSeconds + 1));
            }

            if (bucket.Count >= maxRequests)
            {
                retryAfterSeconds = Math.Max(1, windowSeconds - (int)(now - bucket.WindowStart).TotalSeconds);
                return false;
            }

            bucket.Count++;
            return true;
        }
    }
}
