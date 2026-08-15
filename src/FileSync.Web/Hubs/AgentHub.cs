using FileSync.Web.Contracts;
using FileSync.Web.Services;
using Microsoft.AspNetCore.SignalR;

namespace FileSync.Web.Hubs;

/// <summary>
/// Accepts outbound NAS Agent connections and records the connected-agent state.
/// </summary>
public sealed class AgentHub : Hub
{
    private readonly ConnectedAgentRegistry _agentRegistry;
    private readonly InventoryRepository _inventoryRepository;
    private readonly BackendLogStore _logStore;
    private readonly ILogger<AgentHub> _logger;

    public AgentHub(
        ConnectedAgentRegistry agentRegistry,
        InventoryRepository inventoryRepository,
        BackendLogStore logStore,
        ILogger<AgentHub> logger)
    {
        _agentRegistry = agentRegistry;
        _inventoryRepository = inventoryRepository;
        _logStore = logStore;
        _logger = logger;
    }

    /// <inheritdoc />
    public override async Task OnConnectedAsync()
    {
        LogInformation($"Incoming NAS Agent hub connection {Context.ConnectionId} opened.");
        await base.OnConnectedAsync();
    }

    /// <summary>
    /// Records the connected NAS Agent and confirms that the hub accepted its node ID.
    /// </summary>
    public AgentRegisteredAcknowledgement RegisterAgent(AgentRegistration registration)
    {
        var agent = _agentRegistry.Register(Context.ConnectionId, registration);
        LogInformation($"NAS Agent {agent.StorageNodeId} ({agent.AgentName}) registered on connection {Context.ConnectionId}.");

        return new AgentRegisteredAcknowledgement(
            agent.StorageNodeId,
            Context.ConnectionId,
            agent.ConnectedUtc ?? DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Replaces the current published table of contents for the NAS Agent that sent it.
    /// </summary>
    public async Task<InventoryPublishAcknowledgement> PublishInventorySnapshot(
        InventorySnapshotPublication snapshot)
    {
        var acknowledgement = await _inventoryRepository.ReplaceSnapshotAsync(snapshot, Context.ConnectionAborted);
        LogInformation(
            $"Inventory snapshot from {acknowledgement.StorageNodeId} persisted with {acknowledgement.PublishedEntryCount} entries.");
        return acknowledgement;
    }

    /// <inheritdoc />
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var disconnectReason = exception?.Message ?? "The client closed the connection.";
        var agent = _agentRegistry.MarkDisconnected(Context.ConnectionId, disconnectReason);

        if (agent is null)
        {
            LogInformation($"Unregistered hub connection {Context.ConnectionId} closed: {disconnectReason}");
        }
        else
        {
            LogInformation($"NAS Agent {agent.StorageNodeId} disconnected: {disconnectReason}");
        }

        await base.OnDisconnectedAsync(exception);
    }

    private void LogInformation(string message)
    {
        _logger.LogInformation("{Message}", message);
        _logStore.Add("Information", nameof(AgentHub), message);
    }
}
