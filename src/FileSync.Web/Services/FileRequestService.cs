using FileSync.Web.Contracts;
using FileSync.Web.Configuration;
using FileSync.Web.Data;
using FileSync.Web.Data.Entities;
using FileSync.Web.Hubs;
using FileSync.Web.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FileSync.Web.Services;

/// <summary>
/// Creates download requests and routes them to the correct connected NAS connector.
/// </summary>
public sealed class FileRequestService
{
    private readonly FileSyncDbContext _database;
    private readonly ConnectedAgentRegistry _agentRegistry;
    private readonly IHubContext<AgentHub> _agentHub;
    private readonly S3Options _s3Options;
    private readonly BackendLogStore _logStore;
    private readonly ILogger<FileRequestService> _logger;

    public FileRequestService(
        FileSyncDbContext database,
        ConnectedAgentRegistry agentRegistry,
        IHubContext<AgentHub> agentHub,
        IOptions<S3Options> s3Options,
        BackendLogStore logStore,
        ILogger<FileRequestService> logger)
    {
        _database = database;
        _agentRegistry = agentRegistry;
        _agentHub = agentHub;
        _s3Options = s3Options.Value;
        _logStore = logStore;
        _logger = logger;
    }

    /// <summary>
    /// Validates a published file, persists a request, and waits for the connector to queue it.
    /// </summary>
    public async Task<DownloadRequestCreationResult> CreateAsync(
        CreateDownloadRequest command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.StorageNodeId) || string.IsNullOrWhiteSpace(command.RelativePath))
        {
            return new DownloadRequestCreationResult(null, "StorageNodeId and RelativePath are required.");
        }

        var fileEntry = await _database.FileEntries
            .AsNoTracking()
            .SingleOrDefaultAsync(entry =>
                entry.StorageNodeId == command.StorageNodeId &&
                entry.RelativePath == command.RelativePath &&
                entry.Exists &&
                !entry.IsDirectory,
                cancellationToken);

        if (fileEntry is null)
        {
            return new DownloadRequestCreationResult(null, "The selected file is not currently available in the published inventory.");
        }

        var cachedDelivery = await FindCurrentCachedDeliveryAsync(fileEntry, cancellationToken);

        if (cachedDelivery is not null)
        {
            LogInformation(
                $"Download request for {fileEntry.StorageNodeId}:{fileEntry.RelativePath} reused S3 object {cachedDelivery.ObjectKey}.");
            return new DownloadRequestCreationResult(ToPublishedRequest(cachedDelivery), null);
        }

        var requestedUtc = DateTimeOffset.UtcNow;
        var request = new FileRequestEntity
        {
            RequestId = Guid.NewGuid().ToString("N"),
            StorageNodeId = fileEntry.StorageNodeId,
            RelativePath = fileEntry.RelativePath,
            FileName = fileEntry.Name,
            Status = DownloadRequestStatus.Requested,
            RequestedUtc = requestedUtc.UtcDateTime
        };

        _database.FileRequests.Add(request);
        await _database.SaveChangesAsync(cancellationToken);
        LogInformation($"Download request {request.RequestId} was created for {request.StorageNodeId}:{request.RelativePath}.");

        if (!_agentRegistry.TryGetConnectedConnectionId(request.StorageNodeId, out var connectionId))
        {
            await MarkFailedAsync(request, "The NAS connector is not connected.", cancellationToken);
            return new DownloadRequestCreationResult(ToPublishedRequest(request), null);
        }

        request.Status = DownloadRequestStatus.Accepted;
        request.AcceptedUtc = DateTime.UtcNow;
        await _database.SaveChangesAsync(cancellationToken);
        LogInformation($"Download request {request.RequestId} was sent to NAS node {request.StorageNodeId}.");

        try
        {
            var acknowledgement = await _agentHub.Clients.Client(connectionId)
                .InvokeAsync<DownloadRequestAcknowledgement>(
                    "QueueDownloadRequest",
                    new DownloadRequestMessage(
                        request.RequestId,
                        request.StorageNodeId,
                        request.RelativePath,
                        request.FileName,
                        requestedUtc),
                    cancellationToken);

            if (!string.Equals(acknowledgement.RequestId, request.RequestId, StringComparison.Ordinal))
            {
                await MarkFailedAsync(request, "The NAS connector acknowledgement did not match the request ID.", cancellationToken);
                return new DownloadRequestCreationResult(ToPublishedRequest(request), null);
            }

            // The connector worker can begin and report Uploading before this acknowledgement call returns.
            // Reload the row so this older acknowledgement does not overwrite a newer delivery update.
            await _database.Entry(request).ReloadAsync(cancellationToken);

            if (request.Status is DownloadRequestStatus.Requested or DownloadRequestStatus.Accepted or DownloadRequestStatus.Queued)
            {
                request.Status = DownloadRequestStatus.Queued;
            }

            request.QueuedUtc = acknowledgement.QueuedUtc.UtcDateTime;
            request.ConnectorJobId = acknowledgement.ConnectorJobId;
            await _database.SaveChangesAsync(cancellationToken);
            LogInformation($"Download request {request.RequestId} was queued by NAS node {request.StorageNodeId} as job {request.ConnectorJobId}.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await MarkFailedAsync(request, exception.Message, cancellationToken);
            LogError(exception, $"Download request {request.RequestId} could not be queued by NAS node {request.StorageNodeId}.");
        }

        return new DownloadRequestCreationResult(ToPublishedRequest(request), null);
    }

    /// <summary>
    /// Reads the most recent download requests, optionally for one NAS node.
    /// </summary>
    public async Task<IReadOnlyList<PublishedDownloadRequest>> GetRecentAsync(
        string? storageNodeId,
        CancellationToken cancellationToken)
    {
        var requests = _database.FileRequests.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(storageNodeId))
        {
            requests = requests.Where(request => request.StorageNodeId == storageNodeId);
        }

        return await requests
            .OrderByDescending(request => request.RequestedUtc)
            .Take(50)
            .Select(request => new PublishedDownloadRequest(
                request.RequestId,
                request.StorageNodeId,
                request.RelativePath,
                request.FileName,
                request.Status,
                new DateTimeOffset(request.RequestedUtc, TimeSpan.Zero),
                request.AcceptedUtc.HasValue ? new DateTimeOffset(request.AcceptedUtc.Value, TimeSpan.Zero) : null,
                request.QueuedUtc.HasValue ? new DateTimeOffset(request.QueuedUtc.Value, TimeSpan.Zero) : null,
                request.UploadStartedUtc.HasValue ? new DateTimeOffset(request.UploadStartedUtc.Value, TimeSpan.Zero) : null,
                request.CompletedUtc.HasValue ? new DateTimeOffset(request.CompletedUtc.Value, TimeSpan.Zero) : null,
                request.BytesTransferred,
                request.TotalBytes,
                request.ConnectorJobId,
                request.ObjectKey,
                request.Status == DownloadRequestStatus.Ready && request.ObjectKey != null
                    ? "/api/downloads/" + request.RequestId
                    : null,
                request.FailureMessage))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Cancels one queued or active connector job and keeps the request in the history as Cancelled.
    /// </summary>
    public async Task<DownloadRequestCancellationResult> CancelAsync(
        string requestId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(requestId))
        {
            return new DownloadRequestCancellationResult(false, "A request ID is required.", null);
        }

        var request = await _database.FileRequests.SingleOrDefaultAsync(
            candidate => candidate.RequestId == requestId,
            cancellationToken);

        if (request is null)
        {
            return new DownloadRequestCancellationResult(false, "The download request no longer exists.", null);
        }

        if (request.Status == DownloadRequestStatus.Cancelled)
        {
            return new DownloadRequestCancellationResult(true, null, ToPublishedRequest(request));
        }

        if (request.Status is not (DownloadRequestStatus.Queued or DownloadRequestStatus.Uploading))
        {
            return new DownloadRequestCancellationResult(
                false,
                $"Only queued or uploading requests can be cancelled. This request is {request.Status}.",
                null);
        }

        if (!_agentRegistry.TryGetConnectedConnectionId(request.StorageNodeId, out var connectionId))
        {
            return new DownloadRequestCancellationResult(
                false,
                "The NAS connector is not connected, so it cannot confirm the cancellation.",
                null);
        }

        TransferJobCancellationAcknowledgement acknowledgement;

        try
        {
            acknowledgement = await _agentHub.Clients.Client(connectionId)
                .InvokeAsync<TransferJobCancellationAcknowledgement>(
                    "CancelTransferJob",
                    new TransferJobCancellationMessage(request.RequestId),
                    cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogError(exception, $"Cancellation for download request {request.RequestId} could not reach NAS node {request.StorageNodeId}.");
            return new DownloadRequestCancellationResult(
                false,
                $"The NAS connector did not confirm the cancellation: {exception.Message}",
                null);
        }

        if (!acknowledgement.IsCancelled)
        {
            return new DownloadRequestCancellationResult(
                false,
                "The NAS connector no longer has a queued or active job for this request.",
                null);
        }

        request.Status = DownloadRequestStatus.Cancelled;
        request.CompletedUtc = acknowledgement.CancelledUtc.UtcDateTime;
        request.FailureMessage = "Cancelled by user.";
        await _database.SaveChangesAsync(cancellationToken);

        var cancellationDescription = acknowledgement.ActiveJobCancellationRequested
            ? "An active upload was asked to stop."
            : "The queued upload was removed.";
        LogInformation($"Download request {request.RequestId} was cancelled. {cancellationDescription}");

        return new DownloadRequestCancellationResult(true, null, ToPublishedRequest(request));
    }

    /// <summary>
    /// Tells a connected NAS connector to stop its transfer work, then removes this node's
    /// persisted request history. The database is left unchanged if the connector cannot confirm.
    /// </summary>
    public async Task<DownloadRequestResetResult> ClearForStorageNodeAsync(
        ClearDownloadRequests command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.StorageNodeId))
        {
            return new DownloadRequestResetResult(
                false,
                "StorageNodeId is required.",
                0,
                0,
                false,
                null);
        }

        if (!_agentRegistry.TryGetConnectedConnectionId(command.StorageNodeId, out var connectionId))
        {
            return new DownloadRequestResetResult(
                false,
                "The NAS connector must be connected before its queue and request history can be reset together.",
                0,
                0,
                false,
                null);
        }

        TransferQueueResetAcknowledgement acknowledgement;

        try
        {
            acknowledgement = await _agentHub.Clients.Client(connectionId)
                .InvokeAsync<TransferQueueResetAcknowledgement>(
                    "ClearTransferQueue",
                    cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            LogError(exception, $"Transfer reset could not reach NAS node {command.StorageNodeId}.");
            return new DownloadRequestResetResult(
                false,
                $"The NAS connector did not confirm the reset: {exception.Message}",
                0,
                0,
                false,
                null);
        }

        var removedRequestCount = await _database.FileRequests
            .Where(request => request.StorageNodeId == command.StorageNodeId)
            .ExecuteDeleteAsync(cancellationToken);
        LogInformation(
            $"Download reset for NAS node {command.StorageNodeId} removed {removedRequestCount} request records and " +
            $"{acknowledgement.RemovedQueuedJobCount} queued connector jobs; active cancellation requested: {acknowledgement.ActiveJobCancellationRequested}.");

        return new DownloadRequestResetResult(
            true,
            null,
            removedRequestCount,
            acknowledgement.RemovedQueuedJobCount,
            acknowledgement.ActiveJobCancellationRequested,
            acknowledgement.ResetUtc);
    }

    /// <summary>
    /// Persists an upload lifecycle update sent by the NAS connector that owns the request.
    /// </summary>
    public async Task<DownloadRequestProgressAcknowledgement> ApplyProgressAsync(
        DownloadRequestProgressMessage progress,
        string storageNodeId,
        CancellationToken cancellationToken)
    {
        var request = await _database.FileRequests.SingleOrDefaultAsync(
            candidate => candidate.RequestId == progress.RequestId,
            cancellationToken);

        if (request is null)
        {
            // A reset can race with the final progress update from a cancelling worker.
            // Acknowledge the now-obsolete update so the connector does not retry it forever.
            LogInformation($"Ignoring {progress.State} progress for cleared download request {progress.RequestId}.");
            return new DownloadRequestProgressAcknowledgement(
                progress.RequestId,
                progress.State,
                DateTimeOffset.UtcNow);
        }

        if (!string.Equals(request.StorageNodeId, storageNodeId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("A connector cannot publish progress for another storage node's request.");
        }

        if (request.Status == DownloadRequestStatus.Cancelled)
        {
            // A cancellation can race with an Uploading or Ready message already in flight.
            // Keep the user's explicit cancellation as the terminal web-visible state.
            LogInformation($"Ignoring {progress.State} progress for cancelled download request {progress.RequestId}.");
            return new DownloadRequestProgressAcknowledgement(
                progress.RequestId,
                progress.State,
                DateTimeOffset.UtcNow);
        }

        switch (progress.State)
        {
            case DownloadRequestProgressState.Uploading:
                request.Status = DownloadRequestStatus.Uploading;
                request.UploadStartedUtc ??= progress.OccurredUtc.UtcDateTime;
                request.BytesTransferred = progress.BytesTransferred;
                request.TotalBytes = progress.TotalBytes;
                break;
            case DownloadRequestProgressState.Ready:
                request.Status = DownloadRequestStatus.Ready;
                request.CompletedUtc = progress.OccurredUtc.UtcDateTime;
                request.BytesTransferred = progress.BytesTransferred;
                request.TotalBytes = progress.TotalBytes;
                request.ObjectKey = progress.ObjectKey;
                request.DeliveryUrl = BuildDownloadPath(request.RequestId);
                request.SourceSizeBytes = progress.SourceSizeBytes;
                request.SourceLastModifiedUtc = progress.SourceLastModifiedUtc?.UtcDateTime;
                request.FailureMessage = null;
                break;
            case DownloadRequestProgressState.Failed:
                request.Status = DownloadRequestStatus.Failed;
                request.CompletedUtc = progress.OccurredUtc.UtcDateTime;
                request.FailureMessage = progress.FailureMessage ?? "The NAS connector reported an unspecified delivery failure.";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(progress.State), progress.State, "Unknown download request progress state.");
        }

        await _database.SaveChangesAsync(cancellationToken);
        LogInformation($"Download request {request.RequestId} changed to {request.Status}.");

        return new DownloadRequestProgressAcknowledgement(
            request.RequestId,
            progress.State,
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Finds a previous finished upload only when it represents the current NAS file version.
    /// </summary>
    private async Task<FileRequestEntity?> FindCurrentCachedDeliveryAsync(
        FileEntryEntity fileEntry,
        CancellationToken cancellationToken)
    {
        if (fileEntry.SizeBytes is null)
        {
            return null;
        }

        var expectedObjectKey = _s3Options.BuildObjectKey(fileEntry.StorageNodeId, fileEntry.RelativePath);

        return await _database.FileRequests
            .AsNoTracking()
            .Where(request =>
                request.StorageNodeId == fileEntry.StorageNodeId &&
                request.RelativePath == fileEntry.RelativePath &&
                request.Status == DownloadRequestStatus.Ready &&
                request.ObjectKey == expectedObjectKey &&
                request.SourceSizeBytes == fileEntry.SizeBytes &&
                request.SourceLastModifiedUtc == fileEntry.LastModifiedUtc)
            .OrderByDescending(request => request.CompletedUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task MarkFailedAsync(
        FileRequestEntity request,
        string failureMessage,
        CancellationToken cancellationToken)
    {
        request.Status = DownloadRequestStatus.Failed;
        request.FailureMessage = failureMessage;
        await _database.SaveChangesAsync(cancellationToken);
        LogInformation($"Download request {request.RequestId} failed: {failureMessage}");
    }

    private static PublishedDownloadRequest ToPublishedRequest(FileRequestEntity request)
    {
        return new PublishedDownloadRequest(
            request.RequestId,
            request.StorageNodeId,
            request.RelativePath,
            request.FileName,
            request.Status,
            new DateTimeOffset(request.RequestedUtc, TimeSpan.Zero),
            request.AcceptedUtc.HasValue ? new DateTimeOffset(request.AcceptedUtc.Value, TimeSpan.Zero) : null,
            request.QueuedUtc.HasValue ? new DateTimeOffset(request.QueuedUtc.Value, TimeSpan.Zero) : null,
            request.UploadStartedUtc.HasValue ? new DateTimeOffset(request.UploadStartedUtc.Value, TimeSpan.Zero) : null,
            request.CompletedUtc.HasValue ? new DateTimeOffset(request.CompletedUtc.Value, TimeSpan.Zero) : null,
            request.BytesTransferred,
            request.TotalBytes,
            request.ConnectorJobId,
            request.ObjectKey,
            BuildDeliveryUrl(request),
            request.FailureMessage);
    }

    private static string? BuildDeliveryUrl(FileRequestEntity request)
    {
        return request.Status == DownloadRequestStatus.Ready && !string.IsNullOrWhiteSpace(request.ObjectKey)
            ? BuildDownloadPath(request.RequestId)
            : null;
    }

    private static string BuildDownloadPath(string requestId)
    {
        return $"/api/downloads/{Uri.EscapeDataString(requestId)}";
    }

    private void LogInformation(string message)
    {
        _logger.LogInformation("{Message}", message);
        _logStore.Add("Information", nameof(FileRequestService), message);
    }

    private void LogError(Exception exception, string message)
    {
        _logger.LogError(exception, "{Message}", message);
        _logStore.Add("Error", nameof(FileRequestService), $"{message} {exception.Message}");
    }
}
