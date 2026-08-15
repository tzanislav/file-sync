using FileSync.Web.Contracts;
using FileSync.Web.Models;

namespace FileSync.Web.Services;

/// <summary>
/// Owns the in-memory mapping between NAS Agent node IDs and active SignalR connections.
/// </summary>
public sealed class ConnectedAgentRegistry
{
    private readonly object _syncRoot = new();
    private readonly Dictionary<string, ConnectedAgentSnapshot> _agentsByStorageNodeId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _storageNodeIdsByConnectionId = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers a connection under its configured storage node ID and returns the current snapshot.
    /// </summary>
    public ConnectedAgentSnapshot Register(string connectionId, AgentRegistration registration)
    {
        lock (_syncRoot)
        {
            if (_agentsByStorageNodeId.TryGetValue(registration.StorageNodeId, out var existingAgent) &&
                existingAgent.ConnectionId is not null)
            {
                // A new registration replaces an older connection for the same NAS node.
                _storageNodeIdsByConnectionId.Remove(existingAgent.ConnectionId);
            }

            var connectedUtc = DateTimeOffset.UtcNow;
            var agent = new ConnectedAgentSnapshot(
                registration.StorageNodeId,
                registration.AgentName,
                connectionId,
                AgentConnectionState.Connected,
                connectedUtc,
                null,
                null)
            {
                BrowserUploadProtocol = registration.BrowserUploadProtocol
            };

            _agentsByStorageNodeId[registration.StorageNodeId] = agent;
            _storageNodeIdsByConnectionId[connectionId] = registration.StorageNodeId;
            return agent;
        }
    }

    /// <summary>
    /// Marks the agent associated with a closed hub connection as disconnected.
    /// </summary>
    public ConnectedAgentSnapshot? MarkDisconnected(string connectionId, string? disconnectReason)
    {
        lock (_syncRoot)
        {
            if (!_storageNodeIdsByConnectionId.Remove(connectionId, out var storageNodeId) ||
                !_agentsByStorageNodeId.TryGetValue(storageNodeId, out var existingAgent))
            {
                return null;
            }

            var disconnectedAgent = existingAgent with
            {
                ConnectionId = null,
                ConnectionState = AgentConnectionState.Disconnected,
                DisconnectedUtc = DateTimeOffset.UtcNow,
                DisconnectReason = disconnectReason
            };

            _agentsByStorageNodeId[storageNodeId] = disconnectedAgent;
            return disconnectedAgent;
        }
    }

    /// <summary>
    /// Returns a stable, storage-node-sorted list for the API and React frontend.
    /// </summary>
    public IReadOnlyList<ConnectedAgentSnapshot> GetAll()
    {
        lock (_syncRoot)
        {
            return _agentsByStorageNodeId.Values
                .OrderBy(agent => agent.StorageNodeId, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>
    /// Finds the active SignalR connection for one currently connected NAS node.
    /// </summary>
    public bool TryGetConnectedConnectionId(string storageNodeId, out string connectionId)
    {
        if (TryGetConnectedAgent(storageNodeId, out var agent))
        {
            connectionId = agent.ConnectionId!;
            return true;
        }

        connectionId = string.Empty;
        return false;
    }

    /// <summary>
    /// Finds the active SignalR connection and the registration capabilities declared by one NAS node.
    /// </summary>
    public bool TryGetConnectedAgent(string storageNodeId, out ConnectedAgentSnapshot agent)
    {
        lock (_syncRoot)
        {
            if (_agentsByStorageNodeId.TryGetValue(storageNodeId, out var connectedAgent) &&
                connectedAgent.ConnectionState == AgentConnectionState.Connected &&
                connectedAgent.ConnectionId is not null)
            {
                agent = connectedAgent;
                return true;
            }
        }

        agent = null!;
        return false;
    }

    /// <summary>
    /// Removes a historical disconnected-agent snapshot after its persisted storage node is deleted.
    /// Connected agents are deliberately retained and must be disconnected before removal.
    /// </summary>
    public bool TryRemoveDisconnected(string storageNodeId)
    {
        lock (_syncRoot)
        {
            if (!_agentsByStorageNodeId.TryGetValue(storageNodeId, out var agent) ||
                agent.ConnectionState == AgentConnectionState.Connected)
            {
                return false;
            }

            _agentsByStorageNodeId.Remove(storageNodeId);
            return true;
        }
    }

    /// <summary>
    /// Finds the storage node that authenticated on a hub connection.
    /// </summary>
    public bool TryGetStorageNodeId(string connectionId, out string storageNodeId)
    {
        lock (_syncRoot)
        {
            return _storageNodeIdsByConnectionId.TryGetValue(connectionId, out storageNodeId!);
        }
    }
}
