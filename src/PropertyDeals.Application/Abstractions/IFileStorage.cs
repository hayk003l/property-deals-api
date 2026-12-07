namespace PropertyDeals.Application.Abstractions;

public interface IFileStorage
{
    PresignedUrl CreateUploadUrl(string key, string contentType);
    PresignedUrl CreateDownloadUrl(string key, string downloadFileName);
    Task<StoredFile?> GetFileAsync(string key, CancellationToken cancellationToken);
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

public sealed record PresignedUrl(string Url, DateTime ExpiresOnUtc);

public sealed record StoredFile(long SizeBytes, string? ContentType);
