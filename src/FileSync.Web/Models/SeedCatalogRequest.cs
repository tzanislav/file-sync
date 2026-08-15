namespace FileSync.Web.Models;

/// <summary>
/// Describes a deterministic, development-only synthetic NAS catalog.
/// </summary>
public sealed record SeedCatalogRequest(
    string StorageNodeId,
    int FileCount = 100_000,
    int FilesPerLeafFolder = 250,
    bool ReplaceExisting = false);
