using System.Text;

namespace FileSync.Web.Services;

/// <summary>
/// Produces the derived path and ordering values shared by inventory writers and catalog reads.
/// </summary>
public static class CatalogPath
{
    /// <summary>
    /// The persisted sort-key format currently used for catalog entries.
    /// </summary>
    public const int NameSortKeyVersion = 2;

    /// <summary>
    /// Gets the relative path of an entry's direct parent. The storage-node root is an empty string.
    /// </summary>
    public static string GetParentRelativePath(string relativePath)
    {
        var separatorIndex = relativePath.LastIndexOf('/');
        return separatorIndex < 0 ? string.Empty : relativePath[..separatorIndex];
    }

    /// <summary>
    /// Produces a deterministic, database-collation-independent natural name ordering key.
    /// Numeric runs are compared by their value, so "file-2" sorts before "file-10".
    /// </summary>
    public static string GetNameSortKey(string name)
    {
        var normalizedName = name.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        var key = new StringBuilder(normalizedName.Length);

        for (var index = 0; index < normalizedName.Length;)
        {
            if (normalizedName[index] is < '0' or > '9')
            {
                key.Append(normalizedName[index]);
                index++;
                continue;
            }

            var digitStart = index;
            while (index < normalizedName.Length && normalizedName[index] is >= '0' and <= '9')
            {
                index++;
            }

            var digits = normalizedName[digitStart..index];
            var significantDigits = digits.TrimStart('0');
            significantDigits = significantDigits.Length == 0 ? "0" : significantDigits;

            // A control-character marker cannot occur in a Windows file name. The following character
            // represents the digit count, which makes any one-digit number sort before a two-digit number.
            key.Append('\u0001');
            key.Append((char)(significantDigits.Length + 1));
            key.Append(significantDigits);
        }

        return key.ToString();
    }
}
