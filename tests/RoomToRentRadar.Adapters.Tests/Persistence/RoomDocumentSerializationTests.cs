using Newtonsoft.Json;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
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
}
