using DataGateMonitor.Configurations;
using DataGateMonitor.Services.ClientDiagnostics;
using Microsoft.Extensions.Configuration;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

public class ClientDiagnosticsOptionsAndPolicyTests
{
    [Fact]
    public void Defaults_AreInert_AndFailoverIsOff()
    {
        var o = new ClientDiagnosticsOptions();
        Assert.False(o.Enabled);
        Assert.False(o.Policy.AutomaticFailoverEnabled);
        Assert.False(o.Policy.ManualSelectionFailoverEnabled);
        Assert.Empty(o.Normalize());
    }

    [Fact]
    public void InvalidValues_AreClamped_AndReported_NotThrown()
    {
        var o = new ClientDiagnosticsOptions
        {
            MaxBatchReports = 5000, MaxReportBytes = -1, RateLimitWindowSeconds = 0,
            Policy = { SameServerRetryCount = 99, SuccessfulSessionSampleRate = 7, RetryJitterPercent = -5, InitialRecoveryDelaySeconds = 500, MaxRecoveryDelaySeconds = 10 },
            Retention = { BatchSize = 1 },
            Availability = { UnavailableFailureRate = 0.01, DegradedFailureRate = 0.5 }
        };
        var changes = o.Normalize();
        Assert.NotEmpty(changes);
        Assert.Equal(50, o.MaxBatchReports);
        Assert.Equal(1024, o.MaxReportBytes);
        Assert.Equal(1, o.RateLimitWindowSeconds);
        Assert.Equal(10, o.Policy.SameServerRetryCount);
        Assert.Equal(1.0, o.Policy.SuccessfulSessionSampleRate);
        Assert.Equal(0, o.Policy.RetryJitterPercent);
        Assert.True(o.Policy.MaxRecoveryDelaySeconds >= o.Policy.InitialRecoveryDelaySeconds);
        Assert.Equal(10, o.Retention.BatchSize);
        Assert.True(o.Availability.UnavailableFailureRate >= o.Availability.DegradedFailureRate);
    }

    [Fact]
    public void Binds_FromEnvironmentStyleConfiguration()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ClientDiagnostics:Enabled"] = "true",
            ["ClientDiagnostics:Policy:AutomaticFailoverEnabled"] = "true",
            ["ClientDiagnostics:Platforms:android:MinClientVersion"] = "1.0.18",
            ["ClientDiagnostics:Retention:ReportRetentionDays"] = "14",
        }).Build();
        var o = cfg.GetSection("ClientDiagnostics").Get<ClientDiagnosticsOptions>()!;
        Assert.True(o.Enabled);
        Assert.True(o.Policy.AutomaticFailoverEnabled);
        Assert.Equal("1.0.18", o.Platforms["android"].MinClientVersion);
        Assert.Equal(14, o.Retention.ReportRetentionDays);
    }

    [Fact]
    public void Policy_Defaults_MatchSpec()
    {
        var p = new ClientDiagnosticsPolicyService(Settings(Options())).GetPolicy(null, null);
        Assert.True(p.DiagnosticsEnabled);
        Assert.False(p.AutomaticFailoverEnabled);
        Assert.False(p.ManualSelectionFailoverEnabled);
        Assert.Equal(2, p.SameServerRetryCount);
        Assert.Equal(5000, p.TransportTimeoutMs);
        Assert.Equal(15000, p.VpnHandshakeTimeoutMs);
        Assert.Equal(3, p.MaxAlternativeServers);
        Assert.Equal(600, p.ServerCooldownSeconds);
        Assert.Equal(60, p.MaxRecoveryDurationSeconds);
        Assert.Equal(120, p.InitialRecoveryDelaySeconds);
        Assert.Equal(900, p.MaxRecoveryDelaySeconds);
        Assert.Equal(20, p.RetryJitterPercent);
        Assert.Equal(3600, p.PolicyCacheSeconds);
        Assert.Equal(1.0, p.SuccessfulSessionSampleRate);
        Assert.Equal(1, p.SchemaVersion);
    }

    [Fact]
    public void Policy_WhenDiagnosticsDisabled_DisablesEverythingIncludingFailover()
    {
        var o = Options(x => { x.Enabled = false; x.Policy.AutomaticFailoverEnabled = true; x.Policy.ManualSelectionFailoverEnabled = true; });
        var p = new ClientDiagnosticsPolicyService(Settings(o)).GetPolicy("android", "1.0.20");
        Assert.False(p.DiagnosticsEnabled);
        Assert.False(p.ConnectionReportsEnabled);
        Assert.False(p.FailureReportsEnabled);
        Assert.False(p.AutomaticFailoverEnabled);
        Assert.False(p.ManualSelectionFailoverEnabled);
    }

    [Fact]
    public void Policy_FailoverCanBeEnabled_AndPerPlatformRollout_Applies()
    {
        var o = Options(x =>
        {
            x.Policy.AutomaticFailoverEnabled = true;
            x.Platforms["Android"] = new() { MinClientVersion = "1.0.18" };
            x.Platforms["Windows"] = new() { AutomaticFailoverEnabled = false };
            x.Platforms["iOS"] = new() { Enabled = false };
        });
        var svc = new ClientDiagnosticsPolicyService(Settings(o));

        Assert.True(svc.GetPolicy("android", "1.0.18").AutomaticFailoverEnabled);
        Assert.True(svc.GetPolicy("android", "1.0.100").AutomaticFailoverEnabled);   // numeric, not lexicographic
        var old = svc.GetPolicy("android", "1.0.9");
        Assert.False(old.DiagnosticsEnabled);                                         // below minimum version
        Assert.False(old.AutomaticFailoverEnabled);
        Assert.False(svc.GetPolicy("windows", "2.0.0").AutomaticFailoverEnabled);
        Assert.False(svc.GetPolicy("ios", "9.9.9").DiagnosticsEnabled);
        Assert.True(svc.GetPolicy("linux", "1.0.0").AutomaticFailoverEnabled);        // no override: global
    }

    [Fact]
    public void Policy_MacClientName_MapsToMacOsPlatform()
    {
        var o = Options(x => x.Platforms["macOS"] = new() { Enabled = false });
        Assert.False(new ClientDiagnosticsPolicyService(Settings(o)).GetPolicy("mac", "1.0").DiagnosticsEnabled);
    }

    [Theory]
    [InlineData("1.0.13", "1.0.9", 1)]
    [InlineData("1.0.13 (123)", "1.0.13", 0)]
    [InlineData("1.0", "1.0.0", 0)]
    [InlineData("1.0.8", "1.1", -1)]
    public void CompareVersions_IsNumeric(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(ClientDiagnosticsPolicyService.CompareVersions(a, b)));
}
