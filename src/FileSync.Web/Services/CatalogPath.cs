using System.Text;

namespace FileSync.Web.Services;

/// <summary>
/// Produces the derived path and ordering values shared by inventory writers and catalog reads.
/// </summary>
public static class CatalogPath
{
    /// <summary>
    /// Gets the relative path of an entry's direct parent. The storage-node root is an empty string.
    /// </summary>
    public static string GetParentRelativePath(string relativePath)
    {
        var separatorIndex = relativePath.LastIndexOf('/');
        return separatorIndex < 0 ? string.Empty : relativePath[..separatorIndex];
    }

    /// <summary>
    /// Produces a deterministic, database-collation-independent name ordering key.
    /// </summary>
    public static string GetNameSortKey(string name) => name
        .Normalize(NormalizationForm.FormKC)
        .ToUpperInvariant();
}
