using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DataGateMonitor.Configurations;
using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using W = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire;

namespace DataGateMonitor.Services.ClientDiagnostics;

public sealed record ReportValidationFailure(Guid? ReportId, string Code, string Message);

public sealed class ReportValidationResult
{
    public ClientDiagnosticReport? Report { get; init; }
    public ClientDiagnosticReportRequest? Request { get; init; }
    public ReportValidationFailure? Failure { get; init; }
    public bool IsValid => Failure is null;
}

public interface IClientDiagnosticReportValidator
{
    ReportValidationResult Validate(JToken token, ClientDiagnosticsOptions options, DateTimeOffset nowUtc);
}

/// <summary>
/// Turns one untrusted JSON report into an allowlisted entity, or a precise rejection.
/// Anything not in <see cref="ClientDiagnosticReportRequest"/> is dropped; property names that look like secrets or
/// personal data reject the whole report (<see cref="W.RejectCodes.SensitiveField"/>).
/// </summary>
public sealed partial class ClientDiagnosticReportValidator : IClientDiagnosticReportValidator
{
    private static readonly Regex IdentifierRegex = IdentifierRegexImpl();
    private static readonly Regex InstallationIdRegex = InstallationIdRegexImpl();
    private static readonly Regex TextRegex = TextRegexImpl();
    private static readonly Regex Ipv4Regex = Ipv4RegexImpl();
    private static readonly Regex SecretLikeRegex = SecretLikeRegexImpl();
    private static readonly Regex DottedVersionRegex = DottedVersionRegexImpl();

    private const string Redacted = "[redacted]";
    private const long MaxDurationMs = 2_592_000_000L; // 30 days
    private const int MaxCount = 10_000;

    // Exact (normalized: lower-case, no '_' '-') property names that must never be sent.
    private static readonly HashSet<string> ForbiddenNames = new(StringComparer.Ordinal)
    {
        "password","passwd","pwd","token","accesstoken","refreshtoken","idtoken","bearer","authorization","cookie","secret",
        "apikey","privatekey","certificate","cert","ovpn","openvpnconfig","xrayconfig","vlessurl","config","configuration",
        "configcontent","telegramtoken","bottoken","email","phone","username","login","ssid","bssid","mac","macaddress",
        "imei","serial","serialnumber","idfa","idfv","gaid","advertisingid","androidid","ip","ipaddress","remoteip",
        "clientip","sourceip","destinationip","destination","domain","hostname","host","url","uri","dnsquery","dnsqueries",
        "query","browsinghistory","log","logs","logcontent","stacktrace","exception","message","payload","body","headers"
    };

    // Stems that are forbidden anywhere inside a property name (e.g. "ovpnConfig", "x_refreshToken").
    private static readonly string[] ForbiddenStems =
        ["password", "passwd", "token", "secret", "privatekey", "apikey", "authorization", "ovpn", "cookie", "imei", "credential"];

    public ReportValidationResult Validate(JToken token, ClientDiagnosticsOptions options, DateTimeOffset nowUtc)
    {
        if (token is not JObject obj)
            return Fail(null, W.RejectCodes.InvalidField, "Report must be a JSON object.");

        Guid? reportIdForError = TryReadGuid(obj, "reportId");

        // Size: UTF-8 bytes of the compact form.
        var byteCount = Encoding.UTF8.GetByteCount(obj.ToString(Formatting.None));
        if (byteCount > options.MaxReportBytes)
            return Fail(reportIdForError, W.RejectCodes.TooLarge, $"Report exceeds {options.MaxReportBytes} bytes.");

        var forbidden = FindForbiddenProperty(obj);
        if (forbidden is not null)
            return Fail(reportIdForError, W.RejectCodes.SensitiveField, $"Property '{forbidden}' is not allowed in diagnostics.");

        ClientDiagnosticReportRequest? req;
        try
        {
            var serializer = JsonSerializer.Create(new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                DateParseHandling = DateParseHandling.DateTimeOffset,
                NullValueHandling = NullValueHandling.Ignore,
                MaxDepth = ClientDiagnosticLimits.MaxJsonDepth
            });
            req = obj.ToObject<ClientDiagnosticReportRequest>(serializer);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidCastException or ArgumentException or OverflowException)
        {
            return Fail(reportIdForError, W.RejectCodes.InvalidField, "A field has the wrong type or format.");
        }

        if (req is null)
            return Fail(reportIdForError, W.RejectCodes.InvalidField, "Empty report.");

        if (req.SchemaVersion < W.MinSchemaVersion || req.SchemaVersion > W.MaxSchemaVersion)
            return Fail(req.ReportId, W.RejectCodes.UnsupportedSchemaVersion,
                $"schemaVersion must be between {W.MinSchemaVersion} and {W.MaxSchemaVersion}.");

        if (req.ReportId == Guid.Empty)
            return Fail(null, W.RejectCodes.InvalidReportId, "reportId must be a non-empty UUID.");

        var id = req.ReportId;

        if (req.OccurredAtUtc == default || req.OccurredAtUtc.Year < 2020)
            return Fail(id, W.RejectCodes.InvalidTimestamp, "occurredAtUtc is missing or invalid.");
        var occurred = req.OccurredAtUtc.ToUniversalTime();
        if (occurred > nowUtc.AddMinutes(options.MaxFutureSkewMinutes))
            return Fail(id, W.RejectCodes.InvalidTimestamp, "occurredAtUtc is in the future.");
        if (occurred < nowUtc.AddDays(-options.MaxReportAgeDays))
            return Fail(id, W.RejectCodes.TooOld, $"Reports older than {options.MaxReportAgeDays} days are not accepted.");

        if (!TryIdentifier(req.EventType, required: true, out var eventType))
            return Fail(id, W.RejectCodes.InvalidField, "eventType is required and must match the identifier pattern.");
        eventType = Canonical(W.EventTypes.All, eventType!);

        if (!TryIdentifier(req.Severity, required: false, out var severity))
            return Fail(id, W.RejectCodes.InvalidField, "severity is invalid.");
        severity = severity is null ? W.Severities.Info : Canonical(W.Severities.All, severity);

        var client = req.Client;
        if (client is null || string.IsNullOrWhiteSpace(client.Platform) || string.IsNullOrWhiteSpace(client.Version))
            return Fail(id, W.RejectCodes.MissingField, "client.platform and client.version are required.");

        if (!TryIdentifier(client.Platform, required: true, out var platform))
            return Fail(id, W.RejectCodes.InvalidField, "client.platform is invalid.");
        platform = Canonical(W.Platforms.All, platform!);

        if (!TryText(client.Version, ClientDiagnosticLimits.MaxVersionLength, required: true, out var clientVersion, versionLike: true) ||
            !TryText(client.BuildNumber, ClientDiagnosticLimits.MaxVersionLength, false, out var build, versionLike: true) ||
            !TryText(client.OsVersion, ClientDiagnosticLimits.MaxOsVersionLength, false, out var osVersion, versionLike: true) ||
            !TryText(client.Architecture, ClientDiagnosticLimits.MaxVersionLength, false, out var arch) ||
            !TryText(client.DeviceModel, ClientDiagnosticLimits.MaxDeviceModelLength, false, out var deviceModel) ||
            !TryText(client.EngineVersion, ClientDiagnosticLimits.MaxDeviceModelLength, false, out var engineVersion, versionLike: true))
            return Fail(id, W.RejectCodes.InvalidField, "A client.* field is too long or contains disallowed characters.");

        string? installationId = null;
        if (!string.IsNullOrWhiteSpace(req.InstallationId))
        {
            installationId = req.InstallationId.Trim();
            if (!InstallationIdRegex.IsMatch(installationId))
                return Fail(id, W.RejectCodes.InvalidField, "installationId must be 8-64 characters of [A-Za-z0-9_-].");
        }

        if (req.SequenceNumber is < 0 or > 1_000_000)
            return Fail(id, W.RejectCodes.InvalidField, "sequenceNumber must be 0..1000000.");

        // Optional sub-objects.
        var net = req.Network;
        var conn = req.Connection;
        var fail = req.Failure;
        var rec = req.Recovery;

        if (!TryIdentifier(net?.Type, false, out var networkType) ||
            !TryIdentifier(conn?.Protocol, false, out var protocol) ||
            !TryIdentifier(conn?.Transport, false, out var transport) ||
            !TryIdentifier(conn?.SelectionMode, false, out var selectionMode) ||
            !TryIdentifier(fail?.Stage, false, out var failStage) ||
            !TryIdentifier(fail?.Reason, false, out var failReason))
            return Fail(id, W.RejectCodes.InvalidField, "An enum-like field contains disallowed characters or is too long.");

        networkType = networkType is null ? null : Canonical(W.NetworkTypes.All, networkType);
        failStage = failStage is null ? null : Canonical(W.FailureStages.All, failStage);
        failReason = failReason is null ? null : Canonical(W.FailureReasons.All, failReason);

        if (!InRange(conn?.ServerId, 0, int.MaxValue) || !InRange(rec?.OriginalServerId, 0, int.MaxValue) ||
            !InRange(rec?.NewServerId, 0, int.MaxValue) ||
            !InRange(conn?.ConnectedDurationMs, 0, MaxDurationMs) || !InRange(rec?.DurationMs, 0, MaxDurationMs) ||
            !InRange(rec?.SameServerAttempts, 0, MaxCount) || !InRange(rec?.AlternativeServerAttempts, 0, MaxCount))
            return Fail(id, W.RejectCodes.InvalidField, "A numeric field is out of range.");

        // Attempts.
        var attempts = req.Attempts ?? [];
        if (attempts.Count > ClientDiagnosticLimits.MaxAttemptsPerReport)
            return Fail(id, W.RejectCodes.InvalidField, $"At most {ClientDiagnosticLimits.MaxAttemptsPerReport} attempts per report.");

        var attemptEntities = new List<ClientConnectionAttempt>(attempts.Count);
        short ordinal = 0;
        foreach (var a in attempts)
        {
            if (a is null || !TryIdentifier(a.Result, true, out var result) ||
                !TryIdentifier(a.Protocol, false, out var aProto) || !TryIdentifier(a.Transport, false, out var aTrans) ||
                !TryIdentifier(a.Stage, false, out var aStage) || !TryIdentifier(a.Reason, false, out var aReason) ||
                !InRange(a.ServerId, 0, int.MaxValue) || !InRange(a.DurationMs, 0, MaxDurationMs))
                return Fail(id, W.RejectCodes.InvalidField, "An attempt entry is invalid.");

            attemptEntities.Add(new ClientConnectionAttempt
            {
                AttemptId = a.AttemptId == Guid.Empty ? null : a.AttemptId,
                ConnectionSessionId = req.ConnectionSessionId == Guid.Empty ? null : req.ConnectionSessionId,
                Ordinal = ordinal++,
                ServerId = a.ServerId,
                Protocol = aProto,
                Transport = aTrans,
                Stage = aStage is null ? null : Canonical(W.FailureStages.All, aStage),
                Result = Canonical([W.AttemptResults.Succeeded, W.AttemptResults.Failed, W.AttemptResults.Cancelled, W.AttemptResults.Skipped], result!),
                Reason = aReason is null ? null : Canonical(W.FailureReasons.All, aReason),
                DurationMs = a.DurationMs,
                OccurredAtUtc = occurred
            });
        }

        // An attempt outcome reported only through the event itself still counts as one attempt (deduplicated by AttemptId).
        if (attemptEntities.Count == 0 && req.AttemptId is { } singleAttemptId && singleAttemptId != Guid.Empty &&
            (eventType == W.EventTypes.ConnectionEstablished || eventType == W.EventTypes.ConnectionAttemptFailed))
        {
            attemptEntities.Add(new ClientConnectionAttempt
            {
                AttemptId = singleAttemptId,
                ConnectionSessionId = req.ConnectionSessionId == Guid.Empty ? null : req.ConnectionSessionId,
                Ordinal = 0,
                ServerId = conn?.ServerId,
                Protocol = protocol,
                Transport = transport,
                Stage = failStage,
                Result = eventType == W.EventTypes.ConnectionEstablished ? W.AttemptResults.Succeeded : W.AttemptResults.Failed,
                Reason = failReason,
                OccurredAtUtc = occurred
            });
        }

        // Timeline.
        var timelineIn = req.Timeline ?? [];
        if (timelineIn.Count > options.MaxTimelineEntries)
            return Fail(id, W.RejectCodes.TooManyTimelineEntries, $"At most {options.MaxTimelineEntries} timeline entries.");

        var timeline = new List<object>(timelineIn.Count);
        foreach (var t in timelineIn)
        {
            if (t is null || !TryIdentifier(t.EventType, true, out var tEvent) ||
                !TryIdentifier(t.Stage, false, out var tStage) || !TryIdentifier(t.Reason, false, out var tReason) ||
                !InRange(t.ServerId, 0, int.MaxValue) || t.OffsetMs is < 0 or > 86_400_000)
                return Fail(id, W.RejectCodes.InvalidField, "A timeline entry is invalid.");
            timeline.Add(new { o = t.OffsetMs, e = Canonical(W.EventTypes.All, tEvent!), s = tStage, r = tReason, v = t.ServerId });
        }

        string? details = null;
        if (timeline.Count > 0 || net?.Ipv4Available is not null || net?.Ipv6Available is not null)
        {
            details = JsonConvert.SerializeObject(new
            {
                ipv4 = net?.Ipv4Available,
                ipv6 = net?.Ipv6Available,
                timeline = timeline.Count == 0 ? null : timeline
            }, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
        }

        var report = new ClientDiagnosticReport
        {
            ReportId = id,
            ConnectionSessionId = req.ConnectionSessionId == Guid.Empty ? null : req.ConnectionSessionId,
            AttemptId = req.AttemptId == Guid.Empty ? null : req.AttemptId,
            SequenceNumber = req.SequenceNumber,
            InstallationId = installationId,
            ServerId = conn?.ServerId,
            Platform = platform,
            ClientVersion = clientVersion!,
            BuildNumber = build,
            OsVersion = osVersion,
            Architecture = arch,
            DeviceModel = deviceModel,
            EngineVersion = engineVersion,
            Protocol = protocol,
            Transport = transport,
            SelectionMode = selectionMode,
            EventType = eventType,
            Severity = severity,
            FailureStage = failStage,
            FailureReason = failReason,
            NativeErrorCode = fail?.NativeErrorCode,
            UserInitiated = fail?.UserInitiated,
            NetworkType = networkType,
            InternetAvailable = net?.InternetAvailable,
            BackendAvailable = net?.BackendAvailable,
            NetworkChanged = net?.NetworkChanged,
            Recovered = rec?.Recovered,
            SameServerAttempts = rec?.SameServerAttempts,
            AlternativeServerAttempts = rec?.AlternativeServerAttempts,
            OriginalServerId = rec?.OriginalServerId,
            NewServerId = rec?.NewServerId,
            RecoveryDurationMs = rec?.DurationMs,
            ConnectedDurationMs = conn?.ConnectedDurationMs,
            OccurredAtUtc = occurred,
            SchemaVersion = (short)req.SchemaVersion,
            Details = details,
            Attempts = attemptEntities
        };

        return new ReportValidationResult { Report = report, Request = req };
    }

    // ---------- helpers ----------

    private static ReportValidationResult Fail(Guid? id, string code, string message) =>
        new() { Failure = new ReportValidationFailure(id, code, message) };

    /// <summary>Best-effort reportId of an untrusted report (for acknowledging it even when it is rejected). null when absent or malformed.</summary>
    public static Guid? TryReadReportId(JToken? token) => token is JObject o ? TryReadGuid(o, "reportId") : null;

    private static Guid? TryReadGuid(JObject obj, string name)
    {
        var v = obj.GetValue(name, StringComparison.OrdinalIgnoreCase);
        return v is { Type: JTokenType.String } && Guid.TryParse(v.Value<string>(), out var g) && g != Guid.Empty ? g : null;
    }

    /// <summary>Enum-like value: trimmed, must match the identifier pattern. null/empty is valid when optional.</summary>
    private static bool TryIdentifier(string? raw, bool required, out string? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw))
            return !required;
        var trimmed = raw.Trim();
        if (!IdentifierRegex.IsMatch(trimmed))
            return false;
        value = trimmed;
        return true;
    }

    /// <summary>Descriptive value (version, model): printable, bounded, secrets/IPs/e-mails redacted.</summary>
    private static bool TryText(string? raw, int maxLength, bool required, out string? value, bool versionLike = false)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw))
            return !required;
        var trimmed = raw.Trim();
        if (trimmed.Length > maxLength)
            return false;
        if (!TextRegex.IsMatch(trimmed))
            return false;
        // A dotted numeric version such as "1.0.3.156" has the shape of an IPv4 address but is not one: keep it.
        value = !(versionLike && DottedVersionRegex.IsMatch(trimmed)) && LooksSensitive(trimmed) ? Redacted : trimmed;
        return true;
    }

    internal static bool LooksSensitive(string s) =>
        s.Contains('@') || Ipv4Regex.IsMatch(s) || SecretLikeRegex.IsMatch(s);

    private static string Canonical(IEnumerable<string> known, string value)
    {
        foreach (var k in known)
            if (string.Equals(k, value, StringComparison.OrdinalIgnoreCase))
                return k;
        return value;
    }

    private static bool InRange(int? v, int min, int max) => v is null || (v >= min && v <= max);
    private static bool InRange(long? v, long min, long max) => v is null || (v >= min && v <= max);

    private static string? FindForbiddenProperty(JContainer token)
    {
        foreach (var prop in token.DescendantsAndSelf().OfType<JProperty>())
        {
            var normalized = prop.Name.Replace("_", "").Replace("-", "").ToLowerInvariant();
            if (ForbiddenNames.Contains(normalized) || ForbiddenStems.Any(normalized.Contains))
                return prop.Name.Length > 40 ? prop.Name[..40] : prop.Name;
        }
        return null;
    }

    [GeneratedRegex(ClientDiagnosticLimits.IdentifierPattern, RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierRegexImpl();

    [GeneratedRegex("^[A-Za-z0-9_\\-]{8,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex InstallationIdRegexImpl();

    [GeneratedRegex("^[A-Za-z0-9 ._+\\-(),/:;#~]{1,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex TextRegexImpl();

    [GeneratedRegex("^[0-9]{1,6}(?:\\.[0-9]{1,6}){1,3}(?:[-+][A-Za-z0-9.]{1,16})?$", RegexOptions.CultureInvariant)]
    private static partial Regex DottedVersionRegexImpl();

    [GeneratedRegex("(?<![0-9])(?:[0-9]{1,3}\\.){3}[0-9]{1,3}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4RegexImpl();

    // JWT, PEM markers, "Bearer ", long hex/base64-ish blobs.
    [GeneratedRegex("eyJ[A-Za-z0-9_\\-]{8,}|BEGIN |(?i:bearer)|[A-Fa-f0-9]{32,}|[A-Za-z0-9+/_\\-]{40,}", RegexOptions.CultureInvariant)]
    private static partial Regex SecretLikeRegexImpl();
}
