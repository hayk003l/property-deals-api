using System.Collections.Concurrent;
using PropertyDeals.Contracts.Deals;
using PropertyDeals.NotificationWorker.Notifications;

namespace PropertyDeals.NotificationWorker.Tests;

public sealed class RecordingNotificationSender : INotificationSender
{
    private readonly ConcurrentQueue<DealStatusChangedIntegrationEvent> _sent = new();
    private int _failuresLeft;
    private int _attempts;

    public int Attempts => Volatile.Read(ref _attempts);

    public IReadOnlyCollection<DealStatusChangedIntegrationEvent> Sent => _sent;

    public void FailNext(int times) => Volatile.Write(ref _failuresLeft, times);

    public int SentFor(int dealId) => _sent.Count(e => e.DealId == dealId);

    public Task SendAsync(DealStatusChangedIntegrationEvent statusChanged, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _attempts);

        if (Interlocked.Decrement(ref _failuresLeft) >= 0)
        {
            throw new InvalidOperationException("Simulated notification failure.");
        }

        _sent.Enqueue(statusChanged);
        return Task.CompletedTask;
    }
}
