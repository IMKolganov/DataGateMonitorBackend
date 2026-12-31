using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.DataBase.Repositories;
using DataGateMonitor.DataBase.Repositories.Queries;
using DataGateMonitor.DataBase.Services.Command;
using DataGateMonitor.DataBase.Services.Command.Interfaces;
using DataGateMonitor.DataBase.Services.Command.VpnServerClientTable;
using DataGateMonitor.DataBase.Services.Query;
using DataGateMonitor.DataBase.Services.Query.IssuedOvpnFileTable;
using DataGateMonitor.DataBase.Services.Query.QuotaPlanTable;
using DataGateMonitor.DataBase.Services.Query.UserTable;
using DataGateMonitor.DataBase.Services.Query.VpnServerOvpnFileConfigTable;
using DataGateMonitor.DataBase.Services.Query.VpnServerStatusLogTable;
using DataGateMonitor.DataBase.Services.Query.VpnServerTable;
using DataGateMonitor.DataBase.UnitOfWork;
using DataGateMonitor.Models;
using DataGateMonitor.Services.Api;
using DataGateMonitor.Services.Api.Interfaces;
using DataGateMonitor.Services.BackgroundServices;
using DataGateMonitor.Services.BackgroundServices.Interfaces;
using DataGateMonitor.Services.Cache;
using DataGateMonitor.Services.DataGateOpenVpnManager.Events;
using DataGateMonitor.Services.DataGateOpenVpnManager.Interfaces;
using DataGateMonitor.Services.DataGateOpenVpnManager.OpenVpnProxy;
using DataGateMonitor.Services.Helpers;
using DataGateMonitor.Services.OpenVpnManagementInterfaces.Interfaces;
using DataGateMonitor.Services.Others.Notifications.ServerOpenVpnApiClient;
using DataGateMonitor.Services.VpnManagerReleases;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace DataGateMonitor.Tests.Services.BackgroundServices;

/// <summary>
/// Real poll + real delete against a real (SQLite) database. Only the VPN node and side services are mocked.
/// </summary>
public class DeleteDuringPollRaceTests
{
    private const int ServerId = 9_999_100;

    [Fact]
    public async Task Delete_AfterPollFinished_LeavesNothingOnline()
    {
        await using var env = await Env.CreateAsync();

        await env.PollAsync();
        await env.DeleteAsync();

        await env.AssertNothingOnlineAsync();
    }

    [Fact]
    public async Task Delete_WhilePollIsRunning_LeavesNothingOnline()
    {
        await using var env = await Env.CreateAsync();
        // The node has already answered with its client list; the admin deletes before the poll writes it.
        env.WhenNodeAnswers = env.DeleteAsync;

        await env.PollAsync();

        await env.AssertNothingOnlineAsync();
    }

    [Fact]
    public async Task Disable_WhilePollIsRunning_LeavesNothingOnline()
    {
        await using var env = await Env.CreateAsync();
        env.WhenNodeAnswers = env.DisableAsync;

        await env.PollAsync();

        Assert.Equal((false, 0), await env.OnlineStateAsync());
    }

    [Fact]
    public async Task ClearDeletedServers_ClearsAlreadyStuckRows_AndKeepsLiveServers()
    {
        await using var env = await Env.CreateAsync();
        await env.PollAsync();
        await env.ClearDeletedServersAsync();
        Assert.Equal((true, 1), await env.OnlineStateAsync());

        // The state found in production: flagged deleted, still online with a connected session.
        await env.MarkDeletedOnlyAsync();
        await env.ClearDeletedServersAsync();

        await env.AssertNothingOnlineAsync();
    }

    private sealed class Env : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _provider;

        /// <summary>Runs on a separate DI scope, like an HTTP request next to the background poller.</summary>
        public Func<Task>? WhenNodeAnswers { get; set; }

        private Env(SqliteConnection connection, Func<Env, ServiceProvider> build)
        {
            _connection = connection;
            _provider = build(this);
        }

        public static async Task<Env> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var env = new Env(connection, e => e.BuildProvider());

            using var scope = env._provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.VpnServers.Add(new VpnServer { Id = ServerId, ServerName = "race", ApiUrl = "http://node" });
            await db.SaveChangesAsync();
            return env;
        }

        public async Task PollAsync()
        {
            VpnServer server;
            using (var scope = _provider.CreateScope())
                server = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                    .VpnServers.AsNoTracking().SingleAsync(x => x.Id == ServerId);

            var processor = new OpenVpnServerProcessor(NullLogger<OpenVpnServerProcessor>.Instance, _provider);
            await processor.ProcessServerAsync(server, CancellationToken.None);
        }

        public async Task DeleteAsync()
        {
            using var scope = _provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<VpnDataService>()
                .DeleteVpnServer(ServerId, CancellationToken.None);
        }

        public async Task DisableAsync()
        {
            using var scope = _provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().VpnServers
                .Where(x => x.Id == ServerId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsDisable, true));
        }

        public async Task MarkDeletedOnlyAsync()
        {
            using var scope = _provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().VpnServers
                .Where(x => x.Id == ServerId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsDeleted, true));
        }

        public async Task ClearDeletedServersAsync()
        {
            using var scope = _provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IVpnServerClientPresenceService>()
                .ClearDeletedServersAsync(CancellationToken.None);
        }

        public async Task<(bool IsOnline, int Connected)> OnlineStateAsync()
        {
            using var scope = _provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var server = await db.VpnServers.AsNoTracking().SingleAsync(x => x.Id == ServerId);
            var connected = await db.VpnServerClients.AsNoTracking()
                .CountAsync(x => x.VpnServerId == ServerId && x.IsConnected);
            return (server.IsOnline, connected);
        }

        public async Task AssertNothingOnlineAsync()
        {
            using var scope = _provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.True((await db.VpnServers.AsNoTracking().SingleAsync(x => x.Id == ServerId)).IsDeleted);
            Assert.Equal((false, 0), await OnlineStateAsync());
        }

        private ServiceProvider BuildProvider()
        {
            var services = new ServiceCollection();
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DataBaseSettings:DefaultSchema"] = "test_schema",
                })
                .Build();

            services.AddSingleton<IConfiguration>(configuration);
            services.AddLogging();
            services.AddDbContext<ApplicationDbContext>(o => o
                .UseSqlite(_connection)
                .ConfigureWarnings(b => b.Ignore(RelationalEventId.AmbientTransactionWarning)));
            services.AddScoped<IUnitOfWork>(sp =>
            {
                var db = sp.GetRequiredService<ApplicationDbContext>();
                return new UnitOfWork(db, Mock.Of<IDbContextFactory<ApplicationDbContext>>(),
                    new RepositoryFactory(db), new QueryFactory(db));
            });
            services.AddScoped(typeof(ICommandService<,>), typeof(EfCommandService<,>));
            services.AddScoped(typeof(IQueryService<,>), typeof(EfQueryService<,>));
            // No transaction around the poll: one SQLite connection cannot hold two writers. On Postgres the delete
            // commits on its own connection, and the poll's later writes are not blocked by it either.
            var transactions = new Mock<ITransactionRunner>();
            transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
                .Returns<Func<CancellationToken, Task>, CancellationToken>((f, ct) => f(ct));
            services.AddSingleton(transactions.Object);
            services.AddScoped<IVpnServerClientUpsertService, VpnServerClientUpsertService>();
            services.AddScoped<IVpnServerClientPresenceService, VpnServerClientPresenceService>();
            services.AddSingleton(Mock.Of<IConnectedClientsCounterStore>());

            var node = new Mock<IOpenVpnClientService>();
            node.Setup(c => c.GetClientsFromManagementAsync(It.IsAny<VpnServer>(), It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    if (WhenNodeAnswers is not null)
                        await WhenNodeAnswers();
                    return new OpenVpnManagementStatusResult
                    {
                        Clients =
                        [
                            new VpnServerClient
                            {
                                CommonName = "adg-test", RemoteIp = "198.51.100.10", LocalIp = "10.8.0.5",
                                Username = "UNDEF", ConnectedSince = DateTimeOffset.UtcNow.AddHours(-1),
                            },
                        ],
                    };
                });
            services.AddSingleton(node.Object);

            services.AddScoped<IVpnServerService>(sp =>
            {
                var real = ActivatorUtilities.CreateInstance<VpnServerService>(sp,
                    Mock.Of<IOpenVpnSummaryStatService>(), Mock.Of<IOpenVpnVersionService>(),
                    Mock.Of<IOpenVpnStateService>(), Mock.Of<IIssuedOvpnFileQueryService>(),
                    Mock.Of<IVpnServerStatusLogQueryService>(), Mock.Of<IVpnServerOvpnFileConfigQueryService>(),
                    Mock.Of<IVpnNodePublicIpLookup>(), Mock.Of<IVpnServerCoordinateBackfillService>(),
                    Mock.Of<IUserQueryService>());
                // Status log needs a live node; only the connected-clients step is under test.
                var facade = new Mock<IVpnServerService>();
                facade.Setup(s => s.SaveConnectedClientsAsync(It.IsAny<VpnServer>(), It.IsAny<CancellationToken>()))
                    .Returns<VpnServer, CancellationToken>(real.SaveConnectedClientsAsync);
                return facade.Object;
            });
            services.AddSingleton(Mock.Of<IVpnServerConflogService>());
            services.AddSingleton(Mock.Of<IVpnServerManagerVersionPersister>());

            services.AddScoped(sp =>
            {
                var db = sp.GetRequiredService<ApplicationDbContext>();
                var servers = new Mock<IVpnServerQueryService>();
                servers.Setup(q => q.GetById(ServerId, It.IsAny<CancellationToken>()))
                    .Returns(() => db.VpnServers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ServerId));
                return ActivatorUtilities.CreateInstance<VpnDataService>(sp,
                    Mock.Of<IQuotaPlanQueryService>(), servers.Object,
                    Mock.Of<IVpnServerOvpnFileConfigQueryService>(),
                    Mock.Of<IServerOpenVpnNotificationService>(), Mock.Of<IStatusCacheGenerationService>(),
                    Mock.Of<IMicroserviceInfoService>(), Mock.Of<IOpenVpnMicroserviceClientFactory>(),
                    Mock.Of<IOpenVpnEventClientFactory>(), Mock.Of<IVpnNodePublicIpLookup>(),
                    Mock.Of<IVpnServerCoordinateEnricher>(),
                    (ILogger<IVpnDataService>)NullLogger<IVpnDataService>.Instance);
            });

            return services.BuildServiceProvider();
        }

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
