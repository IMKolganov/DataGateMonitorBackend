using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using DataGateMonitor.Services.Api.Auth.Registers;
using Xunit;

namespace DataGateMonitor.Tests.Services.Api.Auth.Registers;

public class MicroserviceTokenServiceTests
{
    [Fact]
    public void GenerateToken_ReturnsNonEmptyJwt()
    {
        var config = CreateConfigWithFreshKeys();

        var sut = new MicroserviceTokenService(config);

        var token = sut.GenerateToken("subject", "purpose", "backend", "DataGateOpenVpnManager");

        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.True(sut.ValidateToken(token, out var principal));
        Assert.NotNull(principal);
    }

    [Fact]
    public void GetPublicKeyPem_ReturnsPemContent()
    {
        var config = CreateConfigWithFreshKeys();

        var sut = new MicroserviceTokenService(config);

        var pem = sut.GetPublicKeyPem();

        Assert.Contains("BEGIN", pem);
        Assert.Contains("KEY", pem);
    }

    /// <summary>The real keys are deployment secrets and are not in the repository.</summary>
    private static IConfiguration CreateConfigWithFreshKeys()
    {
        var directory = Directory.CreateTempSubdirectory("microservice-jwt-").FullName;
        using var rsa = RSA.Create(2048);
        var privatePath = Path.Combine(directory, "private.key");
        var publicPath = Path.Combine(directory, "public.key");
        File.WriteAllText(privatePath, rsa.ExportPkcs8PrivateKeyPem());
        File.WriteAllText(publicPath, rsa.ExportSubjectPublicKeyInfoPem());

        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MicroserviceJwt:PrivateKeyPath"] = privatePath,
                ["MicroserviceJwt:PublicKeyPath"] = publicPath,
            })
            .Build();
    }
}
