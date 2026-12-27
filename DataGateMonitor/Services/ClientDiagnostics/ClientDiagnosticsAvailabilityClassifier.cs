using DataGateMonitor.Configurations;
using DataGateMonitor.SharedModels.ClientDiagnostics;
using A = DataGateMonitor.SharedModels.ClientDiagnostics.ClientDiagnosticWire.AvailabilityCategories;

namespace DataGateMonitor.Services.ClientDiagnostics;

/// <summary>Everything the classifier looks at. Installation counts only include reports that carry an InstallationId, so anonymous reports can never satisfy a threshold.</summary>
public sealed class ServerAvailabilityEvidence
{
    public long Attempts { get; set; }
    public long Succeeded { get; set; }
    public long Failed { get; set; }
    public long Installations { get; set; }
    public long FailedInstallations { get; set; }
    public long SucceededInstallations { get; set; }
    /// <summary>Share (0..1) of failures with a known ASN that come from the single most common ASN. null = no ASN data.</summary>
    public double? TopFailureAsnShare { get; set; }
    public long FailuresWithAsn { get; set; }
    public double? TopFailureCountryShare { get; set; }
    public long FailuresWithCountry { get; set; }
    /// <summary>Server-side monitoring state during the analysed range (history), null = unknown. Never the current state of a past range.</summary>
    public bool? ServerReportsOnline { get; set; }
    /// <summary>RF probe result during the analysed range (history), null = unknown/disabled/stale.</summary>
    public bool? RfProbeReportsAvailable { get; set; }
    public string HistorySource { get; set; } = ClientDiagnosticsServerHistory.SourceNone;
    public long FailoverAwaySucceeded { get; set; }
}

/// <summary>Pure, configurable, observational. It never changes any server state.</summary>
public static class ClientDiagnosticsAvailabilityClassifier
{
    public static ClientDiagnosticAvailabilityDto Classify(ServerAvailabilityEvidence e, ClientDiagnosticsAvailabilityOptions t)
    {
        var dto = new ClientDiagnosticAvailabilityDto
        {
            ServerReportsOnline = e.ServerReportsOnline,
            RfProbeReportsAvailable = e.RfProbeReportsAvailable,
            Confidence = "Low"
        };
        var completed = e.Succeeded + e.Failed;
        dto.Evidence.Add($"attempts={e.Attempts} succeeded={e.Succeeded} failed={e.Failed} installations={e.Installations} failedInstallations={e.FailedInstallations}");
        dto.Evidence.Add($"monitoringHistory={e.HistorySource}");
        if (e.ServerReportsOnline is bool online) dto.Evidence.Add($"serverMonitoring.isOnline={online} (during the range)");
        if (e.RfProbeReportsAvailable is bool rf) dto.Evidence.Add($"rfProbe.available={rf} (during the range)");

        if (e.Attempts == 0 || completed == 0)
        {
            dto.Category = A.Unknown;
            dto.Uncertainty = "No connection attempts were reported for this server in the window.";
            return dto;
        }

        if (completed < t.MinAttempts || e.Installations < t.MinInstallations)
        {
            dto.Category = A.InsufficientData;
            dto.Uncertainty = $"Need at least {t.MinAttempts} attempts from {t.MinInstallations} installations; have {completed} and {e.Installations}. Anonymous reports are not counted as installations.";
            return dto;
        }

        var rate = (double)e.Failed / completed;
        dto.Evidence.Add($"failureRate={rate:0.000}");

        if (rate < t.DegradedFailureRate)
        {
            dto.Category = A.Healthy;
            dto.Uncertainty = "Based on instrumented clients only; uninstrumented clients are not represented.";
            return dto;
        }

        if (rate < t.UnavailableFailureRate || e.FailedInstallations < t.MinInstallations)
        {
            dto.Category = A.Degraded;
            dto.Uncertainty = e.FailedInstallations < t.MinInstallations && rate >= t.UnavailableFailureRate
                ? $"High failure rate, but only {e.FailedInstallations} installations failed (need {t.MinInstallations}): not enough independent evidence to call it unavailable."
                : "Elevated failure rate; cause unknown.";
            return dto;
        }

        var contrast = e.SucceededInstallations >= t.MinContrastingInstallations;
        var strong = e.FailedInstallations >= t.MinInstallations * 3;

        if (e.ServerReportsOnline == false)
        {
            dto.Category = A.PossibleServerFailure;
            dto.Confidence = strong ? "Medium" : "Low";
            dto.Uncertainty = "Client reports and server-side monitoring agree the server is down; the cause (host, provider, process) is not known.";
        }
        else if (e.RfProbeReportsAvailable == false)
        {
            dto.Category = A.PossibleRegionalRestriction;
            dto.Confidence = strong ? "Medium" : "Low";
            dto.Evidence.Add("Server is online but the RF probe cannot reach it.");
            dto.Uncertainty = "Corroborated by the RF probe only; probe location is not the same as client locations.";
        }
        else if (t.ProviderRestrictionEnabled && contrast && e.FailuresWithAsn >= t.MinInstallations && e.TopFailureAsnShare >= t.ConcentrationShare)
        {
            dto.Category = A.PossibleProviderRestriction;
            dto.Confidence = "Low";
            dto.Evidence.Add($"topFailureAsnShare={e.TopFailureAsnShare:0.00} of {e.FailuresWithAsn} failures with a known ASN");
            dto.Uncertainty = "Failures concentrate in one ASN while other installations connect; ASN comes from the upload address and may be a VPN exit.";
        }
        else if (contrast && e.FailuresWithCountry >= t.MinInstallations && e.TopFailureCountryShare >= t.ConcentrationShare)
        {
            dto.Category = A.PossibleRegionalRestriction;
            dto.Confidence = "Low";
            dto.Evidence.Add($"topFailureCountryShare={e.TopFailureCountryShare:0.00} of {e.FailuresWithCountry} failures with a known country");
            dto.Uncertainty = "Failures concentrate in one country while other installations connect; country comes from the upload address and may be a VPN exit.";
        }
        else
        {
            dto.Category = A.PossiblyUnavailable;
            dto.Confidence = strong ? "Medium" : "Low";
            dto.Uncertainty = "Widespread failures across networks without a server-side or regional explanation.";
        }

        return dto;
    }
}
