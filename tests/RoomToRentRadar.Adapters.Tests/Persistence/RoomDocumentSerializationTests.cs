using Microsoft.Azure.Cosmos;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class RoomDocumentSerializationTests
{
    [Test]
    public void LegacyDocumentWithoutExtendedFields_DeserializesWithNullExtendedFieldsAndNoFakeDefaults()
    {
        const string legacyJson = """
            {
              "id": "legacy-room-1",
              "campusId": "campus-ictu",
              "title": "Legacy room",
              "description": "Old description",
              "price": 1800000,
              "area": 20.0,
              "address": "Old street",
              "imageUrls": ["https://cdn.example/1.jpg"],
              "isVerified": true,
              "status": 0,
              "deposit": 1000000,
              "roomType": "BoardingRoom",
              "amenities": ["wifi"],
              "landlordPhone": "0987654321",
              "latitude": 21.585,
              "longitude": 105.807
            }
            """;

        var document = JsonConvert.DeserializeObject<RoomDocument>(legacyJson)!;
        var domain = document.ToDomain();

        Assert.Multiple(() =>
        {
            Assert.That(domain.Id, Is.EqualTo("legacy-room-1"));
            Assert.That(domain.LandlordPhone, Is.EqualTo("0987654321"));
            Assert.That(domain.Amenities, Is.EqualTo(new[] { "wifi" }));
            Assert.That(domain.AvailableRoomCount, Is.Null);
            Assert.That(domain.MaxOccupants, Is.Null);
            Assert.That(domain.AvailableFrom, Is.Null);
            Assert.That(domain.RentalFees, Is.Null);
            Assert.That(domain.AdministrativeAddress, Is.Null);
            Assert.That(domain.ContactInformation, Is.Null);
            Assert.That(domain.Facilities, Is.Null);
            Assert.That(domain.RentalRules, Is.Null);
        });
    }

    [Test]
    public void FullRoomDocument_RoundTripSerializationAndExplicitNullClearing_PersistsAccurately()
    {
        var room = new Room
        {
            Id = "room-ext-1",
            CampusId = "campus-ictu",
            Title = "Extended room",
            Description = "Details",
            Price = 2500000m,
            Deposit = 2500000m,
            Area = 25.5,
            RoomType = "BoardingRoom",
            Amenities = [AmenityCatalog.Codes.AirConditioner, AmenityCatalog.Codes.Wifi],
            AvailableRoomCount = 0,
            MaxOccupants = 2,
            AvailableFrom = new DateOnly(2026, 12, 20),
            RentalFees = RentalFees.Create(
                electricityFee: UtilityFee.Create(UtilityFeeKind.Electricity, 3500m, FeeBillingType.PerKwh, "electricityFee"),
                waterFee: UtilityFee.Create(UtilityFeeKind.Water, 0m, FeeBillingType.IncludedInRent, "waterFee"),
                otherFees: [AdditionalFee.Create("Cleaning", 30000m, FeeBillingType.PerRoomPerMonth)]),
            AdministrativeAddress = AdministrativeAddress.Create("01", "00004", "10 Main Street"),
            Address = "10 Main Street, Phường Ba Đình, Thành phố Hà Nội",
            ContactInformation = ContactInformation.Create("Landlord A", "0901234567", "0901234567", LandlordType.Owner),
            LandlordPhone = "0901234567",
            Facilities = RoomFacilities.Create(FacilityAccessType.Shared, FacilityAccessType.Private, FacilityAccessType.Private, FacilityAccessType.None),
            RentalRules = RentalRules.Create(
                AccessHoursType.Curfew, new TimeOnly(23, 0),
                livesWithLandlord: false, allowsPets: false, allowsCooking: true,
                VisitorPolicy.Conditional, "No overnight",
                TenantGenderPreference.Any, 3, 1, true)
        };

        var json = JsonConvert.SerializeObject(RoomDocument.FromDomain(room));
        var roundTripped = JsonConvert.DeserializeObject<RoomDocument>(json)!.ToDomain();

        Assert.Multiple(() =>
        {
            Assert.That(roundTripped.AvailableRoomCount, Is.Zero);
            Assert.That(roundTripped.MaxOccupants, Is.EqualTo(2));
            Assert.That(roundTripped.AvailableFrom, Is.EqualTo(new DateOnly(2026, 12, 20)));
            Assert.That(roundTripped.RentalFees!.ElectricityFee!.Amount, Is.EqualTo(3500m));
            Assert.That(roundTripped.RentalFees.WaterFee!.BillingType, Is.EqualTo(FeeBillingType.IncludedInRent));
            Assert.That(roundTripped.RentalFees.OtherFees, Has.Count.EqualTo(1));
            Assert.That(roundTripped.AdministrativeAddress!.ProvinceCode, Is.EqualTo("01"));
            Assert.That(roundTripped.AdministrativeAddress.WardCode, Is.EqualTo("00004"));
            Assert.That(roundTripped.ContactInformation!.ContactZalo, Is.EqualTo("0901234567"));
            Assert.That(roundTripped.Facilities!.ParkingType, Is.EqualTo(FacilityAccessType.None));
            Assert.That(roundTripped.RentalRules!.AllowsPets, Is.False);
            Assert.That(roundTripped.RentalRules.CurfewTime, Is.EqualTo(new TimeOnly(23, 0)));
        });

        // Explicit null clearing in Cosmos document serialization.
        roundTripped.UpdateAvailability(1, 2, null);
        roundTripped.UpdateRentalFees(null);
        roundTripped.UpdateContactInformation(ContactInformation.Create("Landlord A", "0901234567", null, LandlordType.Owner));

        var clearedJson = JsonConvert.SerializeObject(RoomDocument.FromDomain(roundTripped));
        var reloaded = JsonConvert.DeserializeObject<RoomDocument>(clearedJson)!.ToDomain();

        Assert.Multiple(() =>
        {
            Assert.That(clearedJson, Does.Not.Contain("availableFrom"));
            Assert.That(clearedJson, Does.Not.Contain("rentalFees"));
            Assert.That(clearedJson, Does.Not.Contain("contactZalo"));
            Assert.That(reloaded.AvailableFrom, Is.Null);
            Assert.That(reloaded.RentalFees, Is.Null);
            Assert.That(reloaded.ContactInformation!.ContactZalo, Is.Null);
        });
    }

    [Test]
    public void MergeListingFields_PreservesExtendedDetailOnlyFields()
    {
        var existingDetail = RoomDocument.FromDomain(new Room
        {
            Id = "room-sync-1",
            CampusId = "campus-ictu",
            Title = "Old title",
            Price = 2000000m,
            Area = 20,
            Address = "10 Street",
            AvailableRoomCount = 2,
            MaxOccupants = 3,
            ContactInformation = ContactInformation.Create("Host", "0901234567", null, LandlordType.Owner),
            Facilities = RoomFacilities.Create(FacilityAccessType.Shared, FacilityAccessType.Private, FacilityAccessType.Private, FacilityAccessType.Shared)
        });

        var listing = new RoomListingDocument
        {
            Id = "room-sync-1",
            CampusId = "campus-ictu",
            Title = "Synced title",
            Description = "Synced desc",
            MonthlyRentAmount = 2200000m,
            AreaSquareMeters = 22,
            Address = "10 Street",
            Latitude = 21.5,
            Longitude = 105.8,
            Status = 0,
            VerificationStatus = 2
        };

        var merged = RoomDocument.MergeListingFields(listing, existingDetail);

        Assert.Multiple(() =>
        {
            Assert.That(merged.Title, Is.EqualTo("Synced title"));
            Assert.That(merged.AvailableRoomCount, Is.EqualTo(2));
            Assert.That(merged.MaxOccupants, Is.EqualTo(3));
            Assert.That(merged.ContactInformation!.ContactName, Is.EqualTo("Host"));
            Assert.That(merged.Facilities!.BathroomType, Is.EqualTo("Private"));
        });
    }

    [Test]
    public async Task InMemoryRoomRepository_ClonePreservesAllExtendedFields()
    {
        var repo = new InMemoryRoomRepository();
        var room = new Room
        {
            Id = "mem-1",
            Title = "Room",
            Address = "Addr",
            Price = 1000000m,
            Area = 15,
            AvailableRoomCount = 0,
            MaxOccupants = 1,
            AvailableFrom = new DateOnly(2026, 12, 31),
            AdministrativeAddress = AdministrativeAddress.Create("19", "01840", "10 Street"),
            ContactInformation = ContactInformation.Create("Host", "0901234567", null, LandlordType.Broker),
            Facilities = RoomFacilities.Create(FacilityAccessType.None, FacilityAccessType.Private, FacilityAccessType.Shared, FacilityAccessType.Private),
            RentalRules = RentalRules.Create(AccessHoursType.Unrestricted, livesWithLandlord: false, allowsPets: false)
        };

        await repo.CreateAsync(room);
        var fetched = await repo.GetByIdAsync("mem-1");
        var snapshot = repo.GetSnapshotById("mem-1");

        Assert.Multiple(() =>
        {
            Assert.That(fetched!.AvailableRoomCount, Is.Zero);
            Assert.That(snapshot!.AdministrativeAddress!.WardCode, Is.EqualTo("01840"));
            Assert.That(snapshot.ContactInformation!.LandlordType, Is.EqualTo(LandlordType.Broker));
            Assert.That(snapshot.Facilities!.KitchenType, Is.EqualTo(FacilityAccessType.Shared));
            Assert.That(snapshot.RentalRules!.AllowsPets, Is.False);
        });
    }

    [Test]
    public void LegacyDocumentWithPreValidationValuesAndExtraProperties_ReadsSafelyWithoutCrashingOrFabricatingDefaults()
    {
        const string legacyJson = """
            {
              "id": "legacy-pre-t088",
              "campusId": "campus-ictu",
              "title": "Legacy room with pre-T08.8 data",
              "description": null,
              "price": 1800000,
              "area": 18.5,
              "address": "Old District Address",
              "imageUrls": null,
              "amenities": null,
              "houseRules": null,
              "isVerified": true,
              "status": 0,
              "roomType": "BoardingRoom",
              "landlordPhone": "0208-385-1234",
              "rentalFees": {
                "electricityFee": { "amount": 3500.5, "billingType": "perKwh" },
                "waterFee": { "amount": 100000, "billingType": "UnknownLegacyUnit" },
                "otherFees": [
                  { "name": "Service", "amount": 12500.75, "billingType": "perMonth" }
                ]
              },
              "administrativeAddress": {
                "provinceCode": "19",
                "wardCode": "",
                "streetAddress": "10 Old Road"
              },
              "contactInformation": {
                "contactName": "Old Host",
                "contactPhone": "0208-385-1234",
                "landlordType": "owner"
              },
              "facilities": {
                "washingMachineType": "shared",
                "bathroomType": "private",
                "parkingType": "LegacyUnsupported"
              },
              "rentalRules": {
                "accessHoursType": "curfew",
                "curfewTime": null,
                "minimumLeaseMonths": 2,
                "paymentCycleMonths": 2,
                "visitorPolicy": "conditional",
                "visitorConditions": null
              },
              "legacyDistrictCode": "164",
              "legacyOwnerNote": "Do not delete this field",
              "_ts": 1700000000,
              "_rid": "rid-legacy-1"
            }
            """;

        var document = JsonConvert.DeserializeObject<RoomDocument>(legacyJson)!;
        var domain = document.ToDomain();

        Assert.Multiple(() =>
        {
            Assert.That(domain.Id, Is.EqualTo("legacy-pre-t088"));
            Assert.That(domain.Description, Is.EqualTo(string.Empty));
            Assert.That(domain.ImageUrls, Is.Empty);
            Assert.That(domain.Amenities, Is.Empty);
            Assert.That(domain.HouseRules, Is.Empty);
            Assert.That(domain.RentalFees!.ElectricityFee!.Amount, Is.EqualTo(3500.5m));
            Assert.That(domain.RentalFees.ElectricityFee.BillingType, Is.EqualTo(FeeBillingType.PerKwh));
            Assert.That(domain.RentalFees.WaterFee, Is.Null);
            Assert.That(domain.RentalFees.OtherFees, Has.Count.EqualTo(1));
            Assert.That(domain.RentalFees.OtherFees[0].Amount, Is.EqualTo(12500.75m));
            Assert.That(domain.AdministrativeAddress!.ProvinceCode, Is.EqualTo("19"));
            Assert.That(domain.AdministrativeAddress.WardCode, Is.EqualTo(string.Empty));
            Assert.That(domain.ContactInformation!.ContactPhone, Is.EqualTo("0208-385-1234"));
            Assert.That(domain.ContactInformation.LandlordType, Is.EqualTo(LandlordType.Owner));
            Assert.That(domain.Facilities!.WashingMachineType, Is.EqualTo(FacilityAccessType.Shared));
            Assert.That(domain.Facilities.BathroomType, Is.EqualTo(FacilityAccessType.Private));
            Assert.That(domain.Facilities.ParkingType, Is.Null);
            Assert.That(domain.RentalRules!.AccessHoursType, Is.EqualTo(AccessHoursType.Curfew));
            Assert.That(domain.RentalRules.CurfewTime, Is.Null);
            Assert.That(domain.RentalRules.MinimumLeaseMonths, Is.EqualTo(2));
            Assert.That(domain.RentalRules.PaymentCycleMonths, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task CosmosRoomRepositoryUpdateAsync_PreservesUnmappedLegacyPropertiesAndExcludesSystemMetadata()
    {
        const string storedJson = """
            {
              "id": "legacy-preserve-1",
              "campusId": "campus-ictu",
              "title": "Original legacy title",
              "description": "Original desc",
              "price": 1800000,
              "area": 20.0,
              "address": "Old address",
              "imageUrls": ["https://cdn.example/1.jpg", "https://cdn.example/2.jpg", "https://cdn.example/3.jpg"],
              "isVerified": false,
              "isPublished": true,
              "status": 0,
              "roomType": "BoardingRoom",
              "landlordId": "c95a1a7d-9727-4db3-a2a4-637c99c8dba6",
              "legacyDistrictCode": "164",
              "customLegacyBag": { "tier": "gold", "version": 1 },
              "_etag": "\"etag-1\"",
              "_ts": 1700000000,
              "_rid": "rid-1",
              "_self": "dbs/1/colls/1/docs/1",
              "_attachments": "attachments/"
            }
            """;

        var storedDocument = JsonConvert.DeserializeObject<RoomDocument>(storedJson)!;
        var domainRoom = storedDocument.ToDomain();
        domainRoom.Title = "Updated legacy title";

        RoomDocument? replacedDocument = null;
        var readResponse = new Mock<ItemResponse<RoomDocument>>();
        readResponse.Setup(r => r.Resource).Returns(storedDocument);
        readResponse.Setup(r => r.ETag).Returns("\"etag-1\"");

        var replaceResponse = new Mock<ItemResponse<RoomDocument>>();
        replaceResponse.Setup(r => r.ETag).Returns("\"etag-2\"");
        replaceResponse.Setup(r => r.Resource).Returns(() => replacedDocument!);

        var container = new Mock<Container>();
        container
            .Setup(c => c.ReadItemAsync<RoomDocument>("legacy-preserve-1", new PartitionKey("legacy-preserve-1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(readResponse.Object);
        container
            .Setup(c => c.ReplaceItemAsync(
                It.IsAny<RoomDocument>(),
                "legacy-preserve-1",
                new PartitionKey("legacy-preserve-1"),
                It.IsAny<ItemRequestOptions>(),
                It.IsAny<CancellationToken>()))
            .Callback<RoomDocument, string, PartitionKey?, ItemRequestOptions?, CancellationToken>((doc, _, _, _, _) => replacedDocument = doc)
            .ReturnsAsync(replaceResponse.Object);

        var repository = new CosmosRoomRepository(container.Object);
        await repository.UpdateAsync(domainRoom);

        Assert.That(replacedDocument, Is.Not.Null);
        var serialized = JObject.Parse(JsonConvert.SerializeObject(replacedDocument!));
        Assert.Multiple(() =>
        {
            Assert.That((string?)serialized["title"], Is.EqualTo("Updated legacy title"));
            Assert.That((string?)serialized["legacyDistrictCode"], Is.EqualTo("164"));
            Assert.That((string?)serialized["customLegacyBag"]?["tier"], Is.EqualTo("gold"));
            Assert.That(serialized.ContainsKey("_ts"), Is.False);
            Assert.That(serialized.ContainsKey("_rid"), Is.False);
            Assert.That(serialized.ContainsKey("_self"), Is.False);
            Assert.That(serialized.ContainsKey("_attachments"), Is.False);
        });
    }
}
