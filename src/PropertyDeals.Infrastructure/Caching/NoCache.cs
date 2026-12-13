using PropertyDeals.Application.Caching;

namespace PropertyDeals.Infrastructure.Caching;

public sealed class NoCache : ICache
{
    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) where T : class =>
        Task.FromResult<T?>(null);

    public Task SetAsync<T>(string key, T value, TimeSpan timeToLive, CancellationToken cancellationToken) where T : class =>
        Task.CompletedTask;

    public Task RemoveAsync(string key, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<long> GetVersionAsync(string key, CancellationToken cancellationToken) => Task.FromResult(0L);

    public Task IncrementVersionAsync(string key, CancellationToken cancellationToken) => Task.CompletedTask;
}
