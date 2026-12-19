using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.BackgroundJobs;
using RoomToRentRadar.Api.Binders;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Api.Errors;
using RoomToRentRadar.Api.Hubs;
using RoomToRentRadar.Api.Middlewares;
using RoomToRentRadar.Api.Security;
using RoomToRentRadar.Application;
using RoomToRentRadar.Datastore.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Infrastructure;
using RoomToRentRadar.Infrastructure.Adapters.Ai;
using RoomToRentRadar.Infrastructure.Adapters.Mail;
using RoomToRentRadar.Infrastructure.Adapters.Media;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Infrastructure.Adapters.Push;
using RoomToRentRadar.Infrastructure.Adapters.Routing;
using RoomToRentRadar.Infrastructure.Adapters.Security;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json",
    optional: true,
    reloadOnChange: true);

// ===== 1. Controllers & JSON =====
builder.Services.AddControllers(options =>
    {
        // US04: ?roomTypes=MiniApartment,WholeHouse (OpenAPI style: form, explode: false).
        options.ModelBinderProviders.Insert(0, new RoomTypesModelBinderProvider());
    })
    .AddJsonOptions(options =>
    {
        // ADR-012: enums are serialized as strings ("Available", "MiniApartment"); numbers are still accepted on input.
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserContextPort, HttpContextUserContextAdapter>();

// ADR-012 / system-architecture §7.2: framework-generated 400s (model binding) must use the same
// problem+json shape as domain validation errors, with a stable errorCode and an `errors` map.
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = ValidationProblemResponseFactory.Create;
    // MVC-produced 4xx (e.g. 415, bare 404) must go through the status-code pages path to get a stable errorCode.
    options.SuppressMapClientErrors = true;
});

// ===== 2. Datastore =====
// ADR-002: SQLite is the only datastore (the CosmosDb provider is frozen).
var sqliteSettings = builder.Configuration.GetSection(SqliteSettings.SectionName).Get<SqliteSettings>() ?? new SqliteSettings();
sqliteSettings.SeedDemoRooms = builder.Configuration.GetValue<bool?>("Sqlite:SeedDemoRooms")
    ?? builder.Environment.IsDevelopment(); // H4: demo seed only for local development
sqliteSettings.SeedExtendedDemoData = builder.Configuration.GetValue<bool?>("Sqlite:SeedExtendedDemoData")
    ?? builder.Environment.IsDevelopment();
sqliteSettings.SeedAccounts = SeedAccountsLoader.Load(
    builder.Configuration,
    builder.Environment.IsDevelopment(),
    new Pbkdf2PasswordHasherAdapter());
// T00.10: demo photos exist in Development only and are served straight from the committed folder.
var seedMediaPath = Path.Combine(builder.Environment.ContentRootPath, SeedPhotoLoader.FolderName);
var seedPhotosRequested = builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("DemoData:SeedPhotos");
// The images stay in the project folder; a run from the build output has none and simply seeds no photos.
var seedDemoPhotos = seedPhotosRequested
    && Directory.Exists(Path.Combine(seedMediaPath, SeedPhotoLoader.ImagesFolderName));
if (seedDemoPhotos)
{
    sqliteSettings.SeedPhotos = SeedPhotoLoader.Load(seedMediaPath);
}

builder.Services.AddSqliteDatastore(sqliteSettings);

// ===== 3. Application =====
var pushSettings = builder.Configuration.GetSection(PushSettings.SectionName).Get<PushSettings>()
    ?? new PushSettings();
if (pushSettings.MatcherLookbackMinutes > 0)
{
    builder.Services.AddSingleton(new AlertSweepOptions(TimeSpan.FromMinutes(pushSettings.MatcherLookbackMinutes)));
}

builder.Services.AddApplicationServices();

// ===== 4. Infrastructure =====
var jwtSettings = builder.Configuration.GetSection(JwtSettings.SectionName).Get<JwtSettings>() ?? new JwtSettings();
if (string.IsNullOrWhiteSpace(jwtSettings.SigningKey))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException("CRITICAL: JWT SigningKey must be configured in Production/Staging environments.");
    }

    Console.WriteLine("DEVELOPMENT WARNING: No JWT SigningKey was configured. Generating ephemeral in-memory signing key.");
    jwtSettings.SigningKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}

var googleAuthSettings = builder.Configuration.GetSection(GoogleAuthSettings.SectionName).Get<GoogleAuthSettings>()
    ?? new GoogleAuthSettings();
var useMockGoogleAuth = builder.Configuration.GetValue("GoogleAuth:UseMockVerifier", defaultValue: false);
if (useMockGoogleAuth && !builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("CRITICAL: Mock Google auth verifier is strictly prohibited outside the Development environment.");
}

if (!useMockGoogleAuth && !googleAuthSettings.AllowedClientIds.Any(id => !string.IsNullOrWhiteSpace(id)))
{
    Console.WriteLine("WARNING: GoogleAuth:AllowedClientIds is empty; Google Sign-In tokens will be rejected (fail-closed) until configured.");
}

var mediaSettings = builder.Configuration.GetSection(MediaSettings.SectionName).Get<MediaSettings>()
    ?? new MediaSettings();

var routingSettings = builder.Configuration.GetSection(RoutingSettings.SectionName).Get<RoutingSettings>()
    ?? new RoutingSettings();
var useMockRouting = builder.Configuration.GetValue("Routing:UseMock", defaultValue: false);
if (useMockRouting && !builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("CRITICAL: Mock routing adapter is strictly prohibited outside the Development environment.");
}

if (!useMockRouting && string.IsNullOrWhiteSpace(routingSettings.OpenRouteServiceApiKey))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException("CRITICAL: Routing:OpenRouteServiceApiKey must be configured in Production/Staging environments.");
    }

    Console.WriteLine("DEVELOPMENT WARNING: No Routing:OpenRouteServiceApiKey configured; routing requests will return straight-line fallback.");
}

if (!useMockRouting)
{
    var timeoutSeconds = routingSettings.TimeoutSeconds > 0
        ? routingSettings.TimeoutSeconds
        : RoutingSettings.DefaultTimeoutSeconds;
    var clientTimeout = TimeSpan.FromSeconds(timeoutSeconds + 2);
    builder.Services.AddHttpClient<ITravelTimePort, OpenRouteServiceTravelTimeAdapter>(client =>
    {
        client.Timeout = clientTimeout;
    });
    builder.Services.AddHttpClient<IDirectionsPort, OpenRouteServiceDirectionsAdapter>(client =>
    {
        client.Timeout = clientTimeout;
    });
}

var useMockPush = builder.Configuration.GetValue("Push:UseMock", defaultValue: false);
if (useMockPush && !builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException("CRITICAL: Mock push adapter is strictly prohibited outside the Development environment.");
}

if (!useMockPush && string.IsNullOrWhiteSpace(pushSettings.FirebaseCredentialsPath))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "CRITICAL: Push:FirebaseCredentialsPath must be configured in Production/Staging environments.");
    }

    Console.WriteLine("DEVELOPMENT WARNING: No Push:FirebaseCredentialsPath configured; FCM pushes will fail unless Push:UseMock is enabled.");
}

var mailSettings = builder.Configuration.GetSection(MailSettings.SectionName).Get<MailSettings>()
    ?? new MailSettings();
if (!mailSettings.IsConfigured)
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "CRITICAL: Mail SMTP settings (Mail:SmtpHost, Mail:SmtpPort, Mail:Username, Mail:Password, Mail:FromAddress) must be configured in Production/Staging environments.");
    }

    Console.WriteLine("DEVELOPMENT WARNING: Mail SMTP settings are incomplete; email verification sends will fail with 503 EMAIL_DELIVERY_FAILED until configured in appsettings.Development.local.json.");
}

var aiAssistantSettings = builder.Configuration.GetSection(AiAssistantSettings.SectionName).Get<AiAssistantSettings>()
    ?? new AiAssistantSettings();
aiAssistantSettings.ValidateForEnvironment(builder.Environment.IsDevelopment());

var paymentSettings = builder.Configuration.GetSection(PaymentSettings.SectionName).Get<PaymentSettings>()
    ?? new PaymentSettings();
paymentSettings.ValidateForEnvironment(builder.Environment.IsDevelopment());
if (builder.Environment.IsDevelopment() && !paymentSettings.IsConfigured)
{
    Console.WriteLine(
        "DEVELOPMENT WARNING: Payment provider is not configured; payment checkout/lookup will return 503 PAYMENT_PROVIDER_UNAVAILABLE until Payments:* keys are set.");
}

if (!aiAssistantSettings.IsMockProvider)
{
    var aiTimeout = TimeSpan.FromSeconds(aiAssistantSettings.TimeoutSeconds);
    if (string.Equals(aiAssistantSettings.Provider?.Trim(), AiAssistantSettings.GeminiProvider, StringComparison.OrdinalIgnoreCase))
    {
        builder.Services.AddHttpClient<IAiAssistantProviderPort, GeminiAiAssistantProviderAdapter>(client =>
        {
            client.Timeout = aiTimeout;
        });
    }
    else if (string.Equals(aiAssistantSettings.Provider?.Trim(), AiAssistantSettings.OpenAiCompatibleProvider, StringComparison.OrdinalIgnoreCase))
    {
        builder.Services.AddHttpClient<IAiAssistantProviderPort, OpenAiCompatibleAiAssistantProviderAdapter>(client =>
        {
            client.Timeout = aiTimeout;
        });
    }
}

builder.Services.AddInfrastructure(
    jwtSettings,
    mediaSettings: mediaSettings,
    useMockRouting: useMockRouting,
    routingSettings: routingSettings,
    useMockPush: useMockPush,
    pushSettings: pushSettings,
    useMockGoogleAuth: useMockGoogleAuth,
    googleAuthSettings: googleAuthSettings,
    mailSettings: mailSettings,
    aiAssistantSettings: aiAssistantSettings,
    paymentSettings: paymentSettings);

// ADR-009 / T14.2: replace default no-op realtime notifier with SignalR ChatHub delivery.
builder.Services.AddSingleton<ChatConnectionTracker>();
builder.Services.Replace(ServiceDescriptor.Singleton<IRealtimeNotifierPort, SignalRRealtimeNotifierAdapter>());

// BR-MED-03: hourly sweep of uploads that were never attached to a listing.
builder.Services.AddHostedService<PhotoCleanupService>();
// BR-MED-03 / ADR-008: hourly disk ↔ DB reconciliation of orphan media files.
builder.Services.AddHostedService<MediaReconciliationService>();
// BR-ALR-02..06 / ADR-010: event-driven + 5-min sweep saved-search alert matcher.
builder.Services.AddHostedService<AlertMatcherService>();

// ===== 5. Authentication & authorization =====
var signingKeyBytes = Encoding.UTF8.GetBytes(jwtSettings.SigningKey);
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtSettings.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
            NameClaimType = "sub",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.Zero
        };
        // ADR-009: SignalR WebSockets/SSE deliver the JWT via ?access_token=... on /hubs/chat.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) &&
                    context.HttpContext.Request.Path.StartsWithSegments("/hubs/chat"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(AuthorizationPolicies.ConfigurePolicies);

// BR-DIR-03: 10 directions requests per minute per authenticated user -> 429 RATE_LIMITED.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.ContentType = "application/problem+json";
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too Many Requests",
            Detail = "Rate limit exceeded. Please try again shortly.",
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["errorCode"] = ProblemCodes.RateLimited;
        await JsonSerializer.SerializeAsync(response.Body, problem, cancellationToken: ct);
    };
    options.AddPolicy("directions", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserRateLimitKey(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    // BR-CHT-05: 30 chat messages per minute per authenticated user -> 429 RATE_LIMITED.
    options.AddPolicy("chat", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserRateLimitKey(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    // NFR-05 / BR-AUTH-09 (T13.10): 15 email OTP register/verify/resend requests per minute per client IP -> 429 RATE_LIMITED.
    options.AddPolicy("auth-otp", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    // ADR-016 §8 / D7: 60 payment requests per minute per authenticated user (fallback IP) -> 429 RATE_LIMITED.
    options.AddPolicy("payments", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetUserRateLimitKey(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = paymentSettings.RateLimitPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    // BR-PAY-09: 60 SePay IPN requests per minute per remote IP -> 429 RATE_LIMITED.
    options.AddPolicy("payments-webhook", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = paymentSettings.WebhookRateLimitPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

static string GetUserRateLimitKey(HttpContext httpContext) =>
    httpContext.User.FindFirst("sub")?.Value
        ?? httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? httpContext.Connection.RemoteIpAddress?.ToString()
        ?? "anonymous";

// ===== 6. Request pipeline =====
var app = builder.Build();

if (seedPhotosRequested && !seedDemoPhotos)
{
    app.Logger.LogWarning(
        "DemoData:SeedPhotos is on but '{SeedMediaPath}' has no images; demo rooms get no photos. Run the API with 'dotnet run'.",
        seedMediaPath);
}

app.UseMiddleware<ProblemDetailsMiddleware>();
// 401/403/404/415 produced without a body (auth challenge, unknown route, unsupported media type) become problem+json with a stable errorCode.
app.UseStatusCodePages(StatusCodeProblemPages.WriteAsync);

if (seedDemoPhotos)
{
    // Only the images: the manifest and credits next to them are not published.
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(Path.Combine(seedMediaPath, SeedPhotoLoader.ImagesFolderName)),
        RequestPath = SeedPhotoLoader.RequestPath
    });
}

// ADR-008 / system-architecture §6.1: uploaded photos are served as immutable, year-long cacheable files.
var mediaRootPath = Path.GetFullPath(
    string.IsNullOrWhiteSpace(mediaSettings.RootPath) ? "media" : mediaSettings.RootPath);
Directory.CreateDirectory(mediaRootPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(mediaRootPath),
    RequestPath = "/media",
    OnPrepareResponse = context =>
        context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable"
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseMiddleware<AuditLoggingMiddleware>();

app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat");
app.MapGet("/api/health", () => Results.Ok(new { Status = "Healthy", Service = "RoomToRentRadar.Api" }));

app.Run();

// Cho phép test project (WebApplicationFactory<Program>) tham chiếu entry point của API.
public partial class Program { }
