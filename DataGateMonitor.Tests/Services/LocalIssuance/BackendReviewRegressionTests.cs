using System.Text.Json;
using DataGateMonitor.DataBase.Contexts;
using DataGateMonitor.Services.LocalIssuance;
using DataGateMonitor.SharedModels.DataGateMonitor.LocalIssuance.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataGateMonitor.Tests.Services.LocalIssuance;

public sealed class BackendReviewRegressionTests
{
    [Fact]
    public async Task ReviewRegression_NonUniqueDatabaseError_MustNotAcknowledgeEvent()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(new FailAsyncWrites()).Options;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["DataBaseSettings:DefaultSchema"] = "review" }).Build();
        await using var db = new ApplicationDbContext(options, config);
        var server = LocalIssuanceDb.AddServer(db, 7);
        var evt = JsonSerializer.Deserialize<LocalIssuanceEventRequest>(FakeNode.EventBody(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var sut = new LocalIssuanceEventService(db, TimeProvider.System, NullLogger<LocalIssuanceEventService>.Instance);
        try
        {
            var result = await sut.ApplyAsync(server, evt, default);
            Assert.Fail($"Non-unique write failure was acknowledged as {result.Outcome}, id={result.IssuedOvpnFileId}; stored rows={db.IssuedOvpnFiles.Count()}.");
        }
        catch (DbUpdateException) { }
    }

    [Theory]
    [InlineData("9223372036854775807")]
    [InlineData("253402300800")]
    public void ReviewRegression_OutOfRangeTimestamp_MustReturnInvalidSignature(string timestamp)
    {
        using var node = new FakeNode();
        Assert.False(NodeRequestSignature.Verify(node.PublicKeyPem, timestamp, "", "POST",
            LocalIssuanceEventService.SignedPath, "{}"u8.ToArray(), DateTimeOffset.UtcNow, out _));
    }

    private sealed class FailAsyncWrites : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Simulated non-unique database write failure.");
    }
}
