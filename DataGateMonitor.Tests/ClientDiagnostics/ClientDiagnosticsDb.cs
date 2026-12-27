using DataGateMonitor.Configurations;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.ClientDiagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using static DataGateMonitor.Tests.ClientDiagnostics.ClientDiagnosticsTestData;

namespace DataGateMonitor.Tests.ClientDiagnostics;

internal static class ClientDiagnosticsDb
{
    public const string Schema = "xgb_dashopnvpn";
    public const string AdminEnv = "DATAGATE_TEST_PG_ADMIN_CONNECTION";
    public const string PreviousMigration = "20261223215525_AddXrayNodeConfigToVpnServer";
    public const string ThisMigration = "20261227142410_AddClientDiagnostics";

    public static IConfiguration Config() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["DataBaseSettings:DefaultSchema"] = Schema }).Build();

    public static async Task<(SqliteConnection Conn, ApplicationDbContext Db)> CreateSqliteAsync()
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn)
            .ConfigureWarnings(b => b.Ignore(RelationalEventId.AmbientTransactionWarning)).Options;
        var db = new ApplicationDbContext(options, Config());
        await db.Database.EnsureCreatedAsync();
        return (conn, db);
    }

    public static ApplicationDbContext NewPgContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connectionString)
            .ConfigureWarnings(b => b.Ignore(RelationalEventId.PendingModelChangesWarning)).Options;
        return new ApplicationDbContext(options, Config());
    }

    public static ClientDiagnosticsIngestService Ingest(ApplicationDbContext db, ClientDiagnosticsOptions? options = null,
        FixedTime? time = null, string country = "DE")
    {
        var geo = new Mock<IClientNetworkAttributionResolver>();
        geo.Setup(g => g.ResolveAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClientNetworkAttributionResult(country, null, ClientNetworkAttribution.SourceUploadAddressGeoLite, ClientNetworkAttribution.ConfidenceLow));
        return new ClientDiagnosticsIngestService(db, Settings(options ?? Options()), Validator(), geo.Object,
            Mock.Of<IClientDiagnosticsMetrics>(), time ?? new FixedTime(Now), NullLogger<ClientDiagnosticsIngestService>.Instance);
    }
}

/// <summary>
/// Disposable PostgreSQL database per test class. Requires DATAGATE_TEST_PG_ADMIN_CONNECTION pointing at a throwaway server
/// (database=postgres). The schema is built by running the real AddClientDiagnostics migration (Up) on an empty database.
/// </summary>
public sealed class PgDatabaseFixture : IAsyncLifetime
{
    private string? _admin;
    public string? ConnectionString { get; private set; }
    public string? DatabaseName { get; private set; }
    public bool Available => ConnectionString is not null;

    public async Task InitializeAsync()
    {
        _admin = Environment.GetEnvironmentVariable(ClientDiagnosticsDb.AdminEnv);
        if (string.IsNullOrWhiteSpace(_admin)) return;

        DatabaseName = "cd_test_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(_admin))
        {
            await admin.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{DatabaseName}\"", admin);
            await cmd.ExecuteNonQueryAsync();
        }

        ConnectionString = new NpgsqlConnectionStringBuilder(_admin) { Database = DatabaseName, Pooling = false }.ConnectionString;
        await using var db = ClientDiagnosticsDb.NewPgContext(ConnectionString);
        await db.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS \"{ClientDiagnosticsDb.Schema}\"");
        // Stand-in for the existing VpnServers table (only the columns analytics reads). Never created by the migration.
        await db.Database.ExecuteSqlRawAsync($"CREATE TABLE \"{ClientDiagnosticsDb.Schema}\".\"VpnServers\" (\"Id\" int primary key, \"ServerName\" text not null, \"IsOnline\" boolean not null, \"IsAvailableByExternalProbe\" boolean not null, \"IsAvailabilityCheckEnabled\" boolean not null, \"IsDeleted\" boolean not null, \"ExternalProbeCheckedAtUtc\" timestamptz null)");
        var up = db.GetService<IMigrator>().GenerateScript(ClientDiagnosticsDb.PreviousMigration, ClientDiagnosticsDb.ThisMigration,
            MigrationsSqlGenerationOptions.NoTransactions);
        await RunScriptAsync(db, up);
    }

    internal static async Task RunScriptAsync(Microsoft.EntityFrameworkCore.DbContext db, string script)
    {
        // The generated script also touches the history table; keep only the DDL of the tables/indexes.
        var statements = script.Split(";\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0 && !s.Contains("__EFMigrationsHistory", StringComparison.Ordinal));
        foreach (var statement in statements)
            await db.Database.ExecuteSqlRawAsync(statement.Replace("{", "{{").Replace("}", "}}"));
    }

    public async Task DisposeAsync()
    {
        if (_admin is null || DatabaseName is null) return;
        await using var admin = new NpgsqlConnection(_admin);
        await admin.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)", admin);
        await cmd.ExecuteNonQueryAsync();
    }
}
