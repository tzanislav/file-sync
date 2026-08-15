namespace FileSync.Web.Contracts;

/// <summary>
/// The first message sent by a NAS connector after it establishes a hub connection.
/// </summary>
public sealed record AgentRegistration(string StorageNodeId, string AgentName, string ConnectionKey);
