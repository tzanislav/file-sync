using FileSync.Web.Models;

namespace FileSync.Web.Services;

/// <summary>
/// Keeps a bounded in-memory backend log history for early diagnostics.
/// Console logging remains the primary backend log output.
/// </summary>
public sealed class BackendLogStore
{
    private const int MaximumEntryCount = 200;
    private readonly object _syncRoot = new();
    private readonly Queue<BackendLogEntry> _entries = new();

    /// <summary>
    /// Adds an entry and removes the oldest entry after reaching the capacity limit.
    /// </summary>
    public void Add(string level, string component, string message)
    {
        lock (_syncRoot)
        {
            _entries.Enqueue(new BackendLogEntry(
                DateTimeOffset.UtcNow,
                level,
                component,
                message));

            while (_entries.Count > MaximumEntryCount)
            {
                _entries.Dequeue();
            }
        }
    }

    /// <summary>
    /// Returns logs newest first for the diagnostics view.
    /// </summary>
    public IReadOnlyList<BackendLogEntry> GetRecentEntries()
    {
        lock (_syncRoot)
        {
            return _entries.Reverse().ToArray();
        }
    }
}
