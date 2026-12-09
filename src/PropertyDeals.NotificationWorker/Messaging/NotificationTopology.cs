namespace PropertyDeals.NotificationWorker.Messaging;

public static class NotificationTopology
{
    public const string Queue = "notifications.deal-status-changed";
    public const string DeadLetterExchange = "property-deals.dead-letter";
    public const string DeadLetterQueue = "notifications.deal-status-changed.dead-letter";
    public const int DeliveryLimit = 5;
    public const int Prefetch = 10;
}
