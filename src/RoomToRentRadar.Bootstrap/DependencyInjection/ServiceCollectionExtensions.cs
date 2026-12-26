using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authentication;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Adapters.Inbound.WebApi.Middleware;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Adapters.Outbound.AdministrativeDivisions;
using RoomToRentRadar.Adapters.Outbound.Authentication;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Routing;
using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Adapters.Outbound.Terms;
using RoomToRentRadar.Adapters.Outbound.Realtime;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Application.UseCases.Authentication;
using RoomToRentRadar.Application.UseCases.Terms;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.UseCases.RoomListings;
using RoomToRentRadar.Application.UseCases.Chat;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;

namespace RoomToRentRadar.Bootstrap.DependencyInjection;

/// <summary>
/// Composition root registrations connecting Application ports to Inbound and Outbound adapters.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationUseCases(this IServiceCollection services)
    {
        services.AddRoomSearchComponents();
        services.AddScoped<GetRoomListingsUseCase>();
        services.AddScoped<IGetRoomListingsUseCase>(sp => sp.GetRequiredService<GetRoomListingsUseCase>());
        services.AddScoped<IRoomListingCacheInvalidator, RoomListingCacheInvalidator>();
        services.AddScoped<IGetRoomDetailsUseCase, GetRoomDetailsUseCase>();
        services.AddScoped<ISearchRoomsUseCase>(RoomDetailServiceRegistration.CreateRoomSearchUseCase);
        services.AddScoped<ISearchRoomsInPolygonUseCase, SearchRoomsInPolygonUseCase>();
        services.AddScoped<IRoutingService, RoutingService>();
        services.AddScoped<IGetListingCoordinatesUseCase, GetListingCoordinatesUseCase>();
        services.TryAddScoped<ILandlordRoomReader>(sp =>
            sp.GetRequiredService<IRoomRepository>() as ILandlordRoomReader
            ?? throw new InvalidOperationException("Configured IRoomRepository does not implement ILandlordRoomReader."));
        services.AddScoped<IGetLandlordListingsUseCase, GetLandlordListingsUseCase>();
        services.AddScoped<IGetLandlordListingDetailUseCase, GetLandlordListingDetailUseCase>();
        services.AddScoped<ICreateListingUseCase, CreateListingUseCase>();
        services.AddScoped<IUpdateListingUseCase, UpdateListingUseCase>();
        services.AddScoped<IUnpublishListingUseCase, UnpublishListingUseCase>();
        services.AddScoped<IPublishListingUseCase, PublishListingUseCase>();
        services.AddScoped<ISelectListingCoverUseCase, SelectListingCoverUseCase>();
        services.AddScoped<IListingGallerySyncService, ListingGallerySyncService>();
        services.AddScoped(sp => new RoomDetailsMapper(sp.GetRequiredService<IAdministrativeDivisionCatalog>()));
        services.TryAddSingleton(_ => new ListingValidationOptions());
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<RentalConfirmationService>();
        services.AddScoped<RentalReviewerResolver>();
        services.AddScoped<RentalAssignmentReconciler>();
        services.AddScoped<RentalReviewService>();
        services.AddScoped<IRegisterUserUseCase, RegisterUserUseCase>();
        services.AddScoped<ILoginWithEmailUseCase, LoginWithEmailUseCase>();
        services.AddScoped<ILoginWithGoogleUseCase, LoginWithGoogleUseCase>();
        services.AddScoped<IRefreshSessionUseCase, RefreshSessionUseCase>();
        services.AddScoped<ILogoutUseCase, LogoutUseCase>();
        services.AddScoped<IGetCurrentTermsUseCase, GetCurrentTermsUseCase>();
        services.AddScoped<IGetMyTermsStatusUseCase, GetMyTermsStatusUseCase>();
        services.AddScoped<IAcceptTermsUseCase, AcceptTermsUseCase>();
        services.AddScoped<IAccountSecurityValidator, AccountSecurityValidator>();
        services.AddScoped<DeleteConversationUseCase>();
        services.AddScoped<ICreateConversationUseCase, CreateConversationUseCase>();
        services.AddScoped<IGetConversationsUseCase, GetConversationsUseCase>();
        services.AddScoped<IGetConversationDetailUseCase, GetConversationDetailUseCase>();
        services.AddScoped<IGetMessagesUseCase, GetMessagesUseCase>();
        services.AddScoped<ISendMessageUseCase, SendMessageUseCase>();
        services.AddScoped<IMarkConversationAsReadUseCase, MarkConversationAsReadUseCase>();
        services.AddScoped<IGetUnreadCountUseCase, GetUnreadCountUseCase>();
        return services;
    }

    public static IServiceCollection AddOutboundAdapters(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment? environment = null)
    {
        services.AddCachingAdapters();
        services.AddSingleton<InMemoryListingImageStorageService>();
        services.AddScoped<IListingImageStorageService>(sp =>
        {
            var resolvedEnvironment = environment ?? sp.GetService<IHostEnvironment>();
            var hasExplicitConnectionString = !string.IsNullOrWhiteSpace(
                configuration["ListingImageStorage:ConnectionString"] ?? configuration["AzureStorage:ConnectionString"]);
            var provider = configuration["ListingImageStorage:Provider"];
            var isDevOrTest = resolvedEnvironment is not null &&
                (resolvedEnvironment.IsDevelopment() ||
                 resolvedEnvironment.IsEnvironment("Test") ||
                 resolvedEnvironment.IsEnvironment("Testing"));

            if (!hasExplicitConnectionString &&
                isDevOrTest &&
                string.Equals(provider, "InMemory", StringComparison.OrdinalIgnoreCase))
            {
                return sp.GetRequiredService<InMemoryListingImageStorageService>();
            }

            return new ListingImageStorageService(configuration, resolvedEnvironment);
        });
        services.AddCosmosDbPersistence(configuration);
        services
            .AddOptions<RoutingOptions>()
            .Bind(configuration.GetSection(RoutingOptions.SectionName))
            .Validate(IsSupportedRoutingBaseUrl, "Routing:BaseUrl must be an absolute HTTP(S) URL.")
            .Validate(options => options.TimeoutSeconds is >= 1 and <= 120, "Routing:TimeoutSeconds must be between 1 and 120.")
            .ValidateOnStart();
        services.AddHttpClient<IRoutingProvider, OsrmRoutingProvider>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<RoutingOptions>>().Value;
            client.BaseAddress = CreateRoutingBaseAddress(options.BaseUrl);
            client.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
        services
            .AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateOnStart();

        services
            .AddOptions<GoogleAuthOptions>()
            .Bind(configuration.GetSection(GoogleAuthOptions.SectionName));

        services.AddSingleton<IValidateOptions<TermsOptions>>(sp =>
        {
            var resolvedEnvironment = environment ?? sp.GetService<IHostEnvironment>();
            return new TermsOptionsValidator(allowHttpLocalhost: resolvedEnvironment?.IsDevelopment() ?? false);
        });
        services
            .AddOptions<TermsOptions>()
            .Bind(configuration.GetSection(TermsOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<ITermsProvider, ConfiguredTermsProvider>();

        services.AddSingleton<ICosmosDbContext>(sp =>
        {
            var cosmosOptions = sp.GetRequiredService<IOptions<CosmosDbOptions>>().Value;
            return string.Equals(cosmosOptions.AccountEndpoint, "in-memory", StringComparison.OrdinalIgnoreCase)
                ? new CosmosDbContext(cosmosOptions)
                : new CosmosDbContext(cosmosOptions, sp.GetRequiredService<Microsoft.Azure.Cosmos.CosmosClient>());
        });
        services.AddScoped<CosmosUnitOfWork>();
        services.AddScoped<ICosmosUnitOfWork>(sp => sp.GetRequiredService<CosmosUnitOfWork>());
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<CosmosUnitOfWork>());
        services.AddScoped<IUserRepository, CosmosUserRepository>();
        services.AddScoped<IUserReader>(sp => sp.GetRequiredService<IUserRepository>());
        services.AddScoped<ITermsAcceptanceRepository, CosmosTermsAcceptanceRepository>();
        services.AddScoped<IRefreshTokenRepository, CosmosRefreshTokenRepository>();
        services.AddScoped<CosmosRentalConfirmationRepository>();
        services.AddScoped<IRentalConfirmationRepository>(sp => sp.GetRequiredService<CosmosRentalConfirmationRepository>());
        services.AddScoped<IRentalReviewRepository>(sp => sp.GetRequiredService<CosmosRentalConfirmationRepository>());
        services.AddOptions<RentalConfirmationRoutingOptions>()
            .Bind(configuration.GetSection(RentalConfirmationRoutingOptions.SectionName));
        services.AddSingleton<IRentalProviderContactDirectory, ConfiguredRentalProviderContactDirectory>();
        services.AddSingleton<IRentalContractStorage, AzureRentalContractStorage>();
        services.AddHostedService<RentalContractCleanupService>();
        services.AddHostedService<RentalAssignmentReconciliationService>();
        services.AddScoped<CosmosChatRepository>();
        services.AddScoped<IConversationRepository>(sp => sp.GetRequiredService<CosmosChatRepository>());
        services.AddScoped<IMessageRepository>(sp => sp.GetRequiredService<CosmosChatRepository>());
        services.TryAddScoped<IRoomPhotoRepository, CosmosRoomPhotoRepository>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddSingleton<IGoogleIdentityVerifier, GoogleIdentityVerifier>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddScoped<IChatRealtimeService, SignalRChatRealtimeService>();
        services.AddSingleton<IAdministrativeDivisionCatalog, VietnamAdministrativeDivisionCatalog>();
        return services;
    }

    public static IServiceCollection AddInboundAdapters(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        services.AddProblemDetails();
        services.AddSignalR();
        services.AddExceptionHandler<GlobalExceptionHandler>();

        if (configuration is not null)
        {
            services
                .AddOptions<RateLimitingOptions>()
                .Bind(configuration.GetSection(RateLimitingOptions.SectionName));
            services.AddSingleton(_ =>
            {
                var options = new ListingValidationOptions();
                configuration.GetSection(ListingValidationOptions.SectionName).Bind(options);
                return options;
            });
        }
        else
        {
            services.AddOptions<RateLimitingOptions>();
        }

        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, JwtBearerOptionsSetup>();

        services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer();

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.AuthenticatedUser, policy =>
                policy.RequireAuthenticatedUser())
            .AddPolicy(AuthorizationPolicies.VerifiedChatUser, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(AuthorizationPolicies.Roles.Student, AuthorizationPolicies.Roles.Landlord)
                      .RequireClaim(AuthClaimTypes.IsVerified, "true"))
            .AddPolicy(AuthorizationPolicies.StudentOnly, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(AuthorizationPolicies.Roles.Student))
            .AddPolicy(AuthorizationPolicies.LandlordOnly, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(AuthorizationPolicies.Roles.Landlord))
            .AddPolicy(AuthorizationPolicies.AdminOnly, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(AuthorizationPolicies.Roles.Admin));

        services.AddRateLimiter(limiterOptions =>
        {
            limiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiterOptions.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too Many Requests",
                    Detail = "Rate limit exceeded. Please try again later.",
                    Instance = context.HttpContext.Request.Path
                };

                await context.HttpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
            };

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.Authentication,
                options => (options.AuthPermitLimit, options.AuthWindowSeconds, 30, 60));

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.Routing,
                options => (options.RoutingPermitLimit, options.RoutingWindowSeconds, 60, 60));

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.Chat,
                options => (options.ChatPermitLimit, options.ChatWindowSeconds, 30, 60));

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.ListingReports,
                options => (options.ListingReportPermitLimit, options.ListingReportWindowSeconds, 10, 60),
                httpContext =>
                {
                    var userId = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                        ?? httpContext.User.FindFirst("sub")?.Value;
                    return !string.IsNullOrWhiteSpace(userId)
                        ? $"user:{userId}"
                        : httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client";
                });

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.ViewingAppointments,
                options => (options.ViewingAppointmentPermitLimit, options.ViewingAppointmentWindowSeconds, 30, 60),
                httpContext =>
                {
                    var userId = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                        ?? httpContext.User.FindFirst("sub")?.Value;
                    return !string.IsNullOrWhiteSpace(userId)
                        ? $"user:{userId}"
                        : httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client";
                });

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.RentalConfirmations,
                options => (options.RentalConfirmationPermitLimit, options.RentalConfirmationWindowSeconds, 5, 60),
                httpContext =>
                {
                    var claim = httpContext.User.FindFirst("sub")?.Value
                        ?? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                    return Guid.TryParse(claim, out var userId) && userId != Guid.Empty
                        ? $"user:{userId:N}"
                        : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client"}";
                });

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.HouseRules,
                options => (options.HouseRulesPermitLimit, options.HouseRulesWindowSeconds, 30, 60),
                httpContext =>
                {
                    var claim = httpContext.User.FindFirst("sub")?.Value
                        ?? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                    return Guid.TryParse(claim, out var userId) && userId != Guid.Empty
                        ? $"user:{userId:N}"
                        : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client"}";
                });

            AddFixedWindowPolicy(
                limiterOptions,
                RateLimitingPolicies.Terms,
                options => (options.TermsPermitLimit, options.TermsWindowSeconds, 60, 60),
                httpContext =>
                {
                    var claim = httpContext.User.FindFirst("sub")?.Value
                        ?? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                    return Guid.TryParse(claim, out var userId) && userId != Guid.Empty
                        ? $"user:{userId:N}"
                        : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client"}";
                });
        });

        services
            .AddControllers()
            .AddApplicationPart(typeof(HealthController).Assembly);

        return services;
    }

    private static void AddFixedWindowPolicy(
        Microsoft.AspNetCore.RateLimiting.RateLimiterOptions limiterOptions,
        string policyName,
        Func<RateLimitingOptions, (int PermitLimit, int WindowSeconds, int DefaultPermitLimit, int DefaultWindowSeconds)> selector,
        Func<HttpContext, string>? partitionKeySelector = null)
    {
        limiterOptions.AddPolicy(policyName, httpContext =>
        {
            var rateOptions = httpContext.RequestServices
                .GetRequiredService<IOptions<RateLimitingOptions>>()
                .Value;

            var (rawPermitLimit, rawWindowSeconds, defaultPermitLimit, defaultWindowSeconds) = selector(rateOptions);
            var permitLimit = rawPermitLimit > 0 ? rawPermitLimit : defaultPermitLimit;
            var windowSeconds = rawWindowSeconds > 0 ? rawWindowSeconds : defaultWindowSeconds;
            var partitionKey = partitionKeySelector is not null
                ? partitionKeySelector(httpContext)
                : httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-client";

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromSeconds(windowSeconds),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });
    }

    private static bool IsSupportedRoutingBaseUrl(RoutingOptions options) =>
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseUri) &&
        (baseUri.Scheme == Uri.UriSchemeHttp || baseUri.Scheme == Uri.UriSchemeHttps);

    private static Uri CreateRoutingBaseAddress(string baseUrl)
    {
        var baseUri = new Uri(baseUrl, UriKind.Absolute);
        return baseUri.AbsolutePath.EndsWith("/", StringComparison.Ordinal)
            ? baseUri
            : new Uri($"{baseUri.GetLeftPart(UriPartial.Path)}/", UriKind.Absolute);
    }
}
