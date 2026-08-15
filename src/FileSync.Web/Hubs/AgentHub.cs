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
    private readonly FileRequestService _fileRequestService;
    private readonly BackendLogStore _logStore;
    private readonly ILogger<AgentHub> _logger;

    public AgentHub(
        ConnectedAgentRegistry agentRegistry,
        InventoryRepository inventoryRepository,
        FileRequestService fileRequestService,
        BackendLogStore logStore,
        ILogger<AgentHub> logger)
    {
        _agentRegistry = agentRegistry;
        _inventoryRepository = inventoryRepository;
        _fileRequestService = fileRequestService;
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
    /// Starts a bounded, durable full-inventory scan session for the NAS Agent that sent it.
    /// </summary>
    public async Task<InventoryScanStartedAcknowledgement> StartInventoryScan(
        InventoryScanStartPublication publication)
    {
        var acknowledgement = await _inventoryRepository.StartScanAsync(publication, Context.ConnectionAborted);
        LogInformation($"Inventory scan {acknowledgement.ScanId} started for {acknowledgement.StorageNodeId}.");
        return acknowledgement;
    }

    /// <summary>
    /// Applies one numbered, bounded batch from an active full-inventory scan.
    /// </summary>
    public async Task<InventoryScanBatchAcknowledgement> PublishInventoryScanBatch(
        InventoryScanBatchPublication publication)
    {
        var acknowledgement = await _inventoryRepository.PublishScanBatchAsync(publication, Context.ConnectionAborted);
        LogInformation(
            $"Inventory scan {acknowledgement.ScanId} batch {acknowledgement.BatchNumber} from {acknowledgement.StorageNodeId} persisted; {acknowledgement.PublishedEntryCount} entries observed.");
        return acknowledgement;
    }

    /// <summary>
    /// Completes an active full-inventory scan and reconciles records not observed by that generation.
    /// </summary>
    public async Task<InventoryScanCompletedAcknowledgement> CompleteInventoryScan(
        InventoryScanCompletionPublication publication)
    {
        var acknowledgement = await _inventoryRepository.CompleteScanAsync(publication, Context.ConnectionAborted);
        LogInformation(
            $"Inventory scan {acknowledgement.ScanId} for {acknowledgement.StorageNodeId} completed with {acknowledgement.PublishedEntryCount} entries and {acknowledgement.MarkedDeletedEntryCount} deletions.");
        return acknowledgement;
    }

    /// <summary>
    /// Applies one current filesystem change without replacing the rest of the table of contents.
    /// </summary>
    public async Task<InventoryChangeAcknowledgement> PublishInventoryChange(
        InventoryChangePublication change)
    {
        var acknowledgement = await _inventoryRepository.ApplyChangeAsync(change, Context.ConnectionAborted);
        LogInformation(
            $"Inventory {acknowledgement.ChangeKind} from {acknowledgement.StorageNodeId} applied to {acknowledgement.AppliedEntryCount} entries.");
        return acknowledgement;
    }

    /// <summary>
    /// Persists a delivery state sent by the NAS connector while it processes one queued download.
    /// </summary>
    public async Task<DownloadRequestProgressAcknowledgement> PublishDownloadProgress(
        DownloadRequestProgressMessage progress)
    {
        var acknowledgement = await _fileRequestService.ApplyProgressAsync(progress, Context.ConnectionAborted);
        LogInformation($"Download request {acknowledgement.RequestId} progress updated to {acknowledgement.State}.");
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
