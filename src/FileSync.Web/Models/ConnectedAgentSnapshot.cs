namespace FileSync.Web.Models;

/// <summary>
/// A read-only view of one NAS Agent connection for API and UI consumers.
/// </summary>
public sealed record ConnectedAgentSnapshot(
    string StorageNodeId,
    string AgentName,
    string? ConnectionId,
    AgentConnectionState ConnectionState,
    DateTimeOffset? ConnectedUtc,
    DateTimeOffset? DisconnectedUtc,
    string? DisconnectReason);
