namespace PropertyDeals.Application.Caching;

public interface ICache
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) where T : class;
    Task SetAsync<T>(string key, T value, TimeSpan timeToLive, CancellationToken cancellationToken) where T : class;
    Task RemoveAsync(string key, CancellationToken cancellationToken);
    Task<long> GetVersionAsync(string key, CancellationToken cancellationToken);
    Task IncrementVersionAsync(string key, CancellationToken cancellationToken);
}
