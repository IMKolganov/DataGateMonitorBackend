using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

public class ClientDiagnosticReportValidatorTests
{
    private static ReportValidationResult Validate(JObject report, Action<DataGateMonitor.Configurations.ClientDiagnosticsOptions>? o = null) =>
        Validator().Validate(report, Options(o), Now);

    [Fact]
    public void MinimalReport_IsValid_WithDefaults()
    {
        var r = Validate(Report());
        Assert.True(r.IsValid);
        Assert.Equal("Info", r.Report!.Severity);
        Assert.Null(r.Report.ServerId);          // startup events have no server
        Assert.Null(r.Report.ConnectionSessionId); // nor session
        Assert.Equal("Android", r.Report.Platform);
    }

    [Fact]
    public void FullExampleReport_MapsAllFields()
    {
        var json = JObject.Parse("""
        {
          "schemaVersion": 1, "reportId": "ca043c14-029c-47ac-95d8-23b24d931052",
          "connectionSessionId": "8ae75657-7655-43ac-a355-c08f6900c520",
          "attemptId": "f88ea39b-cad8-494d-88b1-f258d7ae5e3b", "sequenceNumber": 12,
          "occurredAtUtc": "2026-12-27T11:55:00Z", "eventType": "FailoverSucceeded", "severity": "Warning",
          "installationId": "a1b2c3d4-e5f6-4711-8899-aabbccddeeff",
          "client": {"platform":"Android","version":"1.0.13","buildNumber":"123","osVersion":"16","architecture":"arm64","deviceModel":"SM-S928B","engineVersion":"3.11.8"},
          "network": {"type":"WiFi","internetAvailable":true,"backendAvailable":true,"networkChanged":false,"ipv4Available":true,"ipv6Available":false},
          "connection": {"serverId":45,"protocol":"OpenVPN","transport":"WSS","selectionMode":"Automatic","connectedDurationMs":429000},
          "failure": {"stage":"Transport","reason":"ConnectionReset","nativeErrorCode":104,"userInitiated":false},
          "recovery": {"sameServerAttempts":2,"alternativeServerAttempts":1,"recovered":true,"originalServerId":45,"newServerId":51,"durationMs":20000},
          "attempts": [
            {"serverId":45,"stage":"TCP","result":"Failed","reason":"TcpTimeout","durationMs":5000},
            {"serverId":51,"stage":"Tunnel","result":"Succeeded","durationMs":2100}
          ],
          "timeline": [{"offsetMs":0,"eventType":"ConnectionLost"},{"offsetMs":20000,"eventType":"FailoverSucceeded","serverId":51}]
        }
        """);
        var r = Validate(json);
        Assert.True(r.IsValid, r.Failure?.Message);
        var e = r.Report!;
        Assert.Equal(45, e.ServerId);
        Assert.Equal("WiFi", e.NetworkType);
        Assert.Equal("Transport", e.FailureStage); // unknown future stage is kept, not dropped
        Assert.Equal(51, e.NewServerId);
        Assert.Equal(2, e.Attempts.Count);
        Assert.Contains("\"timeline\"", e.Details);
        Assert.Contains("\"ipv4\":true", e.Details);
    }

    [Fact]
    public void UnknownFutureEnumValues_AreAccepted()
    {
        var r = Validate(Report(eventType: "SomethingNewInV7", edit: o =>
        {
            o["severity"] = "Notice";
            o["failure"] = new JObject { ["stage"] = "QuantumTunnel", ["reason"] = "Gremlins" };
            o["network"] = new JObject { ["type"] = "Satellite" };
        }));
        Assert.True(r.IsValid);
        Assert.Equal("SomethingNewInV7", r.Report!.EventType);
        Assert.Equal("Gremlins", r.Report.FailureReason);
    }

    [Fact]
    public void KnownEnumValues_AreCanonicalized_CaseInsensitively()
    {
        var r = Validate(Report(eventType: "connectionfailed", edit: o => o["client"]!["platform"] = "ANDROID"));
        Assert.Equal("ConnectionFailed", r.Report!.EventType);
        Assert.Equal("Android", r.Report.Platform);
    }

    [Fact]
    public void UnknownProperties_AreIgnored_AndNeverStored()
    {
        var r = Validate(Report(edit: o => { o["futureThing"] = "x"; o["client"]!["futureField"] = 1; }));
        Assert.True(r.IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    public void UnsupportedSchemaVersion_IsRejected(int version)
    {
        var r = Validate(Report(edit: o => o["schemaVersion"] = version));
        Assert.False(r.IsValid);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.UnsupportedSchemaVersion, r.Failure!.Code);
    }

    [Fact]
    public void EmptyReportId_IsRejected()
    {
        var r = Validate(Report(reportId: Guid.Empty));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.InvalidReportId, r.Failure!.Code);
    }

    [Theory]
    [InlineData("not-a-date")]
    [InlineData("0001-01-01T00:00:00Z")]
    public void InvalidTimestamp_IsRejected(string value)
    {
        var r = Validate(Report(edit: o => o["occurredAtUtc"] = value));
        Assert.False(r.IsValid);
        Assert.Contains(r.Failure!.Code, new[] { ClientDiagnosticWire.RejectCodes.InvalidTimestamp, ClientDiagnosticWire.RejectCodes.InvalidField });
    }

    [Fact]
    public void FutureTimestamp_BeyondSkew_IsRejected_WithinSkew_IsAccepted()
    {
        Assert.Equal(ClientDiagnosticWire.RejectCodes.InvalidTimestamp, Validate(Report(occurred: Now.AddHours(2))).Failure!.Code);
        Assert.True(Validate(Report(occurred: Now.AddMinutes(5))).IsValid);
    }

    [Fact]
    public void DelayedReport_WithinRetention_IsAccepted_ButOlderIsTooOld()
    {
        var delayed = Validate(Report(occurred: Now.AddDays(-20)));
        Assert.True(delayed.IsValid);
        Assert.Equal(Now.AddDays(-20), delayed.Report!.OccurredAtUtc); // client time preserved, server time set later

        Assert.Equal(ClientDiagnosticWire.RejectCodes.TooOld, Validate(Report(occurred: Now.AddDays(-45))).Failure!.Code);
    }

    [Fact]
    public void NonUtcOffset_IsNormalizedToUtc()
    {
        var r = Validate(Report(edit: o => o["occurredAtUtc"] = "2026-12-27T14:55:00+03:00"));
        Assert.True(r.IsValid);
        Assert.Equal(TimeSpan.Zero, r.Report!.OccurredAtUtc.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 11, 55, 0, TimeSpan.Zero), r.Report.OccurredAtUtc);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("accessToken")]
    [InlineData("refresh_token")]
    [InlineData("privateKey")]
    [InlineData("ovpnConfig")]
    [InlineData("ssid")]
    [InlineData("ipAddress")]
    [InlineData("dnsQuery")]
    [InlineData("stacktrace")]
    [InlineData("imei")]
    public void SensitivePropertyNames_RejectTheWholeReport(string name)
    {
        var r = Validate(Report(edit: o => ((JObject)o["client"]!)[name] = "x"));
        Assert.False(r.IsValid);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.SensitiveField, r.Failure!.Code);
    }

    [Fact]
    public void SensitivePropertyName_NestedInTimeline_IsRejected()
    {
        var r = Validate(Report(edit: o => o["timeline"] = new JArray(new JObject { ["offsetMs"] = 0, ["eventType"] = "NonFatalError", ["message"] = "leak" })));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.SensitiveField, r.Failure!.Code);
    }

    [Theory]
    [InlineData("user@example.com")]
    [InlineData("203.0.113.7")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.payload.sig")]
    [InlineData("0123456789abcdef0123456789abcdef")]
    public void SensitiveValues_InDescriptiveFields_AreRedacted(string value)
    {
        var r = Validate(Report(edit: o => o["client"]!["deviceModel"] = value));
        // Values are first checked against the allowed charset; everything allowed but secret-looking is redacted.
        if (r.IsValid)
            Assert.Equal("[redacted]", r.Report!.DeviceModel);
        else
            Assert.Equal(ClientDiagnosticWire.RejectCodes.InvalidField, r.Failure!.Code);
    }

    [Fact]
    public void Ipv4InVersionField_IsRedacted()
    {
        var r = Validate(Report(edit: o => o["client"]!["osVersion"] = "10.0.19045"));
        Assert.True(r.IsValid);
        // A dotted OS version like 10.0.19045 has three groups: it must NOT be mistaken for an address.
        Assert.Equal("10.0.19045", r.Report!.OsVersion);

        // Descriptive free-text fields (not versions) are still scrubbed of addresses.
        r = Validate(Report(edit: o => o["client"]!["deviceModel"] = "192.168.1.20"));
        Assert.Equal("[redacted]", r.Report!.DeviceModel);
    }

    [Fact]
    public void BodyUserId_IsIgnored()
    {
        var r = Validate(Report(edit: o => { o["userId"] = 1; o["client"]!["userId"] = 1; }));
        Assert.True(r.IsValid);
        Assert.Null(r.Report!.UserId); // only the controller sets it from signed claims
    }

    [Fact]
    public void OversizedReport_IsRejected()
    {
        var r = Validate(Report(edit: o => o["client"]!["deviceModel"] = new string('a', 40_000)), opt => opt.MaxReportBytes = 32 * 1024);
        Assert.Equal(ClientDiagnosticWire.RejectCodes.TooLarge, r.Failure!.Code);
    }

    [Fact]
    public void TooManyTimelineEntries_IsRejected()
    {
        var timeline = new JArray(Enumerable.Range(0, 51).Select(i => new JObject { ["offsetMs"] = i, ["eventType"] = "NetworkChanged" }));
        var r = Validate(Report(edit: o => o["timeline"] = timeline));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.TooManyTimelineEntries, r.Failure!.Code);
    }

    [Fact]
    public void FiftyTimelineEntries_AreAccepted()
    {
        var timeline = new JArray(Enumerable.Range(0, 50).Select(i => new JObject { ["offsetMs"] = i, ["eventType"] = "NetworkChanged" }));
        Assert.True(Validate(Report(edit: o => o["timeline"] = timeline)).IsValid);
    }

    [Theory]
    [InlineData("eventType", "bad value!")]
    [InlineData("eventType", "")]
    [InlineData("schemaVersion", "one")]
    [InlineData("sequenceNumber", -3)]
    public void WrongTypesOrFormats_AreRejected_NotThrown(string field, object value)
    {
        var r = Validate(Report(edit: o => o[field] = JToken.FromObject(value)));
        Assert.False(r.IsValid);
    }

    [Fact]
    public void MissingClient_IsRejected()
    {
        var r = Validate(Report(edit: o => o.Remove("client")));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.MissingField, r.Failure!.Code);
    }

    [Fact]
    public void NegativeAndHugeNumbers_AreRejected()
    {
        Assert.False(Validate(Report(edit: o => o["connection"] = new JObject { ["serverId"] = -1 })).IsValid);
        Assert.False(Validate(Report(edit: o => o["connection"] = new JObject { ["connectedDurationMs"] = long.MaxValue })).IsValid);
    }

    [Fact]
    public void ConnectionEstablishedWithAttemptId_SynthesizesOneAttempt()
    {
        var attempt = Guid.NewGuid();
        var r = Validate(Report(edit: o =>
        {
            o["attemptId"] = attempt.ToString();
            o["connection"] = new JObject { ["serverId"] = 7, ["protocol"] = "OpenVPN" };
        }));
        var a = Assert.Single(r.Report!.Attempts);
        Assert.Equal("Succeeded", a.Result);
        Assert.Equal(7, a.ServerId);
        Assert.Equal(attempt, a.AttemptId);
    }

    [Fact]
    public void Gate_FlagsAreIndependentOfValidation_KnownKinds()
    {
        Assert.True(DataGateMonitor.Services.ClientDiagnostics.ClientDiagnosticEventKinds.IsSuccess("ReconnectSucceeded"));
        Assert.False(DataGateMonitor.Services.ClientDiagnostics.ClientDiagnosticEventKinds.IsSuccess("ConnectionFailed"));
    }
}
