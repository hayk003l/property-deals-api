using PropertyDeals.NotificationWorker.Deduplication;

namespace PropertyDeals.NotificationWorker.Tests;

public sealed class RedisProcessedMessageStoreTests(WorkerFixture fixture) : IClassFixture<WorkerFixture>
{
    [Fact]
    public async Task NewMessage_IsNotProcessed()
    {
        var store = new RedisProcessedMessageStore(fixture.Redis);

        Assert.False(await store.IsProcessedAsync(Guid.NewGuid().ToString()));
    }

    [Fact]
    public async Task MarkProcessed_RemembersTheMessageForSevenDays()
    {
        var store = new RedisProcessedMessageStore(fixture.Redis);
        var messageId = Guid.NewGuid().ToString();

        await store.MarkProcessedAsync(messageId);

        Assert.True(await store.IsProcessedAsync(messageId));
        var ttl = await fixture.Redis.GetDatabase().KeyTimeToLiveAsync($"notifications:deal-status-changed:{messageId}");
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(7));
    }
}
