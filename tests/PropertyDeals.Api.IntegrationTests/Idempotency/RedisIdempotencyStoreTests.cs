using Microsoft.Extensions.Logging.Abstractions;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Application.Idempotency;
using PropertyDeals.Infrastructure.Idempotency;
using StackExchange.Redis;

namespace PropertyDeals.Api.IntegrationTests.Idempotency;

[Collection(ApiCollection.Name)]
public sealed class RedisIdempotencyStoreTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Hash = "request-hash";
    private static readonly TimeSpan LockTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CompletedTtl = TimeSpan.FromHours(24);

    private ConnectionMultiplexer _redis = null!;

    public async Task InitializeAsync() => _redis = await ConnectionMultiplexer.ConnectAsync(factory.RedisConnectionString);

    public async Task DisposeAsync() => await _redis.DisposeAsync();

    private RedisIdempotencyStore NewStore(IConnectionMultiplexer? connection = null) =>
        new(connection ?? _redis, NullLogger<RedisIdempotencyStore>.Instance);

    private static string NewKey() => $"tests:idempotency:{Guid.NewGuid():N}";

    private static IdempotencyRecord Completed(string hash = Hash) =>
        new(hash, Completed: true, StatusCode: 201, Body: "{\"id\":5}", Location: "http://localhost/api/v1/deals/5");

    [Fact]
    public async Task TryStart_NewKey_StartsAndSavesAProcessingRecordWithTheLockTtl()
    {
        var key = NewKey();

        Assert.Null(await NewStore().TryStartAsync(key, Hash, LockTtl, CancellationToken.None));

        var ttl = await _redis.GetDatabase().KeyTimeToLiveAsync(key);
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, LockTtl - TimeSpan.FromSeconds(10), LockTtl);
    }

    [Fact]
    public async Task TryStart_KeyInProgress_ReturnsTheProcessingRecord()
    {
        var store = NewStore();
        var key = NewKey();
        await store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None);

        var existing = await store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None);

        Assert.NotNull(existing);
        Assert.False(existing.Completed);
        Assert.Equal(Hash, existing.RequestHash);
    }

    [Fact]
    public async Task TryStart_ParallelCallsWithOneKey_OnlyOneStarts()
    {
        var store = NewStore();
        var key = NewKey();

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None)));

        Assert.Single(results, r => r is null);
    }

    [Fact]
    public async Task Complete_ThenTryStart_ReturnsTheSavedResponseWithTheCompletedTtl()
    {
        var store = NewStore();
        var key = NewKey();
        await store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None);

        await store.CompleteAsync(key, Completed(), CompletedTtl, CancellationToken.None);

        Assert.Equal(Completed(), await store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None));
        var ttl = await _redis.GetDatabase().KeyTimeToLiveAsync(key);
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, CompletedTtl - TimeSpan.FromMinutes(1), CompletedTtl);
    }

    [Fact]
    public async Task Release_ThenTryStart_StartsAgain()
    {
        var store = NewStore();
        var key = NewKey();
        await store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None);

        await store.ReleaseAsync(key, CancellationToken.None);

        Assert.Null(await store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None));
    }

    [Fact]
    public async Task TryStart_RecordThatIsNotJson_FailsOpen()
    {
        var key = NewKey();
        await _redis.GetDatabase().StringSetAsync(key, "not json", LockTtl);

        Assert.Null(await NewStore().TryStartAsync(key, Hash, LockTtl, CancellationToken.None));
    }

    [Fact]
    public async Task UnreachableRedis_FailsOpen()
    {
        await using var unreachable = UnreachableRedis.Connect();
        var store = NewStore(unreachable);
        var key = NewKey();

        Assert.Null(await store.TryStartAsync(key, Hash, LockTtl, CancellationToken.None));
        await store.CompleteAsync(key, Completed(), CompletedTtl, CancellationToken.None);
        await store.ReleaseAsync(key, CancellationToken.None);
    }
}
