using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using FileSync.Web.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace FileSync.Web.Services;

/// <summary>
/// Stores browser upload bytes in S3 until the NAS connector confirms it saved them locally.
/// </summary>
public sealed class BrowserUploadObjectStorageService
{
    private readonly S3Options _options;

    public BrowserUploadObjectStorageService(IOptions<S3Options> options)
    {
        _options = options.Value;
    }

    public async Task<string> StoreAsync(
        string storageNodeId,
        string uploadId,
        IFormFile file,
        string fileName,
        CancellationToken cancellationToken)
    {
        ValidateOptions();

        var objectKey = _options.BuildBrowserUploadObjectKey(
            storageNodeId,
            uploadId,
            fileName);
        using var client = CreateClient();
        await using var content = file.OpenReadStream();
        var request = new PutObjectRequest
        {
            BucketName = _options.BucketName,
            Key = objectKey,
            InputStream = content,
            ContentType = string.IsNullOrWhiteSpace(file.ContentType)
                ? "application/octet-stream"
                : file.ContentType,
            AutoCloseStream = false,
            AutoResetStreamPosition = false
        };
        request.Headers.ContentLength = file.Length;

        await client.PutObjectAsync(request, cancellationToken);
        return objectKey;
    }

    public async Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
    {
        using var client = CreateClient();
        await client.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = _options.BucketName,
            Key = objectKey
        }, cancellationToken);
    }

    private AmazonS3Client CreateClient()
    {
        ValidateOptions();
        return new AmazonS3Client(
            new BasicAWSCredentials(_options.AccessKeyId!, _options.SecretAccessKey!),
            RegionEndpoint.GetBySystemName(_options.Region!));
    }

    private void ValidateOptions()
    {
        if (string.IsNullOrWhiteSpace(_options.AccessKeyId) ||
            string.IsNullOrWhiteSpace(_options.SecretAccessKey) ||
            string.IsNullOrWhiteSpace(_options.Region) ||
            string.IsNullOrWhiteSpace(_options.BucketName))
        {
            throw new InvalidOperationException(
                "S3 configuration is incomplete. Set S3 values or NAS_EXPLORER_AWS_ACCESS_KEY_ID, NAS_EXPLORER_AWS_SECRET_ACCESS_KEY, NAS_EXPLORER_AWS_REGION, and NAS_EXPLORER_BUCKET_NAME.");
        }
    }
}
