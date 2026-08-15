using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace FileSync.Web.Services;

/// <summary>
/// Encodes the complete keyset ordering position for a folder-listing page.
/// </summary>
public static class FolderCursorCodec
{
    private const int CurrentVersion = 1;

    /// <summary>
    /// Encodes a cursor without exposing an offset-based paging contract.
    /// </summary>
    public static string Encode(
        string storageNodeId,
        string parentPath,
        bool isDirectory,
        string nameSortKey,
        string relativePath)
    {
        var payload = new FolderCursor(
            CurrentVersion,
            storageNodeId,
            parentPath,
            isDirectory,
            nameSortKey,
            relativePath);
        return WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(payload));
    }

    /// <summary>
    /// Decodes and validates the structural form of a cursor.
    /// </summary>
    public static FolderCursor Decode(string encodedCursor)
    {
        try
        {
            var cursor = JsonSerializer.Deserialize<FolderCursor>(WebEncoders.Base64UrlDecode(encodedCursor));

            if (cursor is null ||
                cursor.Version != CurrentVersion ||
                string.IsNullOrWhiteSpace(cursor.StorageNodeId) ||
                cursor.ParentPath is null ||
                string.IsNullOrWhiteSpace(cursor.NameSortKey) ||
                string.IsNullOrWhiteSpace(cursor.RelativePath))
            {
                throw new ArgumentException("The cursor is not valid.", nameof(encodedCursor));
            }

            return cursor;
        }
        catch (FormatException exception)
        {
            throw new ArgumentException("The cursor is not valid.", nameof(encodedCursor), exception);
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The cursor is not valid.", nameof(encodedCursor), exception);
        }
    }

    /// <summary>
    /// The serialized keyset position. This is intentionally opaque to API clients.
    /// </summary>
    public sealed record FolderCursor(
        int Version,
        string StorageNodeId,
        string ParentPath,
        bool IsDirectory,
        string NameSortKey,
        string RelativePath);
}
