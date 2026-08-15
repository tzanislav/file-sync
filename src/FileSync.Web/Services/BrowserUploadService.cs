using FileSync.Web.Contracts;
using FileSync.Web.Data;
using FileSync.Web.Hubs;
using FileSync.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Services;

/// <summary>
/// Validates browser uploads and dispatches their staged content to the selected NAS connector.
/// </summary>
public sealed class BrowserUploadService
{
    private readonly FileSyncDbContext _database;
    private readonly ConnectedAgentRegistry _agentRegistry;
    private readonly IHubContext<AgentHub> _agentHub;
    private readonly BrowserUploadStagingService _stagingService;
    private readonly ILogger<BrowserUploadService> _logger;

    public BrowserUploadService(
        FileSyncDbContext database,
        ConnectedAgentRegistry agentRegistry,
        IHubContext<AgentHub> agentHub,
        BrowserUploadStagingService stagingService,
        ILogger<BrowserUploadService> logger)
    {
        _database = database;
        _agentRegistry = agentRegistry;
        _agentHub = agentHub;
        _stagingService = stagingService;
        _logger = logger;
    }

    /// <summary>
    /// Sends every selected file to the connected NAS node, preserving successful files when another file fails.
    /// </summary>
    public async Task<IReadOnlyList<BrowserUploadResult>> UploadAsync(
        string storageNodeId,
        string targetFolderPath,
        IReadOnlyList<IFormFile> files,
        string contentUrlBase,
        CancellationToken cancellationToken)
    {
        var normalizedFolderPath = NormalizeFolderPath(targetFolderPath);

        if (string.IsNullOrWhiteSpace(storageNodeId))
        {
            throw new InvalidOperationException("StorageNodeId is required.");
        }

        if (files.Count == 0)
        {
            throw new InvalidOperationException("Select at least one file to upload.");
        }

        if (!await FolderExistsAsync(storageNodeId, normalizedFolderPath, cancellationToken))
        {
            throw new InvalidOperationException("The selected folder is no longer available in the published NAS inventory.");
        }

        if (!_agentRegistry.TryGetConnectedConnectionId(storageNodeId, out var connectionId))
        {
            throw new InvalidOperationException("The selected NAS connector is not connected.");
        }

        var results = new List<BrowserUploadResult>(files.Count);

        foreach (var file in files)
        {
            StagedBrowserUpload? stagedUpload = null;

            try
            {
                stagedUpload = await _stagingService.StageAsync(file, cancellationToken);
                var contentUrl = $"{contentUrlBase}/{stagedUpload.UploadId}/content";
                var acknowledgement = await _agentHub.Clients.Client(connectionId)
                    .InvokeAsync<BrowserUploadAcknowledgement>(
                        "ReceiveBrowserUpload",
                        new BrowserUploadMessage(
                            stagedUpload.UploadId,
                            storageNodeId,
                            normalizedFolderPath,
                            stagedUpload.FileName,
                            stagedUpload.ContentType,
                            stagedUpload.Length,
                            contentUrl),
                        cancellationToken);

                if (!string.Equals(acknowledgement.UploadId, stagedUpload.UploadId, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The NAS connector acknowledgement did not match the uploaded file.");
                }

                _stagingService.Complete(stagedUpload.UploadId);
                results.Add(new BrowserUploadResult(stagedUpload.FileName, stagedUpload.Length, true, acknowledgement.RelativePath, null));
                _logger.LogInformation("Browser upload {UploadId} saved to {StorageNodeId}:{RelativePath}.", stagedUpload.UploadId, storageNodeId, acknowledgement.RelativePath);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (stagedUpload is not null)
                {
                    _stagingService.Complete(stagedUpload.UploadId);
                }

                throw;
            }
            catch (Exception exception)
            {
                if (stagedUpload is not null)
                {
                    _stagingService.Complete(stagedUpload.UploadId);
                }

                results.Add(new BrowserUploadResult(
                    Path.GetFileName(file.FileName),
                    file.Length,
                    false,
                    null,
                    exception.Message));
                _logger.LogWarning(exception, "Browser upload {FileName} to {StorageNodeId}:{TargetFolderPath} failed.", file.FileName, storageNodeId, normalizedFolderPath);
            }
        }

        return results;
    }

    private async Task<bool> FolderExistsAsync(string storageNodeId, string targetFolderPath, CancellationToken cancellationToken)
    {
        if (targetFolderPath.Length == 0)
        {
            return await _database.StorageNodes.AnyAsync(node => node.StorageNodeId == storageNodeId, cancellationToken);
        }

        return await _database.FileEntries.AnyAsync(entry =>
            entry.StorageNodeId == storageNodeId &&
            entry.RelativePath == targetFolderPath &&
            entry.Exists &&
            entry.IsDirectory,
            cancellationToken);
    }

    private static string NormalizeFolderPath(string? targetFolderPath)
    {
        if (string.IsNullOrWhiteSpace(targetFolderPath))
        {
            return string.Empty;
        }

        var segments = targetFolderPath.Split('/', StringSplitOptions.None);

        if (segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".." || segment.Contains('\\')))
        {
            throw new InvalidOperationException("The selected folder path is not valid.");
        }

        return string.Join('/', segments);
    }
}
