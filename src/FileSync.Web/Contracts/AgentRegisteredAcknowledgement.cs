namespace FileSync.Web.Contracts;

/// <summary>
/// Returned to a NAS connector after the backend records its active hub connection.
/// </summary>
public sealed record AgentRegisteredAcknowledgement(
    string StorageNodeId,
    string ConnectionId,
    DateTimeOffset ConnectedUtc);
