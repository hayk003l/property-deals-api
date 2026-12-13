using PropertyDeals.Contracts.Deals;

namespace PropertyDeals.NotificationWorker.Notifications;

public sealed class LoggingNotificationSender(ILogger<LoggingNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(DealStatusChangedIntegrationEvent statusChanged, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Notification: deal {DealId} changed from {OldStatus} to {NewStatus} by user {ChangedBy}.",
            statusChanged.DealId, statusChanged.OldStatus, statusChanged.NewStatus, statusChanged.ChangedBy);

        return Task.CompletedTask;
    }
}

