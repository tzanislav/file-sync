namespace FileSync.Web.Contracts;

/// <summary>
/// The first message sent by a NAS connector after it establishes a hub connection.
/// </summary>
public sealed record AgentRegistration(
    string StorageNodeId,
    string AgentName,
    string ConnectionKey,
    string? BrowserUploadProtocol = null)
{
    /// <summary>
    /// Protocol implemented by connectors that receive browser-upload objects from S3.
    /// </summary>
    public const string BrowserUploadS3V1 = "browser-upload-s3-v1";
}
