using FileSync.Web.Configuration;
using FileSync.Web.Data;
using FileSync.Web.Hubs;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Http.Features;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Keep Kestrel aligned with the multipart limit below; otherwise its smaller default rejects
// high-resolution photo batches before the upload controller can stream them to staging storage.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1024L * 1024 * 1024);

var firebaseProjectId = builder.Configuration["FIREBASE_PROJECT_ID"];

if (string.IsNullOrWhiteSpace(firebaseProjectId))
{
    throw new InvalidOperationException(
        "The FIREBASE_PROJECT_ID environment variable is required to protect browser API access.");
}

var connectorKey = builder.Configuration["NAS_EXPLORER_CONNECTOR_KEY"];

if (string.IsNullOrWhiteSpace(connectorKey))
{
    throw new InvalidOperationException(
        "The NAS_EXPLORER_CONNECTOR_KEY environment variable is required to start the web backend.");
}

// Local S3 overrides stay outside source control. Process environment values remain
// the final override so the development launcher can load them from .env.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff 'UTC' ";
    options.UseUtcTimestamp = true;
    options.SingleLine = true;
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = $"https://securetoken.google.com/{firebaseProjectId}";
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = $"https://securetoken.google.com/{firebaseProjectId}",
            ValidateAudience = true,
            ValidAudience = firebaseProjectId,
            ValidateLifetime = true,
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("FirebaseUser", policy =>
    {
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
        policy.RequireAuthenticatedUser();
    });
});

var allowedBrowserOrigins = GetAllowedBrowserOrigins(builder.Configuration["FILE_SYNC_ALLOWED_ORIGINS"]);
builder.Services.AddCors(options =>
{
    options.AddPolicy("FileSyncBrowser", policy =>
    {
        if (allowedBrowserOrigins.Length > 0)
        {
            policy.WithOrigins(allowedBrowserOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});
// A bounded 500-entry scan batch can exceed SignalR's 32 KiB default when it contains
// long NAS paths. This remains far below a complete-catalog snapshot while supporting
// the scan protocol's configured batch size.
builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 2 * 1024 * 1024);
// Phones commonly select several high-resolution photos in one request. Keep the server-side limit
// explicit and comfortably above the framework default while files are streamed to temporary S3 storage.
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = 1024L * 1024 * 1024);
var connectionString = builder.Configuration.GetConnectionString("FileSync")
    ?? throw new InvalidOperationException("The FileSync database connection string is required.");
builder.Services.AddDbContext<FileSyncDbContext>(options =>
    options.UseSqlite(connectionString));
builder.Services.AddOptions<S3Options>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        configuration.GetSection(S3Options.SectionName).Bind(options);
        options.AccessKeyId ??= configuration["NAS_EXPLORER_AWS_ACCESS_KEY_ID"];
        options.SecretAccessKey ??= configuration["NAS_EXPLORER_AWS_SECRET_ACCESS_KEY"];
        options.Region ??= configuration["NAS_EXPLORER_AWS_REGION"];
        options.BucketName ??= configuration["NAS_EXPLORER_BUCKET_NAME"];
        options.KeyPrefix = string.IsNullOrWhiteSpace(options.KeyPrefix)
            ? configuration["NAS_EXPLORER_S3_PREFIX"] ?? string.Empty
            : options.KeyPrefix;
    });
builder.Services.AddSingleton<ConnectedAgentRegistry>();
builder.Services.AddSingleton(new ConnectorAuthenticationService(connectorKey));
builder.Services.AddSingleton<BackendLogStore>();
builder.Services.AddSingleton<InventoryWriteGate>();
builder.Services.AddScoped<InventoryRepository>();
builder.Services.AddScoped<FileCatalogService>();
builder.Services.AddScoped<FileRequestService>();
builder.Services.AddScoped<BrowserUploadService>();
builder.Services.AddScoped<BrowserUploadObjectStorageService>();
builder.Services.AddScoped<S3ObjectDownloadService>();
builder.Services.AddHttpClient(nameof(AdimariShareLinkService));
builder.Services.AddScoped<AdimariShareLinkService>();
builder.Services.AddScoped<DevelopmentCatalogSeedService>();

var app = builder.Build();

Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "App_Data"));

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<FileSyncDbContext>();
    var hasLegacyDevelopmentSchema = await DevelopmentDatabaseInitializer.InitializeAsync(database);

    if (hasLegacyDevelopmentSchema)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Database");
        logger.LogWarning("The development database uses the legacy EnsureCreated schema. Rebuild it with POST /api/development/reset-database?rebuildSchema=true before using catalog paging.");
    }
    else
    {
        var updatedSortKeyCount = await CatalogSortKeyBackfill.ApplyAsync(database);

        if (updatedSortKeyCount > 0)
        {
            var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Database");
            logger.LogInformation("Rebuilt natural catalog sort keys for {UpdatedSortKeyCount} entries.", updatedSortKeyCount);
        }
    }
}

app.UseCors("FileSyncBrowser");
app.UseAuthentication();
app.UseAuthorization();

// The browser-facing catalog, delivery, and diagnostic APIs require a Firebase user.
// The NAS connector hub deliberately keeps its existing connector-key registration flow.
app.MapControllers().RequireAuthorization("FirebaseUser");
app.MapHub<AgentHub>("/hubs/agent");

var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
var backendLogStore = app.Services.GetRequiredService<BackendLogStore>();
app.Lifetime.ApplicationStarted.Register(() =>
{
    const string message = "File Sync web backend started and is waiting for NAS Agent connections.";
    startupLogger.LogInformation(message);
    backendLogStore.Add("Information", "Startup", message);
});
app.Lifetime.ApplicationStopping.Register(() =>
{
    const string message = "File Sync web backend is stopping.";
    startupLogger.LogInformation(message);
    backendLogStore.Add("Information", "Startup", message);
});

app.Run();

static string[] GetAllowedBrowserOrigins(string? configuredOrigins)
{
    if (string.IsNullOrWhiteSpace(configuredOrigins))
    {
        return ["http://localhost:5173"];
    }

    return configuredOrigins
        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(origin =>
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var parsedOrigin) ||
                parsedOrigin.Scheme is not ("http" or "https") ||
                !string.Equals(origin, parsedOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"FILE_SYNC_ALLOWED_ORIGINS must contain HTTP(S) origins without paths: {origin}");
            }

            return parsedOrigin.GetLeftPart(UriPartial.Authority);
        })
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
}
