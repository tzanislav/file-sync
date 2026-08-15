using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using FileSync.Web.Configuration;
using Microsoft.Extensions.Options;

namespace FileSync.Web.Services;

/// <summary>
/// Opens one completed S3 object so a controller can stream it directly to the browser.
/// </summary>
public sealed class S3ObjectDownloadService
{
    private readonly S3Options _options;

    public S3ObjectDownloadService(IOptions<S3Options> options)
    {
        _options = options.Value;
    }

    /// <summary>
    /// Opens an S3 object and returns a disposable lease that owns the response and AWS client.
    /// </summary>
    public async Task<S3ObjectDownloadLease> OpenAsync(string objectKey, CancellationToken cancellationToken)
    {
        ValidateOptions();

        var credentials = new BasicAWSCredentials(_options.AccessKeyId!, _options.SecretAccessKey!);
        var region = RegionEndpoint.GetBySystemName(_options.Region!);
        var client = new AmazonS3Client(credentials, region);

        try
        {
            var response = await client.GetObjectAsync(
                new GetObjectRequest
                {
                    BucketName = _options.BucketName,
                    Key = objectKey
                },
                cancellationToken);
            return new S3ObjectDownloadLease(client, response);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private void ValidateOptions()
    {
        if (string.IsNullOrWhiteSpace(_options.AccessKeyId) ||
            string.IsNullOrWhiteSpace(_options.SecretAccessKey) ||
            string.IsNullOrWhiteSpace(_options.Region) ||
            string.IsNullOrWhiteSpace(_options.BucketName))
        {
            throw new InvalidOperationException(
                "Web S3 configuration is incomplete. Set S3 values or NAS_EXPLORER_AWS_ACCESS_KEY_ID, NAS_EXPLORER_AWS_SECRET_ACCESS_KEY, NAS_EXPLORER_AWS_REGION, and NAS_EXPLORER_BUCKET_NAME.");
        }
    }
}

/// <summary>
/// Keeps the AWS response and its client alive until ASP.NET Core finishes streaming the file.
/// </summary>
public sealed class S3ObjectDownloadLease : IDisposable
{
    private readonly AmazonS3Client _client;

    public S3ObjectDownloadLease(AmazonS3Client client, GetObjectResponse response)
    {
        _client = client;
        Response = response;
    }

    public GetObjectResponse Response { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Response.Dispose();
        _client.Dispose();
    }
}
