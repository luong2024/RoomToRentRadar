using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Adapters.Inbound.WebApi.Hubs;
using RoomToRentRadar.Bootstrap;
using RoomToRentRadar.Bootstrap.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddApplicationUseCases()
    .AddOutboundAdapters(builder.Configuration, builder.Environment)
    .AddRoomDetailServices(builder.Configuration)
    .AddInboundAdapters(builder.Configuration)
    .AddProfileFeature()
    .AddFavouritesFeature()
    .AddListingReportServices()
    .AddRoomModerationServices(builder.Configuration)
    .AddSavedSearchesFeature()
    .AddPushNotificationsFeature(builder.Configuration)
    .AddRoomGalleryFeature(builder.Configuration, builder.Environment)
    .AddViewingAppointmentsFeature()
    .AddInspectionChecklistFeature()
    .AddDepositPaymentFeature(builder.Configuration, builder.Environment);

var app = builder.Build();

app.UseExceptionHandler();
// Android emulators access the development host through 10.0.2.2. Redirecting
// HTTP to the localhost development certificate changes that host and breaks the
// TLS handshake. Keep HTTPS mandatory outside Development, while allowing the
// explicitly configured HTTP development endpoint (port 49966).
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}
else
{
    var localMediaRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads", "room-media");
    Directory.CreateDirectory(localMediaRoot);

    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(localMediaRoot),
        RequestPath = LocalDiskRoomMediaStorageService.RequestPathPrefix,
        OnPrepareResponse = ctx =>
        {
            // Allow WebGL 360° viewers inside MAUI WebViews to load panorama textures.
            ctx.Context.Response.Headers.Append("Access-Control-Allow-Origin", "*");
            ctx.Context.Response.Headers.Append("Cache-Control", "public, max-age=3600");
        }
    });
}
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseMiddleware<RoomToRentRadar.Adapters.Inbound.WebApi.Middleware.LegalAcceptanceEnforcementMiddleware>();
app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat", options => options.CloseOnAuthenticationExpiration = true).RequireAuthorization();

await using (var scope = app.Services.CreateAsyncScope())
{
    var cosmosSettings = scope.ServiceProvider.GetRequiredService<IOptions<CosmosDbOptions>>().Value;
    var chatDemoPassword = app.Configuration["ChatDemo:Password"];
    var usesInMemoryCosmos = string.Equals(cosmosSettings.AccountEndpoint, "in-memory", StringComparison.OrdinalIgnoreCase);
    var seedChatDemo = app.Environment.IsDevelopment() &&
        !string.IsNullOrWhiteSpace(chatDemoPassword) && cosmosSettings.IsEmulator &&
        Uri.TryCreate(cosmosSettings.AccountEndpoint, UriKind.Absolute, out var cosmosEndpoint) && cosmosEndpoint.IsLoopback;
    try
    {
        var cosmosDbContext = scope.ServiceProvider.GetRequiredService<ICosmosDbContext>();
        await cosmosDbContext.EnsureDatabaseAndContainersAsync();

        if (!usesInMemoryCosmos)
        {
            var initializer = scope.ServiceProvider.GetRequiredService<CosmosDbInitializer>();
            await initializer.InitializeAsync(app.Environment.IsDevelopment());
        }

        if (seedChatDemo)
        {
            await ChatDemoSeed.RunAsync(scope.ServiceProvider, chatDemoPassword!, CancellationToken.None);
        }
    }
    catch (Exception ex) when (!seedChatDemo && app.Environment.IsDevelopment() && IsCosmosEmulatorConnectionException(ex))
    {
        app.Logger.LogWarning(ex, "Could not connect to Cosmos DB Emulator at startup in Development. Ensure Cosmos Emulator is running if working with real database.");
    }
    catch (Exception ex)
    {
        app.Logger.LogCritical(ex, "Cosmos DB initialization encountered a critical failure in {EnvironmentName}. Failing fast: {Message}", app.Environment.EnvironmentName, ex.Message);
        throw;
    }
}

await app.RunAsync();

static bool IsCosmosEmulatorConnectionException(Exception ex)
{
    return ex is HttpRequestException ||
           ex is System.Net.Sockets.SocketException ||
           ex.InnerException is HttpRequestException ||
           ex.InnerException is System.Net.Sockets.SocketException ||
           (ex is CosmosException ce && (ce.StatusCode == 0 || (int)ce.StatusCode >= 500)) ||
           ex.Message.Contains("Connection refused", StringComparison.OrdinalIgnoreCase);
}

public partial class Program;
