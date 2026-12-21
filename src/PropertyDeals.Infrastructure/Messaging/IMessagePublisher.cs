namespace PropertyDeals.Infrastructure.Messaging;

public interface IMessagePublisher
{
    Task PublishAsync(Guid messageId, string type, string payload, DateTime occurredOnUtc, string? correlationId, CancellationToken cancellationToken);
}
