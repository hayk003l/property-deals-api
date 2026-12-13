namespace PropertyDeals.Application.Idempotency;

public interface IIdempotencyStore
{
    Task<IdempotencyRecord?> TryStartAsync(string key, string requestHash, TimeSpan lockTtl, CancellationToken cancellationToken);
    Task CompleteAsync(string key, IdempotencyRecord record, TimeSpan ttl, CancellationToken cancellationToken);
    Task ReleaseAsync(string key, CancellationToken cancellationToken);
}
