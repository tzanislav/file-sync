namespace FileSync.Web.Models;

/// <summary>
/// A recent backend diagnostic event exposed in the basic web diagnostics view.
/// </summary>
public sealed record BackendLogEntry(
    DateTimeOffset TimestampUtc,
    string Level,
    string Component,
    string Message);
