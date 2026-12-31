using System.Net;
using System.Net.Sockets;

namespace DataGateMonitor.Services.AvailabilityCheck;

/// <summary>What the backend itself sees for a server, step by step. A null step was not attempted.</summary>
public sealed record AvailabilityControlResult(bool? DnsOk, bool? TcpOk, bool? HttpOk, string? Error);

public interface IAvailabilityControlProbe
{
    Task<AvailabilityControlResult> CheckAsync(string targetUrl, CancellationToken ct);
}

/// <summary>Second vantage point: DNS, TCP and HTTP from the backend host.</summary>
public sealed class AvailabilityControlProbe(IHttpClientFactory httpClientFactory) : IAvailabilityControlProbe
{
    public const string HttpClientName = "AvailabilityControlProbe";
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(10);

    public async Task<AvailabilityControlResult> CheckAsync(string targetUrl, CancellationToken ct)
    {
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
            return new(null, null, null, "invalid URL");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(StepTimeout * 3);
        bool? dns = null, tcp = null;
        try
        {
            IPAddress[] addresses;
            try
            {
                addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, timeout.Token);
                dns = addresses.Length > 0;
            }
            catch (SocketException ex)
            {
                return new(false, null, null, ex.Message);
            }

            using (var client = new TcpClient())
            {
                tcp = false;
                using var connect = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                connect.CancelAfter(StepTimeout);
                await client.ConnectAsync(addresses, uri.Port, connect.Token);
                tcp = true;
            }

            // Any HTTP answer counts, the same rule as for the external probe (the node API replies 401).
            using var response = await httpClientFactory.CreateClient(HttpClientName)
                .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return new(true, true, true, null);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return new(dns, tcp, tcp == true ? false : null, ex.Message);
        }
    }
}
