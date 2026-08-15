using FileSync.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Services;

/// <summary>
/// Upgrades existing persisted names to the current natural-sort key format in bounded batches.
/// </summary>
public static class CatalogSortKeyBackfill
{
    private const int BatchSize = 1_000;

    /// <summary>
    /// Rebuilds only entries written by an earlier sort-key format.
    /// </summary>
    public static async Task<int> ApplyAsync(FileSyncDbContext database, CancellationToken cancellationToken = default)
    {
        var updatedEntryCount = 0;

        while (true)
        {
            var entries = await database.FileEntries
                .Where(entry => entry.NameSortKeyVersion < CatalogPath.NameSortKeyVersion)
                .OrderBy(entry => entry.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            if (entries.Count == 0)
            {
                return updatedEntryCount;
            }

            foreach (var entry in entries)
            {
                entry.NameSortKey = CatalogPath.GetNameSortKey(entry.Name);
                entry.NameSortKeyVersion = CatalogPath.NameSortKeyVersion;
            }

            await database.SaveChangesAsync(cancellationToken);
            database.ChangeTracker.Clear();
            updatedEntryCount += entries.Count;
        }
    }
}
