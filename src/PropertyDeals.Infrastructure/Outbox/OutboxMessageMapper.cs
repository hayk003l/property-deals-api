using System.Text.Json;
using PropertyDeals.Contracts.Deals;
using PropertyDeals.Domain.Events;
using PropertyDeals.Domain.Events.Deals;

namespace PropertyDeals.Infrastructure.Outbox;

internal static class OutboxMessageMapper
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static OutboxMessage? Map(IDomainEvent domainEvent) => domainEvent switch
    {
        DealStatusChangedEvent e => Create(
            e.Id,
            DealStatusChangedIntegrationEvent.Name,
            new DealStatusChangedIntegrationEvent(
                e.Id,
                e.DealId,
                e.OldStatus.ToString(),
                e.NewStatus.ToString(),
                e.ChangedBy,
                e.OccurredOnUtc),
            e.OccurredOnUtc),
        _ => null
    };

    private static OutboxMessage Create<T>(Guid eventId, string name, T integrationEvent, DateTime occurredOnUtc) =>
        OutboxMessage.Create(eventId, name, JsonSerializer.Serialize(integrationEvent, Json), occurredOnUtc);
}
