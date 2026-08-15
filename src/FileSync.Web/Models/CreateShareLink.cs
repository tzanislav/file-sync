namespace FileSync.Web.Models;

/// <summary>
/// Identifies a currently published NAS file for which an Adimari public download link is requested.
/// </summary>
public sealed record CreateShareLink(string StorageNodeId, string RelativePath);
