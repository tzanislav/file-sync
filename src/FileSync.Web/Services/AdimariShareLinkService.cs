using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FileSync.Web.Configuration;
using FileSync.Web.Data;
using FileSync.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FileSync.Web.Services;

/// <summary>
/// Creates public links through the existing Adimari file-sharing API for S3 objects delivered by File Sync.
/// </summary>
public sealed class AdimariShareLinkService
{
    private readonly FileSyncDbContext _database;
    private readonly S3Options _s3Options;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly BackendLogStore _logStore;
    private readonly ILogger<AdimariShareLinkService> _logger;

    public AdimariShareLinkService(
        FileSyncDbContext database,
        IOptions<S3Options> s3Options,
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        BackendLogStore logStore,
        ILogger<AdimariShareLinkService> logger)
    {
        _database = database;
        _s3Options = s3Options.Value;
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logStore = logStore;
        _logger = logger;
    }

    public async Task<ShareLinkCreationResult> CreateAsync(
        CreateShareLink command,
        string firebaseIdToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.StorageNodeId) || string.IsNullOrWhiteSpace(command.RelativePath))
        {
            return new ShareLinkCreationResult(null, "StorageNodeId and RelativePath are required.");
        }

        var file = await _database.FileEntries
            .AsNoTracking()
            .SingleOrDefaultAsync(entry =>
                entry.StorageNodeId == command.StorageNodeId &&
                entry.RelativePath == command.RelativePath &&
                entry.Exists &&
                !entry.IsDirectory,
                cancellationToken);

        if (file is null)
        {
            return new ShareLinkCreationResult(null, "The selected file is not currently available in the published inventory.");
        }

        var apiBaseUrl = _configuration["NAS_EXPLORER_SHARE_API_BASE_URL"];
        if (!Uri.TryCreate(apiBaseUrl, UriKind.Absolute, out var apiBaseUri) ||
            apiBaseUri.Scheme is not ("http" or "https"))
        {
            return new ShareLinkCreationResult(
                null,
                "Sharing is not configured. Set NAS_EXPLORER_SHARE_API_BASE_URL to the share-service backend origin.");
        }

        var shareEndpoint = new Uri(apiBaseUri, "/api/files/shares");
        var objectKey = _s3Options.BuildObjectKey(file.StorageNodeId, file.RelativePath);
        using var request = new HttpRequestMessage(HttpMethod.Post, shareEndpoint)
        {
            Content = JsonContent.Create(new { key = objectKey })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", firebaseIdToken);

        try
        {
            var client = _httpClientFactory.CreateClient(nameof(AdimariShareLinkService));
            using var response = await client.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new ShareLinkCreationResult(
                    null,
                    "The file must finish uploading to S3 before a share link can be created.");
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return new ShareLinkCreationResult(null, "Your Adimari account is not allowed to create this share link.");
            }

            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                _logger.LogWarning(
                    "Adimari rejected the share-link request for {StorageNodeId}:{RelativePath} with HTTP 400. The file may be outside Adimari's enabled share namespace.",
                    file.StorageNodeId,
                    file.RelativePath);
                return new ShareLinkCreationResult(
                    null,
                    "Sharing is not enabled for this File Sync storage namespace yet. Please ask an administrator to enable it.");
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Adimari share-link request for {StorageNodeId}:{RelativePath} returned {StatusCode}.",
                    file.StorageNodeId,
                    file.RelativePath,
                    (int)response.StatusCode);
                return new ShareLinkCreationResult(null, "The Adimari share service could not create a link right now.");
            }

            var createdShare = await response.Content.ReadFromJsonAsync<AdimariShareResponse>(cancellationToken);
            if (string.IsNullOrWhiteSpace(createdShare?.Url) ||
                !Uri.TryCreate(createdShare.Url, UriKind.Absolute, out _))
            {
                _logger.LogWarning("Adimari returned an invalid share URL for {StorageNodeId}:{RelativePath}.", file.StorageNodeId, file.RelativePath);
                return new ShareLinkCreationResult(null, "The Adimari share service returned an invalid link.");
            }

            var message = $"Created Adimari share link for {file.StorageNodeId}:{file.RelativePath}.";
            _logger.LogInformation("{Message}", message);
            _logStore.Add("Information", nameof(AdimariShareLinkService), message);
            return new ShareLinkCreationResult(new PublishedShareLink(createdShare.Url), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Adimari share service could not be reached for {StorageNodeId}:{RelativePath}.", file.StorageNodeId, file.RelativePath);
            return new ShareLinkCreationResult(null, "The Adimari share service could not be reached.");
        }
    }

    private sealed record AdimariShareResponse(string? Url);
}

public sealed record ShareLinkCreationResult(PublishedShareLink? ShareLink, string? ValidationError)
{
    public bool IsValid => ShareLink is not null && string.IsNullOrWhiteSpace(ValidationError);
}
