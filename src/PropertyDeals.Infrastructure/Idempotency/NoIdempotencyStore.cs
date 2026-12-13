using PropertyDeals.Application.Idempotency;

namespace PropertyDeals.Infrastructure.Idempotency;

public sealed class NoIdempotencyStore : IIdempotencyStore
{
    public Task<IdempotencyRecord?> TryStartAsync(string key, string requestHash, TimeSpan lockTtl, CancellationToken cancellationToken) =>
        Task.FromResult<IdempotencyRecord?>(null);

    public Task CompleteAsync(string key, IdempotencyRecord record, TimeSpan ttl, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task ReleaseAsync(string key, CancellationToken cancellationToken) => Task.CompletedTask;
}
