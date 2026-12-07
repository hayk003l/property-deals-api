using System.ComponentModel.DataAnnotations;

namespace PropertyDeals.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    [Required] public string BucketName { get; init; } = null!;
    [Required] public string Region { get; init; } = null!;
    public string? ServiceUrl { get; init; }
    public string? AccessKey { get; init; }
    public string? SecretKey { get; init; }
    [Range(1, 60)] public int UploadUrlMinutes { get; init; } = 5;
    [Range(1, 60)] public int DownloadUrlMinutes { get; init; } = 5;
}
