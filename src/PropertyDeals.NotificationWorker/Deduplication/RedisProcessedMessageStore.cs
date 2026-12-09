
using StackExchange.Redis;

namespace PropertyDeals.NotificationWorker.Deduplication;

public sealed class RedisProcessedMessageStore(IConnectionMultiplexer redis) : IProcessedMessageStore
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    public async Task<bool> IsProcessedAsync(string messageId) =>
        await redis.GetDatabase().KeyExistsAsync(Key(messageId));
    public async Task MarkProcessedAsync(string messageId) =>
        await redis.GetDatabase().StringSetAsync(Key(messageId), "done", KeepFor);

    private static string Key(string messageId) => $"notifications:deal-status-changed:{messageId}";
}
