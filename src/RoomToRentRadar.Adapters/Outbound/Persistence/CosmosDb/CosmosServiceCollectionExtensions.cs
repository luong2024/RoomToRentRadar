namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;

using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Caching;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

public static class CosmosServiceCollectionExtensions
{
    public static IServiceCollection AddCosmosDbPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<CosmosDbOptions>(configuration.GetSection(CosmosDbOptions.SectionName));

        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<CosmosDbOptions>>().Value;
            var authKey = !string.IsNullOrWhiteSpace(settings.AuthKey)
                ? settings.AuthKey
                : settings.AuthKeyOrResourceToken;
            if (string.IsNullOrWhiteSpace(settings.AccountEndpoint) || string.IsNullOrWhiteSpace(authKey))
            {
                throw new InvalidOperationException("CosmosDb:AccountEndpoint and CosmosDb:AuthKey (or AuthKeyOrResourceToken) are required.");
            }

            var options = new CosmosClientOptions
            {
                ConnectionMode = string.Equals(settings.ConnectionMode, "Gateway", StringComparison.OrdinalIgnoreCase)
                    ? ConnectionMode.Gateway
                    : ConnectionMode.Direct
            };
            if (settings.IsEmulator)
            {
                var isLocalEndpoint = Uri.TryCreate(settings.AccountEndpoint, UriKind.Absolute, out var endpointUri) &&
                                      (endpointUri.IsLoopback ||
                                       string.Equals(endpointUri.Host, "localhost", StringComparison.OrdinalIgnoreCase));

                if (!isLocalEndpoint)
                {
                    throw new InvalidOperationException(
                        $"Cosmos DB 'IsEmulator' configuration is strictly allowed only for local loopback endpoints (e.g., localhost). " +
                        $"Configured endpoint '{settings.AccountEndpoint}' is not a local endpoint, and TLS certificate bypass has been blocked.");
                }

                options.HttpClientFactory = () => new HttpClient(new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
                });
            }

            return new CosmosClient(settings.AccountEndpoint, authKey, options);
        });

        services.AddScoped<CosmosRoomListingRepository>(serviceProvider => new CosmosRoomListingRepository(
            serviceProvider.GetRequiredService<CosmosClient>(),
            serviceProvider.GetRequiredService<IOptions<CosmosDbOptions>>(),
            serviceProvider.GetRequiredService<ILogger<CosmosRoomListingRepository>>()));
        services.AddScoped<IRoomListingRepository>(serviceProvider => serviceProvider.GetRequiredService<CosmosRoomListingRepository>());
        services.AddScoped<IRoomListingSpatialSearch>(serviceProvider => serviceProvider.GetRequiredService<CosmosRoomListingRepository>());
        services.AddScoped<ICampusRepository, CosmosCampusRepository>();
        services.AddScoped<CosmosDbInitializer>();
        if (string.Equals(configuration["CosmosDb:AccountEndpoint"], "in-memory", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IRoomListingVisibilityWriter>(sp => new InMemoryListingVisibilityWriter(
                sp.GetService<InMemoryRoomRepository>(),
                sp.GetService<IInMemoryRoomListingProjectionSink>()));
        }
        else
        {
            services.AddScoped<IRoomListingVisibilityWriter>(sp => sp.GetRequiredService<CosmosRoomListingRepository>());
            services.AddHostedService<RoomProjectionReconciliationService>();
        }

        return services;
    }

    public static IServiceCollection AddCachingAdapters(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddSingleton<ICacheService, MemoryCacheService>();
        return services;
    }

    private sealed class InMemoryListingVisibilityWriter : IRoomListingVisibilityWriter
    {
        private readonly InMemoryRoomRepository? _roomRepository;
        private readonly IInMemoryRoomListingProjectionSink? _projectionSink;

        public InMemoryListingVisibilityWriter(
            InMemoryRoomRepository? roomRepository = null,
            IInMemoryRoomListingProjectionSink? projectionSink = null)
        {
            _roomRepository = roomRepository;
            _projectionSink = projectionSink;
        }

        public async Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default)
        {
            if (_projectionSink is null || string.IsNullOrWhiteSpace(roomId))
            {
                return [];
            }

            var maxVersion = _roomRepository?.GetProjectionVersion(roomId);
            return await _projectionSink.HideAsync(roomId, maxVersion, cancellationToken);
        }

        public async Task<IReadOnlyList<string>> PublishAsync(Room room, Guid? syncId = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(room);

            var current = _roomRepository?.GetSnapshotById(room.Id) ?? room;
            if (!current.IsDisplayable ||
                current.IsRemoved ||
                (_roomRepository is not null && _roomRepository.IsRemovedTombstone(current.Id)) ||
                (_roomRepository is not null && syncId.HasValue && current.PendingSyncId != syncId.Value))
            {
                return [];
            }

            var sequence = _roomRepository?.GetOrAllocateSyncSequence(current.Id, syncId) ?? 1;
            if (_projectionSink is not null && RoomListing.TryCreateFromRoom(current) is { } listing)
            {
                await _projectionSink.UpsertAsync(listing, sequence, cancellationToken);
            }

            if (_roomRepository is not null && !_roomRepository.TryStampProjectionVersion(current.Id, syncId, sequence))
            {
                var latest = _roomRepository.GetSnapshotById(current.Id);
                if ((latest is null || !latest.IsDisplayable) && _projectionSink is not null)
                {
                    if (latest?.ModerationStatus == Domain.Enums.ModerationStatus.Removed ||
                        _roomRepository.IsRemovedTombstone(current.Id))
                    {
                        await _projectionSink.HideRemovedAsync(
                            current.Id,
                            latest?.CampusId ?? current.CampusId,
                            sequence,
                            cancellationToken);
                    }
                    else
                    {
                        await _projectionSink.HideAsync(current.Id, sequence, cancellationToken);
                    }
                }
            }

            return !string.IsNullOrWhiteSpace(current.CampusId)
                ? [current.CampusId.Trim()]
                : [];
        }

        public Task CompletePublicationSyncAsync(string roomId, Guid? syncId, CancellationToken cancellationToken = default)
        {
            if (syncId.HasValue)
            {
                _roomRepository?.TryCompleteModerationSync(roomId, syncId.Value);
            }

            return Task.CompletedTask;
        }

        public Task CompleteVisibilitySyncAsync(string roomId, Guid? syncId, CancellationToken cancellationToken = default)
        {
            if (syncId.HasValue)
            {
                _roomRepository?.TryCompleteModerationSync(roomId, syncId.Value);
            }

            return Task.CompletedTask;
        }
    }
}
