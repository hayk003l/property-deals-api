using System.Text.Json;
using Microsoft.Extensions.Logging;
using PropertyDeals.Application.Caching;
using StackExchange.Redis;

namespace PropertyDeals.Infrastructure.Caching;

public sealed class RedisCache(IConnectionMultiplexer connection, ILogger<RedisCache> logger) : ICache
{
    private readonly IDatabase _db = connection.GetDatabase();

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) where T : class
    {
        try
        {
            var value = await _db.StringGetAsync(key);
            return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<T>(value.ToString(), JsonSerializerOptions.Web);
        }
        catch (Exception e) when (IsRedisFailure(e) || e is JsonException)
        {
            logger.LogWarning(e, "Cache read failed for key {CacheKey}.", key);
            return null;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan timeToLive, CancellationToken cancellationToken) where T : class
    {
        try
        {
            await _db.StringSetAsync(key, JsonSerializer.Serialize(value, JsonSerializerOptions.Web), timeToLive);
        }
        catch (Exception e) when (IsRedisFailure(e))
        {
            logger.LogWarning(e, "Cache write failed for key {CacheKey}.", key);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await _db.KeyDeleteAsync(key);
        }
        catch (Exception e) when (IsRedisFailure(e))
        {
            logger.LogWarning(e, "Cache remove failed for key {CacheKey}.", key);
        }
    }

    public async Task<long> GetVersionAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var value = await _db.StringGetAsync(key);
            return value.TryParse(out long version) ? version : 0;
        }
        catch (Exception e) when (IsRedisFailure(e))
        {
            logger.LogWarning(e, "Cache version read failed for key {CacheKey}.", key);
            return 0;
        }
    }

    public async Task IncrementVersionAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await _db.StringIncrementAsync(key);
        }
        catch (Exception e) when (IsRedisFailure(e))
        {
            logger.LogWarning(e, "Cache version increment failed for key {CacheKey}.", key);
        }
    }

    private static bool IsRedisFailure(Exception e) => e is RedisException or TimeoutException;
}
