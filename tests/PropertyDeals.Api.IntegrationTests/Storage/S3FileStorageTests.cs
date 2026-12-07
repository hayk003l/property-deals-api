using System.Net;
using System.Net.Http.Headers;
using Amazon.S3;
using Microsoft.Extensions.Options;
using PropertyDeals.Infrastructure.Storage;
using Testcontainers.LocalStack;

namespace PropertyDeals.Api.IntegrationTests.Storage;

public sealed class LocalStackFixture : IAsyncLifetime
{
    public const string BucketName = "storage-tests";

    private readonly LocalStackContainer _localStack = new LocalStackBuilder("localstack/localstack:4.12.0")
        .WithEnvironment("SERVICES", "s3")
        .WithEnvironment("S3_SKIP_SIGNATURE_VALIDATION", "0")
        .Build();

    public StorageOptions Options { get; private set; } = null!;
    public IAmazonS3 S3 { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _localStack.StartAsync();

        Options = new StorageOptions
        {
            BucketName = BucketName,
            Region = "us-east-1",
            ServiceUrl = _localStack.GetConnectionString(),
            AccessKey = "test",
            SecretKey = "test"
        };
        S3 = AmazonS3ClientFactory.Create(Options);

        await DevelopmentBucket.EnsureExistsAsync(S3, BucketName);
    }

    public S3FileStorage Storage(TimeProvider? timeProvider = null) =>
        new(S3, Microsoft.Extensions.Options.Options.Create(Options), timeProvider ?? TimeProvider.System);

    public async Task DisposeAsync()
    {
        S3.Dispose();
        await _localStack.DisposeAsync();
    }
}

public sealed class S3FileStorageTests(LocalStackFixture localStack) : IClassFixture<LocalStackFixture>
{
    private static readonly HttpClient Http = new();

    private static string NewKey(string extension = ".pdf") => $"deals/1/{Guid.NewGuid()}{extension}";

    private static async Task<HttpResponseMessage> PutAsync(string url, byte[] content, string contentType)
    {
        var body = new ByteArrayContent(content);
        body.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await Http.PutAsync(url, body);
    }

    [Fact]
    public async Task UploadUrl_AcceptsAPutWithTheSignedContentType()
    {
        var storage = localStack.Storage();
        var key = NewKey();
        var content = "%PDF-1.7 test"u8.ToArray();

        var upload = storage.CreateUploadUrl(key, "application/pdf");
        var response = await PutAsync(upload.Url, content, "application/pdf");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await storage.GetFileAsync(key, CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(content.Length, stored.SizeBytes);
        Assert.Equal("application/pdf", stored.ContentType);
    }

    [Fact]
    public async Task UploadUrl_RejectsAPutWithAnotherContentType()
    {
        var storage = localStack.Storage();
        var key = NewKey();

        var upload = storage.CreateUploadUrl(key, "application/pdf");
        var response = await PutAsync(upload.Url, "<script>alert(1)</script>"u8.ToArray(), "text/html");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(await storage.GetFileAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task UploadUrl_ThatHasExpired_IsRejected()
    {
        var past = new FixedTimeProvider(DateTime.UtcNow.AddMinutes(-10));
        var key = NewKey();

        var upload = localStack.Storage(past).CreateUploadUrl(key, "application/pdf");
        var response = await PutAsync(upload.Url, "data"u8.ToArray(), "application/pdf");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task UploadUrl_WithATamperedSignature_IsRejected()
    {
        var upload = localStack.Storage().CreateUploadUrl(NewKey(), "application/pdf");
        var tampered = upload.Url[..(upload.Url.IndexOf("X-Amz-Signature=", StringComparison.Ordinal) + "X-Amz-Signature=".Length)]
            + new string('0', 64);

        var response = await PutAsync(tampered, "data"u8.ToArray(), "application/pdf");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public void Urls_UseTheConfiguredLifetimeAndPlainHttpForLocalStack()
    {
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var storage = localStack.Storage(new FixedTimeProvider(now));

        var upload = storage.CreateUploadUrl(NewKey(), "application/pdf");
        var download = storage.CreateDownloadUrl(NewKey(), "contract.pdf");

        Assert.StartsWith("http://", upload.Url);
        Assert.Contains($"/{LocalStackFixture.BucketName}/deals/1/", upload.Url);
        Assert.Equal(now.AddMinutes(5), upload.ExpiresOnUtc);
        Assert.Equal(now.AddMinutes(5), download.ExpiresOnUtc);
        Assert.Equal(DateTimeKind.Utc, upload.ExpiresOnUtc.Kind);
    }

    [Theory]
    [InlineData("contract.pdf", "contract.pdf")]
    [InlineData("Договор №5.pdf", "_______ _5.pdf")]
    [InlineData("say \"hi\".pdf", "say _hi_.pdf")]
    public async Task DownloadUrl_ReturnsTheFileAsAnAttachmentWithItsName(string fileName, string asciiFallback)
    {
        var storage = localStack.Storage();
        var key = NewKey();
        var content = "file content"u8.ToArray();
        await PutAsync(storage.CreateUploadUrl(key, "application/pdf").Url, content, "application/pdf");

        var response = await Http.GetAsync(storage.CreateDownloadUrl(key, fileName).Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(content, await response.Content.ReadAsByteArrayAsync());
        var disposition = response.Content.Headers.ContentDisposition;
        Assert.NotNull(disposition);
        Assert.Equal("attachment", disposition.DispositionType);
        Assert.Equal(fileName, disposition.FileNameStar);
        Assert.Equal(asciiFallback, disposition.FileName?.Trim('"'));
    }

    [Fact]
    public async Task DownloadUrl_ThatHasExpired_IsRejected()
    {
        var storage = localStack.Storage();
        var key = NewKey();
        await PutAsync(storage.CreateUploadUrl(key, "application/pdf").Url, "data"u8.ToArray(), "application/pdf");

        var expired = localStack.Storage(new FixedTimeProvider(DateTime.UtcNow.AddMinutes(-10))).CreateDownloadUrl(key, "a.pdf");

        Assert.Equal(HttpStatusCode.Forbidden, (await Http.GetAsync(expired.Url)).StatusCode);
    }

    [Fact]
    public async Task GetFile_ForAMissingKey_ReturnsNull()
    {
        Assert.Null(await localStack.Storage().GetFileAsync(NewKey(), CancellationToken.None));
    }

    [Fact]
    public async Task Delete_RemovesTheFileAndCanBeRepeated()
    {
        var storage = localStack.Storage();
        var key = NewKey();
        await PutAsync(storage.CreateUploadUrl(key, "application/pdf").Url, "data"u8.ToArray(), "application/pdf");

        await storage.DeleteAsync(key, CancellationToken.None);
        await storage.DeleteAsync(key, CancellationToken.None);

        Assert.Null(await storage.GetFileAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task DevelopmentBucket_CreatesAMissingBucketAndIsIdempotent()
    {
        var bucket = $"bucket-{Guid.NewGuid():N}"[..30];

        await DevelopmentBucket.EnsureExistsAsync(localStack.S3, bucket);
        await DevelopmentBucket.EnsureExistsAsync(localStack.S3, bucket);

        var buckets = await localStack.S3.ListBucketsAsync();
        Assert.Contains(buckets.Buckets, b => b.BucketName == bucket);
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }
}
