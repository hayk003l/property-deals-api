using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PropertyDeals.NotificationWorker.Deduplication;
using PropertyDeals.NotificationWorker.Messaging;

namespace PropertyDeals.NotificationWorker.Tests;

public sealed class DealStatusChangedConsumerTests(WorkerFixture fixture) : IClassFixture<WorkerFixture>, IAsyncLifetime
{
    private readonly RecordingNotificationSender _sender = new();
    private DealStatusChangedConsumer _consumer = null!;

    public async Task InitializeAsync()
    {
        _consumer = new DealStatusChangedConsumer(Options.Create(fixture.RabbitMqOptions),
            new RedisProcessedMessageStore(fixture.Redis),
            _sender,
            NullLogger<DealStatusChangedConsumer>.Instance);

        await _consumer.StartAsync(CancellationToken.None);
        await fixture.WaitForConsumersAsync(1);
        await fixture.PurgeAsync(NotificationTopology.DeadLetterQueue);
    }

    public async Task DisposeAsync()
    {
        await _consumer.StopAsync(CancellationToken.None);
        _consumer.Dispose();
        await fixture.WaitForConsumersAsync(0);
    }

    private Task WaitForDeadLetterAsync(uint count) =>
        WorkerFixture.WaitUntilAsync(async () => await fixture.MessageCountAsync(NotificationTopology.DeadLetterQueue) == count,
            $"{count} message(s) in the dead-letter queue");

    [Fact]
    public async Task Message_IsSentOnceAndAcknowledged()
    {
        var statusChanged = WorkerFixture.NewEvent();
        var messageId = statusChanged.EventId.ToString();

        await fixture.PublishAsync(statusChanged, messageId);

        await WorkerFixture.WaitUntilAsync(() => Task.FromResult(_sender.SentFor(statusChanged.DealId) == 1), "the notification");
        await WorkerFixture.WaitUntilAsync(async () => await fixture.MessageCountAsync(NotificationTopology.Queue) == 0, "an empty queue");
        var sent = Assert.Single(_sender.Sent);
        Assert.Equal(statusChanged, sent);
        Assert.True(await new RedisProcessedMessageStore(fixture.Redis).IsProcessedAsync(messageId));
    }

    [Fact]
    public async Task SameMessageIdTwice_SendsOneNotification()
    {
        var duplicate = WorkerFixture.NewEvent();
        var marker = WorkerFixture.NewEvent();

        await fixture.PublishAsync(duplicate, duplicate.EventId.ToString());
        await fixture.PublishAsync(duplicate, duplicate.EventId.ToString());
        await fixture.PublishAsync(marker, marker.EventId.ToString());

        await WorkerFixture.WaitUntilAsync(() => Task.FromResult(_sender.SentFor(marker.DealId) == 1), "the marker notification");
        Assert.Equal(1, _sender.SentFor(duplicate.DealId));
    }

    [Fact]
    public async Task UnreadableMessage_GoesStraightToTheDeadLetterQueue()
    {
        await fixture.PublishAsync(Encoding.UTF8.GetBytes("not json"), Guid.NewGuid().ToString());

        await WaitForDeadLetterAsync(1);
        Assert.Equal(0, _sender.Attempts);
    }

    [Fact]
    public async Task MessageWithoutId_GoesStraightToTheDeadLetterQueue()
    {
        await fixture.PublishAsync(WorkerFixture.NewEvent(), messageId: null);

        await WaitForDeadLetterAsync(1);
        Assert.Equal(0, _sender.Attempts);
    }

    [Fact]
    public async Task FailureOnce_IsRetriedAndSentOnce()
    {
        var statusChanged = WorkerFixture.NewEvent();
        _sender.FailNext(1);

        await fixture.PublishAsync(statusChanged, statusChanged.EventId.ToString());

        await WorkerFixture.WaitUntilAsync(() => Task.FromResult(_sender.SentFor(statusChanged.DealId) == 1), "the retried notification");
        Assert.Equal(2, _sender.Attempts);
        Assert.Equal(0u, await fixture.MessageCountAsync(NotificationTopology.DeadLetterQueue));
    }

    [Fact]
    public async Task FailingEveryTime_IsDeadLetteredAfterTheDeliveryLimit()
    {
        var statusChanged = WorkerFixture.NewEvent();
        _sender.FailNext(int.MaxValue);

        await fixture.PublishAsync(statusChanged, statusChanged.EventId.ToString());

        await WaitForDeadLetterAsync(1);
        Assert.Equal(NotificationTopology.DeliveryLimit + 1, _sender.Attempts);
        Assert.Empty(_sender.Sent);
    }
}
