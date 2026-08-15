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
    /// Builds the stable, human-readable object key used by the NAS connector.
    /// </summary>
    public string BuildObjectKey(string storageNodeId, string relativePath)
    {
        var keyParts = new List<string>();
        var normalizedPrefix = KeyPrefix.Trim().Trim('/');

        if (!string.IsNullOrWhiteSpace(normalizedPrefix))
        {
            keyParts.Add(normalizedPrefix);
        }

        keyParts.Add(storageNodeId);
        keyParts.Add(relativePath.TrimStart('/'));
        return string.Join('/', keyParts);
    }
}
