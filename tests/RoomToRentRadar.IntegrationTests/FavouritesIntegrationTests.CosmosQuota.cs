using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Favourites;
using RoomToRentRadar.Domain.Entities;
using RoomDetailsStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.IntegrationTests;

public partial class FavouritesIntegrationTests
{
    [Test]
    public async Task LiveCosmosEmulator_AddAndSyncWithIndependentClients_ShouldCommitOnlyOneAtLastSlot()
    {
        const string containerName = "Favourites";
        const string addRoomId = "add-room";
        const string syncRoomId = "sync-room";
        const int maxQuota = AddFavouriteUseCase.MaxFavouritesPerUser;

        using var addClient = CreateTrustedEmulatorClient();
        using var syncClient = CreateTrustedEmulatorClient();
        using var readerClient = CreateTrustedEmulatorClient();
        try
        {
            await readerClient.ReadAccountAsync().WaitAsync(TimeSpan.FromSeconds(12));
        }
        catch (Exception ex) when (IsEmulatorUnavailable(ex))
        {
            Assert.Ignore($"The local Cosmos Emulator is unavailable over trusted TLS ({ex.GetBaseException().GetType().Name}).");
            return;
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = deadline.Token;
        var databaseName = $"T061Quota-{Guid.NewGuid():N}";
        var options = new CosmosDbOptions
        {
            AccountEndpoint = LocalCosmosEmulatorEndpoint,
            AuthKey = LocalCosmosEmulatorKey,
            DatabaseName = databaseName,
            FavouritesContainerName = containerName
        };

        using var addContext = new CosmosDbContext(options, addClient);
        using var syncContext = new CosmosDbContext(options, syncClient);
        using var readerContext = new CosmosDbContext(options, readerClient);
        Assert.Multiple(() =>
        {
            Assert.That(addContext, Is.Not.SameAs(syncContext));
            Assert.That(addContext.Client, Is.Not.SameAs(syncContext.Client));
            Assert.That(readerContext.Client, Is.Not.SameAs(addContext.Client));
            Assert.That(readerContext.Client, Is.Not.SameAs(syncContext.Client));
        });

        var testDatabase = (await readerClient.CreateDatabaseAsync(databaseName, cancellationToken: token)).Database;
        try
        {
            await readerContext.EnsureFavouritesContainerAsync(token);
            await addContext.EnsureFavouritesContainerAsync(token);
            await syncContext.EnsureFavouritesContainerAsync(token);

            var userId = Guid.NewGuid();
            var partition = userId.ToString("D");
            var counterId = $"favourite-count:{partition}";
            var now = DateTimeOffset.UtcNow;
            var legacyRows = Enumerable.Range(1, maxQuota - 2)
                .Select(i => FavouriteRoom.Create(userId, $"legacy-room-{i:D3}", now.AddDays(-1)))
                .Select(favourite => CosmosBatchOperation<FavouriteDocument>.Create(
                    favourite.Id, FavouriteDocument.FromDomain(favourite)));
            foreach (var batch in legacyRows.Chunk(80))
            {
                await readerContext.Favourites.ExecuteTransactionalBatchAsync(partition, batch, token);
            }

            var readerRepo = new CosmosFavouriteRepository(readerContext);
            var adopted = await readerRepo.TryAddWithQuotaAsync(
                FavouriteRoom.Create(userId, "adopted-room", now), maxQuota, token);
            Assert.That(adopted.Status, Is.EqualTo(FavouriteAddStatus.Created));

            var physicalContainer = readerClient.GetContainer(databaseName, containerName);
            await AssertQuotaSnapshotAsync(physicalContainer, partition, counterId, maxQuota - 1, token);
            // Let each writer observe the 199-row snapshot in its own Cosmos session.
            await Task.WhenAll(
                AssertQuotaSnapshotAsync(addClient.GetContainer(databaseName, containerName), partition, counterId, maxQuota - 1, token),
                AssertQuotaSnapshotAsync(syncClient.GetContainer(databaseName, containerName), partition, counterId, maxQuota - 1, token));

            SeedRoom(addRoomId, RoomDetailsStatus.Available, isVerified: true);
            SeedRoom(syncRoomId, RoomDetailsStatus.Available, isVerified: true);

            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var addBatch = new FirstFavouriteBatchPause(
                addContext.Favourites, FavouriteRoom.BuildId(userId, addRoomId), counterId, release.Task);
            var syncBatch = new FirstFavouriteBatchPause(
                syncContext.Favourites, FavouriteRoom.BuildId(userId, syncRoomId), counterId, release.Task);
            var addRepo = new CosmosFavouriteRepository(new FavouriteBatchTestContext(addContext, addBatch));
            var syncRepo = new CosmosFavouriteRepository(new FavouriteBatchTestContext(syncContext, syncBatch));
            var add = new AddFavouriteUseCase(addRepo, _factory.RoomRepository);
            var sync = new SyncFavouritesUseCase(syncRepo, _factory.RoomRepository);

            var addTask = AddOrReturnQuotaRejectionAsync(add, userId, addRoomId, token);
            var syncTask = sync.ExecuteAsync(userId, [syncRoomId], token);
            var bothAtBatch = Task.WhenAll(addBatch.CounterEtag, syncBatch.CounterEtag);
            try
            {
                var firstToComplete = await Task.WhenAny(bothAtBatch, addTask, syncTask).WaitAsync(token);
                if (firstToComplete != bothAtBatch)
                {
                    await firstToComplete;
                    Assert.Fail("A writer finished before both reached their first Cosmos batch.");
                }

                var etags = await bothAtBatch;
                Assert.That(etags[0], Is.Not.Empty);
                Assert.That(etags[1], Is.EqualTo(etags[0]));
            }
            finally
            {
                release.TrySetResult();
            }

            await Task.WhenAll(addTask, syncTask);
            var addResult = await addTask;
            var syncResult = await syncTask;
            var winner = addResult is null ? syncRoomId : addRoomId;
            var loser = addResult is null ? addRoomId : syncRoomId;
            Assert.Multiple(() =>
            {
                Assert.That((addResult is null ? 0 : 1) + syncResult.AddedCount, Is.EqualTo(1));
                Assert.That(syncResult.TotalCount, Is.EqualTo(maxQuota));
                Assert.That(syncResult.SkippedRoomIds,
                    Is.EqualTo(syncResult.AddedCount == 1 ? Array.Empty<string>() : new[] { syncRoomId }));
            });

            var stored = await AssertQuotaSnapshotAsync(physicalContainer, partition, counterId, maxQuota, token);
            Assert.That(stored, Does.Contain(winner).And.Not.Contain(loser));
            var first = await readerRepo.GetByUserAndRoomIdAsync(userId, winner, token)
                ?? throw new AssertionException("The winning favourite is missing from the independent reader.");

            var replay = await syncRepo.TryAddWithQuotaAsync(
                FavouriteRoom.Create(userId, winner.ToUpperInvariant(), now.AddMinutes(5)), maxQuota, token);
            Assert.That(replay.Status, Is.EqualTo(FavouriteAddStatus.AlreadyExists));
            Assert.That(replay.Favourite?.CreatedAtUtc, Is.EqualTo(first.CreatedAtUtc));
            await AssertQuotaSnapshotAsync(physicalContainer, partition, counterId, maxQuota, token);

            await addRepo.RemoveAsync(userId, winner, token);
            await syncRepo.RemoveAsync(userId, winner.ToUpperInvariant(), token);
            var afterDelete = await AssertQuotaSnapshotAsync(physicalContainer, partition, counterId, maxQuota - 1, token);
            Assert.That(afterDelete, Does.Not.Contain(winner));

            var refill = await sync.ExecuteAsync(userId, [loser], token);
            Assert.That(refill.AddedCount, Is.EqualTo(1));
            var afterRefill = await AssertQuotaSnapshotAsync(physicalContainer, partition, counterId, maxQuota, token);
            Assert.That(afterRefill, Does.Contain(loser).And.Not.Contain(winner));
        }
        finally
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            await testDatabase.DeleteAsync(cancellationToken: cleanup.Token);
        }
    }

    private static CosmosClient CreateTrustedEmulatorClient() =>
        new(LocalCosmosEmulatorEndpoint, LocalCosmosEmulatorKey, new CosmosClientOptions
        {
            ConnectionMode = ConnectionMode.Gateway,
            LimitToEndpoint = true,
            RequestTimeout = TimeSpan.FromSeconds(6),
            SerializerOptions = new CosmosSerializationOptions
            {
                PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase
            }
        });

    private static bool IsEmulatorUnavailable(Exception exception) =>
        exception is TimeoutException or HttpRequestException or SocketException ||
        exception.GetBaseException() is SocketException or AuthenticationException ||
        exception is CosmosException { StatusCode: HttpStatusCode.ServiceUnavailable or HttpStatusCode.RequestTimeout };

    private static async Task<FavouriteRoomItemDto?> AddOrReturnQuotaRejectionAsync(
        AddFavouriteUseCase add, Guid userId, string roomId, CancellationToken token)
    {
        try
        {
            return await add.ExecuteAsync(userId, roomId, token);
        }
        catch (RequestValidationException ex) when (ex.Errors.ContainsKey("favourites"))
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<string>> AssertQuotaSnapshotAsync(
        Container container, string partition, string counterId, int expected, CancellationToken token)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var rows = new List<JObject>();
            using var pages = container.GetItemQueryIterator<JObject>(
                new QueryDefinition("SELECT * FROM c"),
                requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(partition) });
            while (pages.HasMoreResults)
            {
                rows.AddRange(await pages.ReadNextAsync(token));
            }

            var counters = rows.Where(row => (string?)row["id"] == counterId).ToArray();
            var favourites = rows.Where(row => (string?)row["id"] != counterId).ToArray();
            if (counters.Length == 1 && (int?)counters[0]["quotaCount"] == expected && favourites.Length == expected)
            {
                var roomIds = favourites.Select(row => (string?)row["roomId"]
                    ?? throw new AssertionException("A favourite document has no roomId.")).ToList();
                Assert.Multiple(() =>
                {
                    Assert.That((string?)counters[0]["userId"], Is.EqualTo(partition));
                    Assert.That(favourites.All(row => (string?)row["userId"] == partition), Is.True);
                    Assert.That(roomIds, Is.Unique);
                });
                return roomIds;
            }

            await Task.Delay(250, token);
        }

        throw new AssertionException($"The independent Cosmos reader did not observe {expected} favourites and a matching quota counter.");
    }

    private sealed class FavouriteBatchTestContext(
        CosmosDbContext inner, ICosmosContainer<FavouriteDocument> favourites) : ICosmosDbContext
    {
        public ICosmosContainer<UserDocument> Users => inner.Users;
        public ICosmosContainer<RefreshTokenDocument> RefreshTokens => inner.RefreshTokens;
        public ICosmosContainer<EmailIndexDocument> EmailIndex => inner.EmailIndex;
        public ICosmosContainer<ExternalLoginIndexDocument> ExternalLoginIndex => inner.ExternalLoginIndex;
        public ICosmosContainer<UserProfileDocument> UserProfiles => inner.UserProfiles;
        public ICosmosContainer<FavouriteDocument> Favourites => favourites;
        public ICosmosContainer<RoomPhotoDocument> RoomPhotos => inner.RoomPhotos;
        public ICosmosContainer<ChatDocument> Chat => inner.Chat;

        public ICosmosContainer<SavedSearchDocument> SavedSearches => inner.SavedSearches;
        public ICosmosContainer<SavedSearchAlertRecordDocument> SavedSearchAlerts => inner.SavedSearchAlerts;
        public ICosmosContainer<PushDeviceDocument> PushDevices => inner.PushDevices;
        public ICosmosContainer<UserNotificationSettingsDocument> UserNotificationSettings => inner.UserNotificationSettings;
        public ICosmosContainer<RoomHouseRulesDocument> HouseRules => inner.HouseRules;
        public ICosmosContainer<ListingReportDocument> ListingReports => inner.ListingReports;
        public ICosmosContainer<InspectionChecklistDocument> InspectionChecklists => inner.InspectionChecklists;
        public ICosmosContainer<TermsAcceptanceDocument> TermsAcceptances => inner.TermsAcceptances;
        public Container? RoomsContainer => inner.RoomsContainer;
        public Task EnsureDatabaseAndContainersAsync(CancellationToken token = default) => inner.EnsureDatabaseAndContainersAsync(token);
        public ICosmosContainer<RentalConfirmationDocument> RentalConfirmations => inner.RentalConfirmations;
        public Task EnsureFavouritesContainerAsync(CancellationToken token = default) => inner.EnsureFavouritesContainerAsync(token);
        public Task EnsureChatContainerAsync(CancellationToken token = default) => inner.EnsureChatContainerAsync(token);
        public Task EnsureRoomPhotosContainerAsync(CancellationToken token = default) => inner.EnsureRoomPhotosContainerAsync(token);
        public Task EnsureSavedSearchesContainersAsync(CancellationToken token = default) => inner.EnsureSavedSearchesContainersAsync(token);
        public Task EnsureNotificationsContainersAsync(CancellationToken token = default) => inner.EnsureNotificationsContainersAsync(token);
        public void Dispose() { }
    }

    private sealed class FirstFavouriteBatchPause(
        ICosmosContainer<FavouriteDocument> inner, string favouriteId, string counterId, Task release) : ICosmosContainer<FavouriteDocument>
    {
        private readonly TaskCompletionSource<string> _counterEtag = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _paused;
        public Task<string> CounterEtag => _counterEtag.Task;

        public Task<FavouriteDocument> CreateItemAsync(FavouriteDocument item, string partitionKey, CancellationToken token) =>
            inner.CreateItemAsync(item, partitionKey, token);

        public Task<FavouriteDocument> UpsertItemAsync(FavouriteDocument item, string partitionKey, CancellationToken token) =>
            inner.UpsertItemAsync(item, partitionKey, token);

        public Task<FavouriteDocument> ReplaceItemAsync(FavouriteDocument item, string id, string partitionKey, string? etag, CancellationToken token) =>
            inner.ReplaceItemAsync(item, id, partitionKey, etag, token);

        public Task<FavouriteDocument?> ReadItemAsync(string id, string partitionKey, CancellationToken token) =>
            inner.ReadItemAsync(id, partitionKey, token);

        public Task DeleteItemAsync(string id, string partitionKey, CancellationToken token) =>
            inner.DeleteItemAsync(id, partitionKey, token);

        public async Task ExecuteTransactionalBatchAsync(
            string partitionKey, IReadOnlyList<CosmosBatchOperation<FavouriteDocument>> operations, CancellationToken token)
        {
            if (operations.Any(operation => operation.Type == CosmosBatchOperationType.Create && operation.Id == favouriteId) &&
                Interlocked.Exchange(ref _paused, 1) == 0)
            {
                var counter = operations.Single(operation => operation.Type == CosmosBatchOperationType.Replace && operation.Id == counterId);
                _counterEtag.SetResult(counter.IfMatchEtag ?? string.Empty);
                await release.WaitAsync(token);
            }

            await inner.ExecuteTransactionalBatchAsync(partitionKey, operations, token);
        }

        public Task<IReadOnlyList<FavouriteDocument>> QueryAsync(CosmosReadQuery<FavouriteDocument> query, CancellationToken token) =>
            inner.QueryAsync(query, token);

        public Task<int> CountAsync(CosmosReadQuery<FavouriteDocument> query, CancellationToken token) =>
            inner.CountAsync(query, token);

        public Task<IReadOnlyList<FavouriteDocument>> QueryAsync(QueryDefinition queryDefinition, CancellationToken token) =>
            inner.QueryAsync(queryDefinition, token);

        public Task ExecuteBatchAsync(string partitionKey, IReadOnlyList<CosmosBatchOperation<FavouriteDocument>> operations, CancellationToken token) =>
            inner.ExecuteBatchAsync(partitionKey, operations, token);
    }
}
