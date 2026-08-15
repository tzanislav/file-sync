namespace FileSync.Web.Configuration;

/// <summary>
/// S3 access settings used by the web backend to stream a completed object to the browser.
/// </summary>
public sealed class S3Options
{
    public const string SectionName = "S3";

    public string? AccessKeyId { get; set; }

    public string? SecretAccessKey { get; set; }

    public string? Region { get; set; }

    public string? BucketName { get; set; }

    public string KeyPrefix { get; set; } = string.Empty;

    /// <summary>
    /// Builds the stable object-key prefix for one NAS storage node.
    /// </summary>
    public string BuildObjectKeyPrefix(string storageNodeId)
    {
        var normalizedPrefix = KeyPrefix.Trim().Trim('/');

        return string.IsNullOrWhiteSpace(normalizedPrefix)
            ? $"{storageNodeId}/"
            : $"{normalizedPrefix}/{storageNodeId}/";
    }

    /// <summary>
    /// Builds the stable, human-readable object key used by the NAS connector.
    /// </summary>
    public string BuildObjectKey(string storageNodeId, string relativePath)
    {
        return $"{BuildObjectKeyPrefix(storageNodeId)}{relativePath.TrimStart('/')}";
    }

    /// <summary>
    /// Builds a private, short-lived object key used to hand a browser upload to a NAS connector.
    /// </summary>
    public string BuildBrowserUploadObjectKey(string storageNodeId, string uploadId, string fileName)
    {
        return $"{BuildObjectKeyPrefix(storageNodeId)}browser-uploads/{uploadId}/{fileName}";
    }
}
