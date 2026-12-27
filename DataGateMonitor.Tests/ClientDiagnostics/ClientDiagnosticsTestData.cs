using DataGateMonitor.Configurations;
using DataGateMonitor.Services.ClientDiagnostics;
using Microsoft.Extensions.Options;
using Moq;
using Newtonsoft.Json.Linq;

namespace DataGateMonitor.Tests.ClientDiagnostics;

internal static class ClientDiagnosticsTestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    public sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    public static ClientDiagnosticsOptions Options(Action<ClientDiagnosticsOptions>? configure = null)
    {
        // Tests deliver reports "later" than they occurred (fixed clock); attribution-delay behaviour has its own tests.
        var o = new ClientDiagnosticsOptions { Enabled = true, Network = { MaxAttributionDelayMinutes = 1440 } };
        configure?.Invoke(o);
        o.Normalize();
        return o;
    }

    public static IClientDiagnosticsSettings Settings(ClientDiagnosticsOptions o)
    {
        var m = new Mock<IClientDiagnosticsSettings>();
        m.SetupGet(s => s.Current).Returns(o);
        return m.Object;
    }

    /// <summary>Minimal valid report; every override is a JSON path edit.</summary>
    public static JObject Report(Guid? reportId = null, string eventType = "ConnectionEstablished",
        Guid? session = null, int? sequence = null, DateTimeOffset? occurred = null, Action<JObject>? edit = null)
    {
        var o = new JObject
        {
            ["schemaVersion"] = 1,
            ["reportId"] = (reportId ?? Guid.NewGuid()).ToString(),
            ["occurredAtUtc"] = (occurred ?? Now.AddMinutes(-1)).ToString("o"),
            ["eventType"] = eventType,
            ["client"] = new JObject { ["platform"] = "Android", ["version"] = "1.0.13" }
        };
        if (session is { } s) o["connectionSessionId"] = s.ToString();
        if (sequence is { } n) o["sequenceNumber"] = n;
        edit?.Invoke(o);
        return o;
    }

    public static ClientDiagnosticReportValidator Validator() => new();
}
