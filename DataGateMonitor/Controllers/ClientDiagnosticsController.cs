using System.Security.Claims;
using System.Text;
using DataGateMonitor.Configurations;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientIdentity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using W = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire;

namespace DataGateMonitor.Controllers;

/// <summary>
/// Client-facing diagnostics API. Anonymous on purpose: failures before login must be reportable.
/// A valid Bearer token is used only to attach the user id from signed claims; an invalid or expired one is treated as anonymous.
/// This controller never touches VPN, quota, subscription or authentication state, and storage failures answer 503 + Retry-After.
/// </summary>
[ApiController]
[Route("api/v1/client-diagnostics")]
public sealed class ClientDiagnosticsController(
    IClientDiagnosticsIngestService ingest,
    IClientDiagnosticsPolicyService policy,
    IClientDiagnosticsSettings settings,
    IClientDiagnosticsRateLimiter rateLimiter,
    IClientDiagnosticsMetrics metrics,
    ILogger<ClientDiagnosticsController> logger) : ControllerBase
{
    [HttpPost("ingest")]
    [AllowAnonymous]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ClientDiagnosticIngestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ClientDiagnosticIngestResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Ingest(CancellationToken cancellationToken)
    {
        var o = settings.Current;
        if (!o.Enabled)
            return Ok(new ClientDiagnosticIngestResponse
            {
                Status = W.IngestStatuses.Disabled,
                Code = W.RejectCodes.DiagnosticsDisabled,
                Message = "Diagnostics ingestion is disabled. Stop sending and re-read the policy."
            });

        var gate = await ReadRequestAsync(o, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        try
        {
            var response = await ingest.IngestAsync([gate.Body!], BuildContext(), cancellationToken);
            var item = response.Results[0];
            switch (item.Status)
            {
                case W.IngestStatuses.RetryLater:
                    return Unavailable(item.RetryAfterSeconds ?? o.StorageRetryAfterSeconds);
                case W.IngestStatuses.Rejected:
                    return item.Code == W.RejectCodes.TooLarge
                        ? StatusCode(StatusCodes.Status413PayloadTooLarge, item)
                        : BadRequest(item);
                default:
                    return Ok(item);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Client diagnostics ingest failed. TraceId={TraceId}", HttpContext.TraceIdentifier);
            return Unavailable(o.StorageRetryAfterSeconds);
        }
    }

    [HttpPost("batch")]
    [AllowAnonymous]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(ClientDiagnosticBatchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Batch(CancellationToken cancellationToken)
    {
        var o = settings.Current;
        if (!o.Enabled)
            return Ok(new ClientDiagnosticBatchResponse { Disabled = true });

        var gate = await ReadRequestAsync(o, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Body is not JObject root || root["reports"] is not JArray array)
            return Reject(StatusCodes.Status400BadRequest, "Body must be {\"schemaVersion\":1,\"reports\":[...]}.");
        if (array.Count == 0 || array.Count > o.MaxBatchReports)
            return Reject(StatusCodes.Status400BadRequest, $"reports must contain 1..{o.MaxBatchReports} items.");

        try
        {
            var response = await ingest.IngestAsync(array.ToList(), BuildContext(), cancellationToken);
            if (response.Results.Count > 0 && response.RetryLater == response.Results.Count)
                return Unavailable(response.Results.Max(r => r.RetryAfterSeconds ?? o.StorageRetryAfterSeconds));
            return Ok(response);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Client diagnostics batch failed. TraceId={TraceId}", HttpContext.TraceIdentifier);
            return Unavailable(o.StorageRetryAfterSeconds);
        }
    }

    [HttpGet("policy")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ClientDiagnosticPolicyResponse), StatusCodes.Status200OK)]
    public IActionResult Policy([FromQuery] string? platform = null, [FromQuery] string? clientVersion = null)
    {
        if (HttpContext.Items[Middlewares.ClientIdentityMiddleware.HttpContextItemKey] is ClientInfo identity)
        {
            platform ??= identity.Name;
            clientVersion ??= identity.Version;
        }
        platform ??= Request.Headers[ClientIdentityRules.NameHeader].FirstOrDefault();
        clientVersion ??= Request.Headers[ClientIdentityRules.VersionHeader].FirstOrDefault();

        var result = policy.GetPolicy(platform, clientVersion);
        Response.Headers.CacheControl = $"private, max-age={result.PolicyCacheSeconds}";
        return Ok(result);
    }

    // ---------------- helpers ----------------

    private sealed record RequestGate(JToken? Body, IActionResult? Error);

    /// <summary>HTTPS, rate limit, bounded read and depth-limited parse. The body is never logged.</summary>
    private async Task<RequestGate> ReadRequestAsync(ClientDiagnosticsOptions o, CancellationToken ct)
    {
        if (o.RequireHttps && !Request.IsHttps)
            return new RequestGate(null, Reject(StatusCodes.Status400BadRequest, "HTTPS is required."));

        var userId = ResolveUserId();
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var key = userId is int id ? $"u:{id}" : $"ip:{ip}";
        var limit = userId is null ? o.AnonymousRateLimitRequests : o.AuthenticatedRateLimitRequests;
        if (!rateLimiter.TryConsume(key, limit, o.RateLimitWindowSeconds, out var retryAfter))
        {
            retryAfter = ClientDiagnosticsIngestService.ClampRetryAfter(retryAfter);
            Response.Headers.RetryAfter = retryAfter.ToString();
            metrics.RecordRequestRejected(StatusCodes.Status429TooManyRequests);
            return new RequestGate(null, StatusCode(StatusCodes.Status429TooManyRequests,
                new ClientDiagnosticIngestResponse { Status = W.IngestStatuses.RetryLater, Code = "RateLimited", RetryAfterSeconds = retryAfter }));
        }

        if (Request.ContentLength is long declared && declared > o.MaxRequestBytes)
            return new RequestGate(null, Reject(StatusCodes.Status413PayloadTooLarge, "Payload is too large."));

        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        var total = 0;
        try
        {
            while (true)
            {
                var read = await Request.Body.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                if (read <= 0) break;
                total += read;
                if (total > o.MaxRequestBytes)
                    return new RequestGate(null, Reject(StatusCodes.Status413PayloadTooLarge, "Payload is too large."));
                ms.Write(buffer, 0, read);
            }
        }
        catch (Exception ex) when ((ex is IOException || ex is Microsoft.AspNetCore.Http.BadHttpRequestException) && !ct.IsCancellationRequested)
        {
            // Transport-level body failure (client abort, malformed framing): a client error, not a server fault.
            return new RequestGate(null, Reject(StatusCodes.Status400BadRequest, "The request body could not be read."));
        }

        if (total == 0)
            return new RequestGate(null, Reject(StatusCodes.Status400BadRequest, "Body is empty."));

        try
        {
            using var reader = new JsonTextReader(new StringReader(
                new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(ms.GetBuffer(), 0, total)))
            {
                MaxDepth = ClientDiagnosticLimits.MaxJsonDepth,
                DateParseHandling = DateParseHandling.None
            };
            var token = await JToken.ReadFromAsync(reader, ct);
            return new RequestGate(token, null);
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            return new RequestGate(null, Reject(StatusCodes.Status400BadRequest, "Body is not valid JSON."));
        }
    }

    private ClientDiagnosticsIngestContext BuildContext() =>
        new(ResolveUserId(), HttpContext.Connection.RemoteIpAddress?.ToString());

    /// <summary>User id from the signed JWT only. Service ("App") tokens and non-numeric subjects are anonymous.</summary>
    private int? ResolveUserId()
    {
        if (User.Identity?.IsAuthenticated != true || User.IsInRole("App"))
            return null;
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out var id) && id > 0 ? id : null;
    }

    private ObjectResult Reject(int status, string message)
    {
        metrics.RecordRequestRejected(status);
        return StatusCode(status, new ClientDiagnosticIngestResponse
        {
            Status = W.IngestStatuses.Rejected,
            Code = status == StatusCodes.Status413PayloadTooLarge ? W.RejectCodes.TooLarge : W.RejectCodes.InvalidField,
            Message = message
        });
    }

    private ObjectResult Unavailable(int retryAfterSeconds)
    {
        retryAfterSeconds = ClientDiagnosticsIngestService.ClampRetryAfter(retryAfterSeconds);
        Response.Headers.RetryAfter = retryAfterSeconds.ToString();
        metrics.RecordRequestRejected(StatusCodes.Status503ServiceUnavailable);
        return StatusCode(StatusCodes.Status503ServiceUnavailable, new ClientDiagnosticIngestResponse
        {
            Status = W.IngestStatuses.RetryLater,
            Code = W.RejectCodes.StorageUnavailable,
            RetryAfterSeconds = retryAfterSeconds
        });
    }
}
