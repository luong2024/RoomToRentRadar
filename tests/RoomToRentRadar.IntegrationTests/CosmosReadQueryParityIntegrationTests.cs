using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class CosmosReadQueryParityIntegrationTests
{
    private const string LocalCosmosEmulatorEndpoint = "https://localhost:8081";
    private const string LocalCosmosEmulatorKey = "C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==";

    [Test]
    public async Task LiveCosmosEmulator_ParityAndRequestCharge_ShouldMatchInMemoryEvaluator()
    {
        var dbName = $"RoomToRentRadarDb_Parity_{Guid.NewGuid():N}"[..36];
        using var cosmosClient = new CosmosClient(LocalCosmosEmulatorEndpoint, LocalCosmosEmulatorKey, new CosmosClientOptions
        {
            ConnectionMode = ConnectionMode.Gateway,
            LimitToEndpoint = true,
            RequestTimeout = TimeSpan.FromSeconds(6),
            SerializerOptions = new CosmosSerializationOptions
            {
                PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase
            }
        });

        try
        {
            await cosmosClient.ReadAccountAsync().WaitAsync(TimeSpan.FromSeconds(12));
        }
        catch (Exception ex) when (IsEmulatorUnavailableOrUntrustedTls(ex))
        {
            Assert.Ignore($"Cosmos DB Emulator unavailable or TLS validation blocked ({ex.GetBaseException().GetType().Name}): {ex.GetBaseException().Message}");
            return;
        }

        var options = new CosmosDbOptions
        {
            AccountEndpoint = LocalCosmosEmulatorEndpoint,
            AuthKey = LocalCosmosEmulatorKey,
            DatabaseName = dbName
        };

        using var cosmosDb = new CosmosDbContext(options, cosmosClient);
        using var inMemoryDb = CosmosDbContext.CreateInMemory();

        try
        {
            await cosmosDb.EnsureDatabaseAndContainersAsync();
            await cosmosDb.EnsureFavouritesContainerAsync();
            await cosmosDb.EnsureRoomPhotosContainerAsync();

            // 1. Favourites parity + single-partition RU measurement
            var userId = Guid.NewGuid();
            var pk = userId.ToString("D");
            var cosmosFavRepo = new CosmosFavouriteRepository(cosmosDb);
            var inMemoryFavRepo = new CosmosFavouriteRepository(inMemoryDb);

            var fav1 = FavouriteRoom.Create(userId, "room-b", DateTimeOffset.UtcNow.AddMinutes(-2));
            var fav2 = FavouriteRoom.Create(userId, "room-a", DateTimeOffset.UtcNow.AddMinutes(-1));
            await cosmosFavRepo.AddIfNotExistsAsync(fav1);
            await cosmosFavRepo.AddIfNotExistsAsync(fav2);
            await inMemoryFavRepo.AddIfNotExistsAsync(fav1);
            await inMemoryFavRepo.AddIfNotExistsAsync(fav2);

            var cosmosFavs = await cosmosFavRepo.GetByUserIdAsync(userId);
            var inMemoryFavs = await inMemoryFavRepo.GetByUserIdAsync(userId);
            Assert.That(cosmosFavs.Select(i => i.RoomId), Is.EqualTo(inMemoryFavs.Select(i => i.RoomId)));

            // 2. RoomPhotos parity (including legacy doc without documentType/isDeleted, null documentType, gallery-state)
            var roomId = "room-parity-1";
            var uploader = Guid.NewGuid().ToString("D");
            var rawActive = JObject.Parse($$"""
                {
                  "id": "p-active",
                  "roomId": "{{roomId}}",
                  "documentType": "photo",
                  "isDeleted": false,
                  "displayOrder": 2,
                  "uploadedByUserId": "{{uploader}}",
                  "uploadedAtUtc": "2026-11-20T10:02:00+00:00"
                }
                """);
            var rawLegacy = JObject.Parse($$"""
                {
                  "id": "p-legacy",
                  "roomId": "{{roomId}}",
                  "uploadedByUserId": "{{uploader}}",
                  "uploadedAtUtc": "2026-11-20T10:01:00+00:00"
                }
                """);
            var rawNullDocType = JObject.Parse($$"""
                {
                  "id": "p-null",
                  "roomId": "{{roomId}}",
                  "documentType": null,
                  "isDeleted": false,
                  "displayOrder": 0,
                  "uploadedByUserId": "{{uploader}}"
                }
                """);
            var rawState = JObject.Parse($$"""
                {
                  "id": "__gallery_state__:{{roomId}}",
                  "roomId": "{{roomId}}",
                  "documentType": "gallery-state",
                  "photoCount": 2
                }
                """);

            var physPhotos = cosmosClient.GetContainer(dbName, options.RoomPhotosContainerName);
            var inMemPhotos = (InMemoryCosmosContainer<RoomPhotoDocument>)inMemoryDb.RoomPhotos;
            foreach (var raw in new[] { rawActive, rawLegacy, rawNullDocType, rawState })
            {
                await physPhotos.CreateItemAsync(raw, new PartitionKey(roomId));
                inMemPhotos.SeedRawJson(raw["id"]!.Value<string>()!, roomId, raw.ToString());
            }

            var cosmosPhotoRepo = new CosmosRoomPhotoRepository(cosmosDb);
            var inMemoryPhotoRepo = new CosmosRoomPhotoRepository(inMemoryDb);
            var cosmosPhotos = await cosmosPhotoRepo.GetByRoomIdAsync(roomId);
            var inMemoryPhotos = await inMemoryPhotoRepo.GetByRoomIdAsync(roomId);
            Assert.That(cosmosPhotos.Select(p => p.Id), Is.EqualTo(inMemoryPhotos.Select(p => p.Id)));

            // 3. Measure RU for Favourites single-partition query
            var physFavs = cosmosClient.GetContainer(dbName, options.FavouritesContainerName);
            var favSql = new QueryDefinition("SELECT * FROM c WHERE c.userId = @userId ORDER BY c.createdAtUtc DESC, c.roomId ASC")
                .WithParameter("@userId", pk);
            using var iterator = physFavs.GetItemQueryIterator<JObject>(
                favSql,
                requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(pk) });

            double totalRu = 0;
            while (iterator.HasMoreResults)
            {
                var page = await iterator.ReadNextAsync();
                totalRu += page.RequestCharge;
            }

            TestContext.Out.WriteLine($"Favourites single-partition query RU: {totalRu:F2}");
            Assert.That(totalRu, Is.GreaterThan(0));
        }
        finally
        {
            try
            {
                await cosmosClient.GetDatabase(dbName).DeleteAsync();
            }
            catch
            {
                // Ignore cleanup failures
            }
        }
    }

    private static bool IsEmulatorUnavailableOrUntrustedTls(Exception exception) =>
        exception is TimeoutException or HttpRequestException or SocketException ||
        exception.GetBaseException() is SocketException or AuthenticationException ||
        exception is CosmosException { StatusCode: 0 or HttpStatusCode.ServiceUnavailable or HttpStatusCode.RequestTimeout };
}
