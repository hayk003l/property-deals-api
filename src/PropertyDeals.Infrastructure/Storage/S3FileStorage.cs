using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using PropertyDeals.Application.Abstractions;

namespace PropertyDeals.Infrastructure.Storage;

public sealed class S3FileStorage : IFileStorage
{
    private readonly IAmazonS3 _s3;
    private readonly StorageOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Protocol _protocol;

    public S3FileStorage(IAmazonS3 s3, IOptions<StorageOptions> options, TimeProvider timeProvider)
    {
        _s3 = s3;
        _options = options.Value;
        _timeProvider = timeProvider;
        _protocol = _options.ServiceUrl?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true
            ? Protocol.HTTP
            : Protocol.HTTPS;
    }

    public PresignedUrl CreateUploadUrl(string key, string contentType)
    {
        var expiresOnUtc = ExpiresAfter(_options.UploadUrlMinutes);

        var url = _s3.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            Verb = HttpVerb.PUT,
            ContentType = contentType,
            Expires = expiresOnUtc,
            Protocol = _protocol
        });

        return new PresignedUrl(url, expiresOnUtc);
    }

    public PresignedUrl CreateDownloadUrl(string key, string downloadFileName)
    {
        var expiresOnUtc = ExpiresAfter(_options.DownloadUrlMinutes);

        var request = new GetPreSignedUrlRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = expiresOnUtc,
            Protocol = _protocol
        };
        request.ResponseHeaderOverrides.ContentDisposition = ContentDispositionFor(downloadFileName);

        return new PresignedUrl(_s3.GetPreSignedURL(request), expiresOnUtc);
    }

    public async Task<StoredFile?> GetFileAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var metadata = await _s3.GetObjectMetadataAsync(_options.BucketName, key, cancellationToken);
            return new StoredFile(metadata.ContentLength, metadata.Headers.ContentType);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        await _s3.DeleteObjectAsync(_options.BucketName, key, cancellationToken);

    private DateTime ExpiresAfter(int minutes) => _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(minutes);

    private static string ContentDispositionFor(string fileName)
    {
        var asciiFallback = new string(fileName
            .Select(c => c is >= ' ' and <= '~' and not '"' and not '\\' ? c : '_')
            .ToArray());

        return $"attachment; filename=\"{asciiFallback}\"; filename*=UTF-8''{Uri.EscapeDataString(fileName)}";
    }
}
