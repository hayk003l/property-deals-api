using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Infrastructure.Caching;
using StackExchange.Redis;

namespace PropertyDeals.Api.IntegrationTests.Caching;

[Collection(ApiCollection.Name)]
public sealed class RedisCacheTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly TimeSpan TimeToLive = TimeSpan.FromMinutes(3);

    private ConnectionMultiplexer _redis = null!;

    public async Task InitializeAsync() => _redis = await ConnectionMultiplexer.ConnectAsync(factory.RedisConnectionString);

    public async Task DisposeAsync() => await _redis.DisposeAsync();

    private RedisCache NewCache(IConnectionMultiplexer? connection = null) =>
        new(connection ?? _redis, NullLogger<RedisCache>.Instance);

    private static string NewKey() => $"tests:cache:{Guid.NewGuid():N}";

    private sealed record Sample(int Id, string Name);

    [Fact]
    public async Task Set_ThenGet_ReturnsTheValueAndAppliesTheTimeToLive()
    {
        var cache = NewCache();
        var key = NewKey();

        await cache.SetAsync(key, new Sample(7, "Oslo"), TimeToLive, CancellationToken.None);

        Assert.Equal(new Sample(7, "Oslo"), await cache.GetAsync<Sample>(key, CancellationToken.None));
        var ttl = await _redis.GetDatabase().KeyTimeToLiveAsync(key);
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, TimeToLive - TimeSpan.FromSeconds(10), TimeToLive);
    }

    [Fact]
    public async Task Get_MissingKey_ReturnsNull()
    {
        Assert.Null(await NewCache().GetAsync<Sample>(NewKey(), CancellationToken.None));
    }

    [Fact]
    public async Task Get_ValueThatIsNotJson_ReturnsNull()
    {
        var key = NewKey();
        await _redis.GetDatabase().StringSetAsync(key, "not json", TimeToLive);

        Assert.Null(await NewCache().GetAsync<Sample>(key, CancellationToken.None));
    }

    [Fact]
    public async Task Remove_DeletesTheValue()
    {
        var cache = NewCache();
        var key = NewKey();
        await cache.SetAsync(key, new Sample(1, "Bergen"), TimeToLive, CancellationToken.None);

        await cache.RemoveAsync(key, CancellationToken.None);

        Assert.Null(await cache.GetAsync<Sample>(key, CancellationToken.None));
    }

    [Fact]
    public async Task Version_StartsAtZeroAndIncrementsByOne()
    {
        var cache = NewCache();
        var key = NewKey();

        Assert.Equal(0, await cache.GetVersionAsync(key, CancellationToken.None));

        await cache.IncrementVersionAsync(key, CancellationToken.None);
        await cache.IncrementVersionAsync(key, CancellationToken.None);

        Assert.Equal(2, await cache.GetVersionAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task UnreachableRedis_FailsOpenQuickly()
    {
        await using var unreachable = UnreachableRedis.Connect();
        var cache = NewCache(unreachable);
        var key = NewKey();
        var stopwatch = Stopwatch.StartNew();

        Assert.Null(await cache.GetAsync<Sample>(key, CancellationToken.None));
        await cache.SetAsync(key, new Sample(1, "Oslo"), TimeToLive, CancellationToken.None);
        await cache.RemoveAsync(key, CancellationToken.None);
        Assert.Equal(0, await cache.GetVersionAsync(key, CancellationToken.None));
        await cache.IncrementVersionAsync(key, CancellationToken.None);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"Took {stopwatch.Elapsed}.");
    }
}
