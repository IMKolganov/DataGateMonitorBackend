using DataGateMonitor.Services.ClientApps;

namespace DataGateMonitor.Tests.Services.ClientApps;

public class DataGateClientVersionTests
{
    [Theory]
    [InlineData("3.11.7_datagate_android_1.0.17", "android", "1.0.17")]
    [InlineData("datagate_windows_1.0.26", "windows", "1.0.26")]
    [InlineData("DataGateMac_1.0.6", "mac", "1.0.6")]
    public void Parse_Reads_Platform_And_Version(string raw, string platform, string version)
    {
        var app = DataGateClientVersion.Parse(raw);

        Assert.NotNull(app);
        Assert.Equal(platform, app.Platform);
        Assert.Equal(Version.Parse(version), app.Version);
    }

    [Theory]
    [InlineData("3.12_git:master")]
    [InlineData("2.6.14")]
    [InlineData("net.openvpn.connect.android_3.7.1-10568")]
    [InlineData("")]
    public void Parse_Returns_Null_For_Other_Clients(string raw)
        => Assert.Null(DataGateClientVersion.Parse(raw));

    [Fact]
    public void FromPeerInfo_Takes_The_Higher_Of_Both_Fields()
    {
        var app = DataGateClientVersion.FromPeerInfo(
            "3.11.7_datagate_windows_1.0.16",
            "3.11.7_datagate_windows_1.0.14");

        Assert.Equal(new Version(1, 0, 16), app!.Version);
    }

    [Theory]
    [InlineData("1.0.16", "1.0.21", true)]
    [InlineData("1.0.17", "1.0.21", false)]
    [InlineData("1.0.21", "1.0.21", false)]
    [InlineData("1.0.9", "1.1.1", true)]
    public void IsFarBehind_Uses_Release_Lag(string current, string latest, bool expected)
    {
        var app = DataGateClientVersion.Parse("datagate_android_" + current)!;

        Assert.Equal(expected, app.IsFarBehind(Version.Parse(latest)));
    }
}
