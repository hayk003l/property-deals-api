using PropertyDeals.Contracts.Deals;

namespace PropertyDeals.NotificationWorker.Notifications;

public interface INotificationSender
{
    Task SendAsync(DealStatusChangedIntegrationEvent statusChanged, CancellationToken cancellationToken);
}
