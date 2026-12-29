using DataGateMonitor.Configurations;
using DataGateMonitor.Services.ClientDiagnostics;
using A = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.AvailabilityCategories;

namespace DataGateMonitor.Tests.ClientDiagnostics;

public class ClientDiagnosticsAvailabilityClassifierTests
{
    private static readonly ClientDiagnosticsAvailabilityOptions T = new();

    private static ServerAvailabilityEvidence Ev(long ok, long fail, long installs, long failInstalls, long okInstalls = 10) =>
        new() { Attempts = ok + fail, Succeeded = ok, Failed = fail, Installations = installs, FailedInstallations = failInstalls, SucceededInstallations = okInstalls };

    [Fact] public void NoAttempts_IsUnknown() =>
        Assert.Equal(A.Unknown, ClientDiagnosticsAvailabilityClassifier.Classify(new(), T).Category);

    [Fact] public void SingleInstallation_NeverBlocks_EvenWithManyFailures() =>
        Assert.Equal(A.InsufficientData, ClientDiagnosticsAvailabilityClassifier.Classify(Ev(0, 500, installs: 1, failInstalls: 1), T).Category);

    [Fact] public void SingleAttempt_IsInsufficient() =>
        Assert.Equal(A.InsufficientData, ClientDiagnosticsAvailabilityClassifier.Classify(Ev(0, 1, 1, 1), T).Category);

    [Fact] public void LowFailureRate_IsHealthy() =>
        Assert.Equal(A.Healthy, ClientDiagnosticsAvailabilityClassifier.Classify(Ev(95, 5, 20, 3), T).Category);

    [Fact] public void MidFailureRate_IsDegraded() =>
        Assert.Equal(A.Degraded, ClientDiagnosticsAvailabilityClassifier.Classify(Ev(60, 40, 20, 10), T).Category);

    [Fact]
    public void HighFailureRate_FromFewInstallations_StaysDegraded()
    {
        var r = ClientDiagnosticsAvailabilityClassifier.Classify(Ev(2, 98, installs: 6, failInstalls: 4), T);
        Assert.Equal(A.Degraded, r.Category);
        Assert.Contains("independent", r.Uncertainty);
    }

    [Fact]
    public void ServerOffline_AndWidespreadFailures_IsPossibleServerFailure()
    {
        var e = Ev(2, 98, 30, 25);
        e.ServerReportsOnline = false;
        Assert.Equal(A.PossibleServerFailure, ClientDiagnosticsAvailabilityClassifier.Classify(e, T).Category);
    }

    [Fact]
    public void OnlineServer_ButRfProbeFails_IsRegionalRestriction()
    {
        var e = Ev(2, 98, 30, 25);
        e.ServerReportsOnline = true; e.RfProbeReportsAvailable = false;
        Assert.Equal(A.PossibleRegionalRestriction, ClientDiagnosticsAvailabilityClassifier.Classify(e, T).Category);
    }

    [Fact]
    public void FailuresConcentratedInOneAsn_WithContrast_IsProviderRestriction()
    {
        var e = Ev(20, 80, 30, 20, okInstalls: 8);
        e.ServerReportsOnline = true; e.RfProbeReportsAvailable = true;
        e.FailuresWithAsn = 70; e.TopFailureAsnShare = 0.9;
        var enabled = new ClientDiagnosticsAvailabilityOptions { ProviderRestrictionEnabled = true };
        var r = ClientDiagnosticsAvailabilityClassifier.Classify(e, enabled);
        Assert.Equal(A.PossibleProviderRestriction, r.Category);
        Assert.Equal("Low", r.Confidence);

        // Disabled by default: the same evidence is never turned into a provider claim.
        Assert.NotEqual(A.PossibleProviderRestriction, ClientDiagnosticsAvailabilityClassifier.Classify(e, T).Category);
    }

    [Fact]
    public void ConcentratedFailures_WithoutContrastingSuccesses_IsNotAttributed()
    {
        var e = Ev(0, 100, 30, 30, okInstalls: 0);
        e.ServerReportsOnline = true; e.FailuresWithAsn = 100; e.TopFailureAsnShare = 1.0;
        Assert.Equal(A.PossiblyUnavailable, ClientDiagnosticsAvailabilityClassifier.Classify(e, T).Category);
    }

    [Fact]
    public void Confidence_IsNeverHigh()
    {
        var e = Ev(0, 10_000, 5_000, 5_000);
        e.ServerReportsOnline = false;
        Assert.NotEqual("High", ClientDiagnosticsAvailabilityClassifier.Classify(e, T).Confidence);
    }
}
