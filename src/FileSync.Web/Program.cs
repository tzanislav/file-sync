using FileSync.Web.Data;
using FileSync.Web.Hubs;
using FileSync.Web.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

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
builder.Services.AddSignalR();
var connectionString = builder.Configuration.GetConnectionString("FileSync")
    ?? throw new InvalidOperationException("The FileSync database connection string is required.");
builder.Services.AddDbContext<FileSyncDbContext>(options =>
    options.UseSqlite(connectionString));
builder.Services.AddSingleton<ConnectedAgentRegistry>();
builder.Services.AddSingleton<BackendLogStore>();
builder.Services.AddScoped<InventoryRepository>();
builder.Services.AddScoped<FileCatalogService>();

var app = builder.Build();

Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "App_Data"));

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<FileSyncDbContext>();
    await database.Database.EnsureCreatedAsync();
}

app.MapControllers();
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
