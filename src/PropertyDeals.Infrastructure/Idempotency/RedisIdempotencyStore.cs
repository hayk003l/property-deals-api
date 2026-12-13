using System.Text.Json;
using Microsoft.Extensions.Logging;
using PropertyDeals.Application.Idempotency;
using StackExchange.Redis;

namespace PropertyDeals.Infrastructure.Idempotency;

public sealed class RedisIdempotencyStore(IConnectionMultiplexer connection, ILogger<RedisIdempotencyStore> logger) : IIdempotencyStore
{
    private readonly IDatabase _db = connection.GetDatabase();

    public async Task<IdempotencyRecord?> TryStartAsync(string key, string requestHash, TimeSpan lockTtl, CancellationToken cancellationToken)
    {
        var processing = new IdempotencyRecord(requestHash, Completed: false, StatusCode: 0, Body: null, Location: null);

        try
        {
            var acquired = await _db.StringSetAsync(key, JsonSerializer.Serialize(processing, JsonSerializerOptions.Web), lockTtl, When.NotExists);

            if (acquired)
            {
                return null;
            }

            var existing = await _db.StringGetAsync(key);
            return existing.IsNullOrEmpty
                ? processing
                : JsonSerializer.Deserialize<IdempotencyRecord>(existing.ToString(), JsonSerializerOptions.Web);
        }
        catch (Exception e) when (IsRedisFailure(e) || e is JsonException)
        {
            logger.LogWarning(e, "Idempotency check failed for key {IdempotencyKey}; continuing without idempotency.", key);
            return null;
        }
    }

    public async Task CompleteAsync(string key, IdempotencyRecord record, TimeSpan ttl, CancellationToken cancellationToken)
    {
        try
        {
            await _db.StringSetAsync(key, JsonSerializer.Serialize(record, JsonSerializerOptions.Web), ttl);
        }
        catch (Exception e) when (IsRedisFailure(e))
        {
            logger.LogWarning(e, "Idempotency completion failed for key {IdempotencyKey}.", key);
        }
    }

    public async Task ReleaseAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await _db.KeyDeleteAsync(key);
        }
        catch (Exception e) when (IsRedisFailure(e))
        {
            logger.LogWarning(e, "Idempotency release failed for key {IdempotencyKey}.", key);
        }
    }

    private static bool IsRedisFailure(Exception e) => e is RedisException or TimeoutException;
}
