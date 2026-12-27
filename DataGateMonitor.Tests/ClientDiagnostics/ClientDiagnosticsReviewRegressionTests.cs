using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using Newtonsoft.Json.Linq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

/// <summary>Regression and edge-case tests added during code review.</summary>
public class ClientDiagnosticsReviewRegressionTests
{
    private static ReportValidationResult Validate(JObject report, Action<DataGateMonitor.Configurations.ClientDiagnosticsOptions>? o = null) =>
        Validator().Validate(report, Options(o), Now);

    [Theory]
    [InlineData("1.0.3.156")]
    [InlineData("1.0.17.0")]
    [InlineData("10.0.22631.4602")]
    [InlineData("2.4.1.7-beta")]
    public void FourPartVersions_AreNotMistakenForIpAddresses(string version)
    {
        var r = Validate(Report(edit: o =>
        {
            o["client"]!["version"] = version;
            o["client"]!["osVersion"] = version;
            o["client"]!["buildNumber"] = version;
            o["client"]!["engineVersion"] = version;
        }));
        Assert.True(r.IsValid, r.Failure?.Message);
        Assert.Equal(version, r.Report!.ClientVersion);
        Assert.Equal(version, r.Report.OsVersion);
        Assert.Equal(version, r.Report.BuildNumber);
        Assert.Equal(version, r.Report.EngineVersion);
    }

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.payload")]
    public void SensitiveLookingText_IsRedacted_InDescriptiveFields(string text)
    {
        var r = Validate(Report(edit: o => o["client"]!["deviceModel"] = text));
        Assert.True(r.IsValid);
        Assert.Equal("[redacted]", r.Report!.DeviceModel);
    }

    [Fact]
    public void EmailInDescriptiveField_RejectsTheReport_NeverStored()
    {
        // '@' is outside the allowed text alphabet, so the report is refused instead of being stored.
        var r = Validate(Report(edit: o => o["client"]!["version"] = "a@b.co"));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.InvalidField, r.Failure?.Code);
        r = Validate(Report(edit: o => o["client"]!["deviceModel"] = "user@example.com"));
        Assert.False(r.IsValid);
    }

    [Fact]
    public void FourPartClientVersion_PassesMinClientVersionGate_ByNumericComparison()
    {
        Assert.True(ClientDiagnosticsPolicyService.CompareVersions("1.0.3.156", "1.0.3.150") > 0);
        Assert.True(ClientDiagnosticsPolicyService.CompareVersions("1.0.3.9", "1.0.3.10") < 0);
        Assert.Equal(0, ClientDiagnosticsPolicyService.CompareVersions("1.0", "1.0.0.0"));
    }

    [Fact]
    public void Policy_FourPartVersion_RespectsMinClientVersion()
    {
        var o = Options(x => x.Platforms["Windows"] = new() { MinClientVersion = "1.0.3.150" });
        var svc = new ClientDiagnosticsPolicyService(Settings(o));
        Assert.True(svc.GetPolicy("windows", "1.0.3.156").DiagnosticsEnabled);
        Assert.False(svc.GetPolicy("windows", "1.0.3.149").DiagnosticsEnabled);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("refresh_token")]
    [InlineData("ovpnConfig")]
    [InlineData("Authorization")]
    [InlineData("ssid")]
    [InlineData("message")]
    public void SensitivePropertyNames_RejectWholeReport_AtAnyDepth(string name)
    {
        var top = Validate(Report(edit: o => o[name] = "x"));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.SensitiveField, top.Failure?.Code);

        var nested = Validate(Report(edit: o => o["network"] = new JObject { [name] = "x" }));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.SensitiveField, nested.Failure?.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_001)]
    public void SequenceNumber_OutOfRange_IsRejected(int n)
    {
        var r = Validate(Report(sequence: n));
        Assert.False(r.IsValid);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("has space in it")]
    [InlineData("ключ-на-русском-языке")]
    public void MalformedInstallationId_IsRejected(string id)
    {
        var r = Validate(Report(edit: o => o["installationId"] = id));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.InvalidField, r.Failure?.Code);
    }

    [Fact]
    public void ReportOlderThanRetention_IsTooOld_ButRejectedWithReportId()
    {
        var id = Guid.NewGuid();
        var r = Validate(Report(reportId: id, occurred: Now.AddDays(-45)));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.TooOld, r.Failure?.Code);
        Assert.Equal(id, r.Failure?.ReportId);
    }

    [Fact]
    public void NonObjectReport_IsRejected_WithoutThrowing()
    {
        foreach (var token in new JToken[] { new JArray(), new JValue("x"), JValue.CreateNull() })
            Assert.False(Validator().Validate(token, Options(), Now).IsValid);
    }

    [Fact]
    public void WrongTypedField_IsRejected_NotThrown()
    {
        var r = Validate(Report(edit: o => o["connection"] = new JObject { ["serverId"] = "not-a-number" }));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.InvalidField, r.Failure?.Code);
    }

    [Fact]
    public void TooManyAttempts_IsRejected()
    {
        var attempts = new JArray(Enumerable.Range(0, ClientDiagnosticLimits.MaxAttemptsPerReport + 1)
            .Select(_ => (JToken)new JObject { ["result"] = "Failed" }));
        var r = Validate(Report(edit: o => o["attempts"] = attempts));
        Assert.False(r.IsValid);
    }

    [Fact]
    public void AttemptWithoutResult_IsRejected()
    {
        var r = Validate(Report(edit: o => o["attempts"] = new JArray(new JObject { ["serverId"] = 3 })));
        Assert.False(r.IsValid);
    }

    [Fact]
    public void ServerIdZeroOrNegativeIsNotAccepted_AsNegative()
    {
        Assert.False(Validate(Report(edit: o => o["connection"] = new JObject { ["serverId"] = -5 })).IsValid);
    }

    [Fact]
    public void UnsupportedSchemaVersion_IsRejected()
    {
        var r = Validate(Report(edit: o => o["schemaVersion"] = 999));
        Assert.Equal(ClientDiagnosticWire.RejectCodes.UnsupportedSchemaVersion, r.Failure?.Code);
    }

    [Fact]
    public void RateLimiter_ZeroBudget_AlwaysRejects_AndRetryAfterIsPositive()
    {
        var limiter = new ClientDiagnosticsRateLimiter(new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        Assert.False(limiter.TryConsume("k", 0, 60, out var retry));
        Assert.InRange(retry, 1, 60);
    }

    [Fact]
    public void Policy_UnknownPlatform_FallsBackToGlobalDefaults()
    {
        var svc = new ClientDiagnosticsPolicyService(Settings(Options()));
        var p = svc.GetPolicy("amigaos", "9.9");
        Assert.True(p.DiagnosticsEnabled);
        Assert.False(p.AutomaticFailoverEnabled);
    }

    [Theory]
    [InlineData("1.0.18", "1.0.18", true)]
    [InlineData("1.0.19", "1.0.18", true)]
    [InlineData("1.0.17", "1.0.18", false)]
    [InlineData(null, "1.0.18", false)]
    [InlineData("", "1.0.18", false)]
    [InlineData("beta", "1.0.18", false)]
    [InlineData("[redacted]", "1.0.18", false)]
    [InlineData(null, null, true)]
    [InlineData("beta", "", true)]
    public void MeetsMinimum_MissingOrUnparseableVersionNeverMeetsAConfiguredMinimum(string? version, string? min, bool expected) =>
        Assert.Equal(expected, ClientDiagnosticsPolicyService.MeetsMinimum(version, min));

    [Fact]
    public void Policy_WithoutVersion_AndMinimumConfigured_IsDisabled_ConsistentWithIngest()
    {
        var o = Options(x => x.Platforms["Android"] = new() { MinClientVersion = "1.0.18" });
        var svc = new ClientDiagnosticsPolicyService(Settings(o));
        Assert.False(svc.GetPolicy("android", null).DiagnosticsEnabled);
        Assert.False(svc.GetPolicy("android", "garbage").DiagnosticsEnabled);
        Assert.True(svc.GetPolicy("android", "1.0.18").DiagnosticsEnabled);
        // No minimum for the platform: unaffected.
        Assert.True(svc.GetPolicy("windows", null).DiagnosticsEnabled);
    }

    [Fact]
    public void AnonymousRateLimitDefault_IsHighEnoughForSharedAddresses()
    {
        Assert.True(new DataGateMonitor.Configurations.ClientDiagnosticsOptions().AnonymousRateLimitRequests >= 300);
    }
}
