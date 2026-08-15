using FileSync.Web.Contracts;
using FileSync.Web.Data;
using FileSync.Web.Hubs;
using FileSync.Web.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Services;

/// <summary>
/// Validates browser uploads, stores them in S3, and dispatches their object keys to the selected NAS connector.
/// </summary>
public sealed class BrowserUploadService
{
    private readonly FileSyncDbContext _database;
    private readonly ConnectedAgentRegistry _agentRegistry;
    private readonly IHubContext<AgentHub> _agentHub;
    private readonly BrowserUploadObjectStorageService _objectStorageService;
    private readonly InventoryRepository _inventoryRepository;
    private readonly ILogger<BrowserUploadService> _logger;

    public BrowserUploadService(
        FileSyncDbContext database,
        ConnectedAgentRegistry agentRegistry,
        IHubContext<AgentHub> agentHub,
        BrowserUploadObjectStorageService objectStorageService,
        InventoryRepository inventoryRepository,
        ILogger<BrowserUploadService> logger)
    {
        _database = database;
        _agentRegistry = agentRegistry;
        _agentHub = agentHub;
        _objectStorageService = objectStorageService;
        _inventoryRepository = inventoryRepository;
        _logger = logger;
    }

    /// <summary>
    /// Sends every selected file to the connected NAS node, preserving successful files when another file fails.
    /// </summary>
    public async Task<IReadOnlyList<BrowserUploadResult>> UploadAsync(
        string storageNodeId,
        string targetFolderPath,
        IReadOnlyList<IFormFile> files,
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

        if (!_agentRegistry.TryGetConnectedAgent(storageNodeId, out var agent))
        {
            throw new InvalidOperationException("The selected NAS connector is not connected.");
        }

        if (!string.Equals(agent.BrowserUploadProtocol, AgentRegistration.BrowserUploadS3V1, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The connected NAS agent needs the browser-upload S3 update.");
        }

        if (!await FolderExistsAsync(storageNodeId, normalizedFolderPath, cancellationToken))
        {
            throw new InvalidOperationException("The selected folder is no longer available in the published NAS inventory.");
        }

        var connectionId = agent.ConnectionId!;

        var results = new List<BrowserUploadResult>(files.Count);

        foreach (var file in files)
        {
            string? objectKey = null;
            var fileName = Path.GetFileName(file.FileName.Replace('\\', '/'));

            try
            {
                if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or "..")
                {
                    throw new InvalidOperationException("Each uploaded file must have a file name.");
                }

                var uploadId = Guid.NewGuid().ToString("N");
                objectKey = await _objectStorageService.StoreAsync(storageNodeId, uploadId, file, fileName, cancellationToken);
                var acknowledgement = await _agentHub.Clients.Client(connectionId)
                    .InvokeAsync<BrowserUploadAcknowledgement>(
                        "ReceiveBrowserUpload",
                        new BrowserUploadMessage(
                            uploadId,
                            storageNodeId,
                            normalizedFolderPath,
                            fileName,
                            file.ContentType,
                            file.Length,
                            objectKey),
                        cancellationToken);

                if (!string.Equals(acknowledgement.UploadId, uploadId, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The NAS connector acknowledgement did not match the uploaded file.");
                }

                if (acknowledgement.SizeBytes != file.Length)
                {
                    throw new InvalidOperationException("The NAS connector saved a different number of bytes than the browser uploaded.");
                }

                await _inventoryRepository.ApplyChangeAsync(new InventoryChangePublication(
                    storageNodeId,
                    InventoryChangeKind.Upsert,
                    acknowledgement.RelativePath,
                    new InventoryFileEntry(
                        acknowledgement.RelativePath,
                        Path.GetFileName(acknowledgement.RelativePath),
                        false,
                        acknowledgement.SizeBytes,
                        acknowledgement.LastModifiedUtc),
                    null,
                    acknowledgement.CompletedUtc), cancellationToken);

                results.Add(new BrowserUploadResult(fileName, file.Length, true, acknowledgement.RelativePath, null));
                _logger.LogInformation("Browser upload {UploadId} saved to {StorageNodeId}:{RelativePath}.", uploadId, storageNodeId, acknowledgement.RelativePath);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                results.Add(new BrowserUploadResult(
                    Path.GetFileName(file.FileName),
                    file.Length,
                    false,
                    null,
                    exception.Message));
                _logger.LogWarning(exception, "Browser upload {FileName} to {StorageNodeId}:{TargetFolderPath} failed.", file.FileName, storageNodeId, normalizedFolderPath);
            }
            finally
            {
                if (objectKey is not null)
                {
                    try
                    {
                        await _objectStorageService.DeleteAsync(objectKey, CancellationToken.None);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(exception, "Could not remove temporary browser upload object {ObjectKey}.", objectKey);
                    }
                }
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
