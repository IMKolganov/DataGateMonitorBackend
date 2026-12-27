using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.ClientDiagnostics;
using DataGateMonitor.Services.GeoLite.Interfaces;
using DataGateMonitor.SharedModels.DataGateMonitor.GeoLite.Dto;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

public class ClientDiagnosticsAttributionTests
{
    private sealed class FixedAsn(int? asn) : IClientDiagnosticsAsnLookup
    {
        public int? TryGetAsn(string? ipAddress) => asn;
    }

    private static GeoLiteClientNetworkAttributionResolver Resolver(string? country, int? asn, bool throws = false)
    {
        var geo = new Mock<IGeoLiteQueryService>();
        if (throws) geo.Setup(g => g.GetGeoInfoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db missing"));
        else geo.Setup(g => g.GetGeoInfoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(country is null ? null : new OpenVpnGeoInfo { Country = country });
        return new GeoLiteClientNetworkAttributionResolver(geo.Object, new FixedAsn(asn), NullLogger<GeoLiteClientNetworkAttributionResolver>.Instance);
    }

    [Fact]
    public async Task CountryAndAsn_AreBothReturned_WithLowConfidence()
    {
        var r = await Resolver("de", 64512).ResolveAsync("203.0.113.5", default);
        Assert.Equal("DE", r.CountryCode);
        Assert.Equal(64512, r.Asn);
        Assert.Equal(ClientNetworkAttribution.SourceUploadAddressGeoLite, r.Source);
        Assert.Equal(ClientNetworkAttribution.ConfidenceLow, r.Confidence);
    }

    [Fact]
    public async Task AsnWithoutCountry_AndCountryWithoutAsn_AreBothUseful()
    {
        Assert.Equal(64512, (await Resolver(null, 64512).ResolveAsync("203.0.113.5", default)).Asn);
        var onlyCountry = await Resolver("FR", null).ResolveAsync("203.0.113.5", default);
        Assert.Equal("FR", onlyCountry.CountryCode);
        Assert.Null(onlyCountry.Asn);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingAddress_IsNone(string? ip)
    {
        var r = await Resolver("DE", 1).ResolveAsync(ip, default);
        Assert.Equal(ClientNetworkAttribution.SourceNone, r.Source);
        Assert.Null(r.CountryCode);
    }

    [Fact]
    public async Task GeoFailure_IsNotAnError_AndAsnStillResolves()
    {
        var r = await Resolver(null, 777, throws: true).ResolveAsync("203.0.113.5", default);
        Assert.Null(r.CountryCode);
        Assert.Equal(777, r.Asn);
        Assert.Equal(ClientNetworkAttribution.SourceNone, (await Resolver(null, null, throws: true).ResolveAsync("203.0.113.5", default)).Source);
    }

    [Theory]
    [InlineData("D")]
    [InlineData("DEU")]
    [InlineData("1X")]
    public async Task MalformedCountry_IsIgnored(string country)
    {
        Assert.Null((await Resolver(country, null).ResolveAsync("203.0.113.5", default)).CountryCode);
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        var geo = new Mock<IGeoLiteQueryService>();
        geo.Setup(g => g.GetGeoInfoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
        var r = new GeoLiteClientNetworkAttributionResolver(geo.Object, new FixedAsn(null), NullLogger<GeoLiteClientNetworkAttributionResolver>.Instance);
        await Assert.ThrowsAsync<OperationCanceledException>(() => r.ResolveAsync("203.0.113.5", default));
    }

    // ---- the optional ASN database ----

    private static MaxMindClientDiagnosticsAsnLookup Lookup(string? path, FixedTime? time = null) =>
        new(Settings(Options(o => o.Network.AsnDatabasePath = path)), NullLogger<MaxMindClientDiagnosticsAsnLookup>.Instance, time ?? new FixedTime(Now));

    [Fact]
    public void NoDatabaseConfigured_MeansUnknown_NotAnError()
    {
        using var lookup = Lookup(null);
        Assert.Null(lookup.TryGetAsn("203.0.113.5"));
    }

    [Fact]
    public void MissingFile_MeansUnknown_NotAnError()
    {
        using var lookup = Lookup("/nonexistent/GeoLite2-ASN.mmdb");
        Assert.Null(lookup.TryGetAsn("203.0.113.5"));
        Assert.Null(lookup.TryGetAsn("203.0.113.5")); // second call inside the retry window
    }

    [Fact]
    public void CorruptFile_MeansUnknown_NotAnError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"not-an-mmdb-{Guid.NewGuid():N}.mmdb");
        File.WriteAllText(path, "this is not a MaxMind database");
        try
        {
            using var lookup = Lookup(path);
            Assert.Null(lookup.TryGetAsn("203.0.113.5"));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-ip")]
    public void UnparseableAddress_IsUnknown(string? ip)
    {
        using var lookup = Lookup("/nonexistent.mmdb");
        Assert.Null(lookup.TryGetAsn(ip));
    }

    [Fact]
    public void ChangingThePath_ReopensTheDatabase_AndRetriesAfterTheBackoff()
    {
        var time = new FixedTime(Now);
        var settings = new Mock<IClientDiagnosticsSettings>();
        var current = Options(o => o.Network.AsnDatabasePath = "/nonexistent-a.mmdb");
        settings.SetupGet(s => s.Current).Returns(() => current);
        using var lookup = new MaxMindClientDiagnosticsAsnLookup(settings.Object, NullLogger<MaxMindClientDiagnosticsAsnLookup>.Instance, time);

        Assert.Null(lookup.TryGetAsn("203.0.113.5"));
        current = Options(o => o.Network.AsnDatabasePath = "/nonexistent-b.mmdb");
        Assert.Null(lookup.TryGetAsn("203.0.113.5"));       // new path: attempted immediately
        time.Current = Now.AddMinutes(11);
        Assert.Null(lookup.TryGetAsn("203.0.113.5"));       // backoff elapsed: tried again, still unknown
    }

    // ---- ingest: upload delay, VPN and storage of the result ----

    private static async Task<ClientDiagnosticReport0> IngestOne(Newtonsoft.Json.Linq.JObject report, ClientDiagnosticsOptions options, int? asn = 64500)
    {
        var (conn, db) = await ClientDiagnosticsDb.CreateSqliteAsync();
        await using var _c = conn;
        await using var _d = db;
        var geo = new Mock<IClientNetworkAttributionResolver>();
        geo.Setup(g => g.ResolveAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientNetworkAttributionResult("DE", asn, ClientNetworkAttribution.SourceUploadAddressGeoLite, ClientNetworkAttribution.ConfidenceLow));
        var svc = new ClientDiagnosticsIngestService(db, Settings(options), Validator(), geo.Object, Mock.Of<IClientDiagnosticsMetrics>(), new FixedTime(Now),
            NullLogger<ClientDiagnosticsIngestService>.Instance);
        await svc.IngestAsync([report], new ClientDiagnosticsIngestContext(null, "203.0.113.5"), default);
        var row = await db.ClientDiagnosticReports.AsNoTracking().SingleAsync();
        return new ClientDiagnosticReport0(row.CountryCode, row.Asn, row.NetworkAttributionSource, row.NetworkAttributionConfidence);
    }

    private sealed record ClientDiagnosticReport0(string? Country, int? Asn, string? Source, string? Confidence);

    [Fact]
    public async Task FreshReport_IsAttributed_IncludingAsn()
    {
        var r = await IngestOne(Report(occurred: Now.AddMinutes(-1)), Options(o => o.Network.MaxAttributionDelayMinutes = 5));
        Assert.Equal(("DE", 64500, ClientNetworkAttribution.SourceUploadAddressGeoLite, "Low"), (r.Country, r.Asn, r.Source, r.Confidence));
    }

    [Fact]
    public async Task DelayedOfflineUpload_IsNotAttributed()
    {
        var r = await IngestOne(Report(occurred: Now.AddHours(-3)), Options(o => o.Network.MaxAttributionDelayMinutes = 5));
        Assert.Null(r.Country);
        Assert.Null(r.Asn);
        Assert.Equal(ClientNetworkAttribution.SourceSkippedDelayed, r.Source);
        Assert.Equal(ClientNetworkAttribution.ConfidenceNone, r.Confidence);
    }

    [Fact]
    public async Task UploadedThroughVpn_IsNotAttributed_EvenWhenFresh()
    {
        var r = await IngestOne(Report(occurred: Now.AddMinutes(-1), edit: o => o["network"] = new Newtonsoft.Json.Linq.JObject { ["uploadedThroughVpn"] = true }),
            Options(o => o.Network.MaxAttributionDelayMinutes = 5));
        Assert.Null(r.Asn);
        Assert.Equal(ClientNetworkAttribution.SourceSkippedVpn, r.Source);
    }

    [Fact]
    public async Task MissingAsn_StoresNullAsn_AndStillAttributesTheCountry()
    {
        var r = await IngestOne(Report(occurred: Now.AddMinutes(-1)), Options(o => o.Network.MaxAttributionDelayMinutes = 5), asn: null);
        Assert.Equal("DE", r.Country);
        Assert.Null(r.Asn);
    }

    [Fact]
    public void AttributionOptions_AreClamped()
    {
        Assert.Equal(1440, Options(o => o.Network.MaxAttributionDelayMinutes = 99_999).Network.MaxAttributionDelayMinutes);
        Assert.Equal(0, Options(o => o.Network.MaxAttributionDelayMinutes = -3).Network.MaxAttributionDelayMinutes);
    }
}
