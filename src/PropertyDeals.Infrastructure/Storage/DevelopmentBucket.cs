using Amazon.S3;
using Amazon.S3.Util;

namespace PropertyDeals.Infrastructure.Storage;

public static class DevelopmentBucket
{
    public static async Task EnsureExistsAsync(IAmazonS3 s3, string bucketName, CancellationToken cancellationToken = default)
    {
        if (!await AmazonS3Util.DoesS3BucketExistV2Async(s3, bucketName))
        {
            await s3.PutBucketAsync(bucketName, cancellationToken);
        }
    }
}
