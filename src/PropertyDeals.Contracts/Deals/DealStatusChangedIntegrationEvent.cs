namespace PropertyDeals.Contracts.Deals;

public sealed record DealStatusChangedIntegrationEvent(
    Guid EventId,
    int DealId,
    string OldStatus,
    string NewStatus,
    int ChangedBy,
    DateTime OccurredOnUtc)
{
    public const string Name = "deal.status_changed";
}
