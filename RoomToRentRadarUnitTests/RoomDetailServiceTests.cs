using System.Net;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class RoomDetailServiceTests
{
    [Test]
    public void RoomDetailApiDto_WhenBackendReturnsNewFields_DeserializesJson()
    {
        const string json = """{"availableRoomCount":0,"maxOccupants":4,"availableFrom":"2026-12-20","rentalFees":{"electricityFee":{"amount":3500,"billingType":"PerKwh"},"otherFees":[]},"facilities":{"kitchenType":"Private"},"rentalRules":{"allowsPets":false},"contactInformation":{"contactName":"Ngoc","contactPhone":"***","contactZalo":null,"landlordType":"Owner"}}""";
        var dto = System.Text.Json.JsonSerializer.Deserialize<RoomDetailApiDto>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Multiple(() =>
        {
            Assert.That(dto!.AvailableRoomCount, Is.Zero);
            Assert.That(dto.MaxOccupants, Is.EqualTo(4));
            Assert.That(dto.RentalFees!.ElectricityFee!.Amount, Is.EqualTo(3500));
            Assert.That(dto.Facilities!.KitchenType, Is.EqualTo("Private"));
            Assert.That(dto.RentalRules!.AllowsPets, Is.False);
            Assert.That(dto.ContactInformation!.ContactPhone, Is.EqualTo("***"));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenAdditionalListingFactsExist_MapsAndDisplaysProvidedValues()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1", Status = "Available", AvailableRoomCount = 0, MaxOccupants = 3, AvailableFrom = "2026-12-20",
            RentalFees = new RentalFeesApiDto { ElectricityFee = new UtilityFeeApiDto { Amount = 3500, BillingType = "PerKwh" }, WaterFee = new UtilityFeeApiDto { BillingType = "Free" }, OtherFees = [new AdditionalFeeApiDto { Name = "Dịch vụ", Amount = 50000, BillingType = "PerMonth" }] },
            Facilities = new RoomFacilitiesApiDto { WashingMachineType = "Shared", KitchenType = "None" },
            RentalRules = new RentalRulesApiDto { AllowsPets = false, AllowsCooking = true, MinimumLeaseMonths = 6 },
            ContactInformation = new ContactInformationApiDto { ContactName = "Ngọc", ContactPhone = "***", ContactZalo = null, LandlordType = "Owner" }
        }));

        var room = await service.GetRoomDetailAsync("room-1");
        var vietnamese = LocalizationResourceManager.Instance.IsVietnamese;

        Assert.Multiple(() =>
        {
            Assert.That(room!.LandlordName, Is.EqualTo("Ngọc"));
            Assert.That(room.AvailableRoomCount, Is.Zero);
            Assert.That(room.MaxOccupants, Is.EqualTo(3));
            Assert.That(room.HasAdditionalDetails, Is.True);
            Assert.That(room.AdditionalDetails, Does.Contain(vietnamese ? "Số phòng còn trống: 0" : "Available rooms: 0"));
            Assert.That(room.AdditionalDetails, Does.Contain("20/12/2026"));
            Assert.That(room.AdditionalDetails, Does.Contain(vietnamese ? "theo kWh" : "per kWh"));
            Assert.That(room.AdditionalDetails, Does.Contain(vietnamese ? "Tiền nước: Miễn phí" : "Water: Free"));
            Assert.That(room.AdditionalDetails, Does.Contain(vietnamese ? "Máy giặt: Dùng chung" : "Washing machine: Shared"));
            Assert.That(room.AdditionalDetails, Does.Not.Contain(vietnamese ? "Cho phép thú cưng" : "Pets allowed"));
            Assert.That(room.RentalRules?.AllowsPets, Is.False);
            Assert.That(room.AdditionalDetails, Does.Not.Contain(vietnamese ? "Zalo liên hệ" : "Zalo contact"));
        });
    }

    [Test]
    public void RoomHouseRulesApiDto_DeserializesBothIntegerAndStringEnumsAndFormatsDisplay()
    {
        const string json = """
            {
              "roomId": "room-1",
              "version": 2,
              "quietHours": "22:30 - 06:00",
              "guestPolicy": "Before 21:30",
              "cookingRules": "Cooking allowed",
              "parkingRules": "Free parking",
              "accessHoursType": 2,
              "curfewTime": "23:00",
              "livesWithLandlord": false,
              "allowsPets": false,
              "allowsCooking": true,
              "visitorPolicy": "Conditional",
              "visitorConditions": "Before 21:30",
              "tenantGenderPreference": 3,
              "minimumLeaseMonths": 6,
              "paymentCycleMonths": 3,
              "hasRentalContract": true
            }
            """;

        var dto = System.Text.Json.JsonSerializer.Deserialize<RoomHouseRulesApiDto>(
            json,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

        var model = new RoomHouseRulesModel
        {
            RoomId = dto.RoomId,
            Version = dto.Version,
            AccessHoursType = dto.AccessHoursType,
            CurfewTime = dto.CurfewTime,
            LivesWithLandlord = dto.LivesWithLandlord,
            AllowsPets = dto.AllowsPets,
            AllowsCooking = dto.AllowsCooking,
            VisitorPolicy = dto.VisitorPolicy,
            VisitorConditions = dto.VisitorConditions,
            TenantGenderPreference = dto.TenantGenderPreference,
            MinimumLeaseMonths = dto.MinimumLeaseMonths,
            PaymentCycleMonths = dto.PaymentCycleMonths,
            HasRentalContract = dto.HasRentalContract
        };

        Assert.Multiple(() =>
        {
            Assert.That(model.AccessHoursType, Is.EqualTo(HouseRulesAccessHoursType.Curfew));
            Assert.That(model.VisitorPolicy, Is.EqualTo(HouseRulesVisitorPolicy.Conditional));
            Assert.That(model.TenantGenderPreference, Is.EqualTo(HouseRulesTenantGenderPreference.Female));
            Assert.That(model.AccessHoursDisplay, Is.EqualTo("Curfew at 23:00"));
            Assert.That(model.GuestAndPetSummary, Is.EqualTo("Visitors: Before 21:30 • No pets"));
            Assert.That(model.TenantPreferenceDisplay, Is.EqualTo("Female only • Separate from landlord"));
            Assert.That(model.LeaseTermsDisplay, Is.EqualTo("Min lease: 6 months • Written contract"));
            Assert.That(model.PaymentCycleDisplay, Is.EqualTo("Pay every 3 months"));
            Assert.That(model.HasStructuredDetails, Is.True);
        });
    }

    [Test]
    public void RoomHouseRulesApiDto_WithUnsupportedEnumValue_ThrowsJsonException()
    {
        const string badStringJson = """{"roomId":"room-1","accessHoursType":"BiometricGate"}""";
        const string badNumberJson = """{"roomId":"room-1","visitorPolicy":99}""";
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        Assert.Multiple(() =>
        {
            Assert.Throws<System.Text.Json.JsonException>(() =>
                System.Text.Json.JsonSerializer.Deserialize<RoomHouseRulesApiDto>(badStringJson, options));
            Assert.Throws<System.Text.Json.JsonException>(() =>
                System.Text.Json.JsonSerializer.Deserialize<RoomHouseRulesApiDto>(badNumberJson, options));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenAdditionalFactsAreMissing_HidesAdditionalDetails()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto { Id = "room-1" }));
        var room = await service.GetRoomDetailAsync("room-1");
        Assert.That(room!.HasAdditionalDetails, Is.False);
        Assert.That(room.AdditionalDetails, Is.Empty);
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenUnavailable_DoesNotDisplayContactDetails()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1", Status = "Rented", ContactInformation = new ContactInformationApiDto { ContactZalo = "private", LandlordType = "Owner" }
        }));
        var room = await service.GetRoomDetailAsync("room-1");
        Assert.That(room!.AdditionalDetails, Does.Not.Contain("private"));
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenAvailabilityIsMissing_FailsClosedAsUnavailable()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto { Id = "room-1" }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result!.Status, Is.EqualTo(ListingStatus.Unavailable));
            Assert.That(result.IsAvailable, Is.False);
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenStatusIsRented_PrefersStatusOverAvailabilityFlag()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            Status = "Rented",
            IsAvailable = true
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result!.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(result.IsAvailable, Is.False);
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenStatusIsOccupied_MapsToRented()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            Status = "Occupied",
            IsAvailable = false
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result!.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(result.IsAvailable, Is.False);
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenStatusIsAvailableButIsAvailableIsFalse_FailsClosedAsUnavailable()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            Status = "Available",
            IsAvailable = false,
            UnavailableMessage = "Phòng này hiện không khả dụng."
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result!.Status, Is.EqualTo(ListingStatus.Unavailable));
            Assert.That(result.IsAvailable, Is.False);
            Assert.That(result.UnavailableMessage, Is.EqualTo("Phòng này hiện không khả dụng."));
            Assert.That(result.LandlordPhone, Is.Null);
            Assert.That(result.ContactInformation, Is.Null);
            Assert.That(result.AdministrativeAddress, Is.Null);
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenStatusIsAvailableAndIsAvailableIsTrue_MapsToAvailable()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            Status = "Available",
            IsAvailable = true
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result!.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(result.IsAvailable, Is.True);
        });
    }

    [Test]
    public void RoomDetailApiDto_WhenBackendReturnsAdministrativeAddress_DeserializesJson()
    {
        const string json = """{"id":"room-1","administrativeAddress":{"provinceCode":"19","provinceName":"Thái Nguyên","wardCode":"05437","wardName":"Phường Quyết Thắng","streetAddress":"Số 12 Ngõ 5"}}""";
        var dto = System.Text.Json.JsonSerializer.Deserialize<RoomDetailApiDto>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        Assert.Multiple(() =>
        {
            Assert.That(dto!.AdministrativeAddress, Is.Not.Null);
            Assert.That(dto.AdministrativeAddress!.ProvinceName, Is.EqualTo("Thái Nguyên"));
            Assert.That(dto.AdministrativeAddress.WardName, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(dto.AdministrativeAddress.StreetAddress, Is.EqualTo("Số 12 Ngõ 5"));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_MapsStructuredSectionsAndFullAddressAndContactFallback()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            Status = "Available",
            IsAvailable = true,
            Address = "Fallback Address",
            AvailableRoomCount = 0,
            MaxOccupants = 2,
            AvailableFrom = "2026-12-25",
            AdministrativeAddress = new AdministrativeAddressApiDto
            {
                StreetAddress = "Số 12 Ngõ 5",
                WardName = "Phường Quyết Thắng",
                ProvinceName = "Thái Nguyên"
            },
            RentalFees = new RentalFeesApiDto
            {
                ElectricityFee = new UtilityFeeApiDto { Amount = 3500, BillingType = "PerKwh" },
                WaterFee = new UtilityFeeApiDto { BillingType = "Free" },
                OtherFees = [new AdditionalFeeApiDto { Name = "Vệ sinh", Amount = 30000, BillingType = "PerMonth" }]
            },
            Facilities = new RoomFacilitiesApiDto
            {
                WashingMachineType = "Shared",
                BathroomType = "Private",
                KitchenType = "None",
                ParkingType = "Shared"
            },
            RentalRules = new RentalRulesApiDto
            {
                AccessHoursType = "Curfew",
                CurfewTime = "23:00",
                AllowsPets = false,
                MinimumLeaseMonths = 6,
                HasRentalContract = true
            },
            ContactInformation = new ContactInformationApiDto
            {
                ContactName = "Cô Lan",
                ContactPhone = "0912345678",
                ContactZalo = "0912345678",
                LandlordType = "Owner"
            }
        }));

        var room = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(room, Is.Not.Null);
            Assert.That(room!.FormattedFullAddress, Is.EqualTo("Số 12 Ngõ 5, Phường Quyết Thắng, Thái Nguyên"));
            Assert.That(room.LandlordPhone, Is.EqualTo("0912345678"));
            Assert.That(room.LandlordName, Is.EqualTo("Cô Lan"));
            Assert.That(room.LandlordTypeDisplay, Is.Not.Empty);
            Assert.That(room.HasAvailabilityDetails, Is.True);
            Assert.That(room.AvailabilityItems, Has.Count.EqualTo(3));
            Assert.That(room.AvailabilityItems.Any(i => i.Value == "0"), Is.True);
            Assert.That(room.AvailabilityItems.Any(i => i.Value == "25/12/2026"), Is.True);
            Assert.That(room.HasFeeDetails, Is.True);
            Assert.That(room.FeeItems, Has.Count.EqualTo(3));
            Assert.That(room.HasFacilityDetails, Is.True);
            Assert.That(room.FacilityItems, Has.Count.EqualTo(4));
            Assert.That(room.HasExtendedRuleDetails, Is.True);
            Assert.That(room.ExtendedRuleItems, Has.Count.EqualTo(5));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenLegacyListingOmitsExtendedFields_AllStructuredSectionsAreEmpty()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-legacy",
            Status = "Available",
            IsAvailable = true,
            Address = "Đường Z115, Thái Nguyên"
        }));

        var room = await service.GetRoomDetailAsync("room-legacy");

        Assert.Multiple(() =>
        {
            Assert.That(room!.FormattedFullAddress, Is.EqualTo("Đường Z115, Thái Nguyên"));
            Assert.That(room.HasAvailabilityDetails, Is.False);
            Assert.That(room.HasFeeDetails, Is.False);
            Assert.That(room.HasFacilityDetails, Is.False);
            Assert.That(room.HasExtendedRuleDetails, Is.False);
            Assert.That(room.LandlordTypeDisplay, Is.Empty);
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenRented_HidesSensitiveContactAndAddressDetails()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-rented",
            Status = "Rented",
            IsAvailable = false,
            Address = "Private street",
            Latitude = 21.5852,
            Longitude = 105.8074,
            LandlordPhone = "0987654321",
            AdministrativeAddress = new AdministrativeAddressApiDto { StreetAddress = "Private street", ProvinceName = "Thái Nguyên" },
            ContactInformation = new ContactInformationApiDto { ContactName = "Anh Nam", ContactPhone = "0987654321", ContactZalo = "0987654321", LandlordType = "Owner" }
        }));

        var room = await service.GetRoomDetailAsync("room-rented");

        Assert.Multiple(() =>
        {
            Assert.That(room!.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(room.IsAvailable, Is.False);
            Assert.That(room.Address, Is.Empty);
            Assert.That(room.FormattedFullAddress, Is.Empty);
            Assert.That(room.Latitude, Is.Null);
            Assert.That(room.Longitude, Is.Null);
            Assert.That(room.LandlordPhone, Is.Null);
            Assert.That(room.ContactInformation, Is.Null);
            Assert.That(room.AdministrativeAddress, Is.Null);
            Assert.That(room.LandlordName, Is.EqualTo("Landlord information unavailable"));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenAdministrativeAddressIsIncomplete_PrefersFullLegacyAddress()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-partial-admin",
            Status = "Available",
            IsAvailable = true,
            Address = "Số 12, ngõ 5, Quyết Thắng, Thái Nguyên",
            AdministrativeAddress = new AdministrativeAddressApiDto
            {
                StreetAddress = "Số 12, ngõ 5",
                WardName = "",
                ProvinceName = ""
            }
        }));

        var room = await service.GetRoomDetailAsync("room-partial-admin");

        Assert.That(room!.FormattedFullAddress, Is.EqualTo("Số 12, ngõ 5, Quyết Thắng, Thái Nguyên"));
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenLegacyAddressIsEmpty_FallsBackToPartialAdministrativeAddress()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-partial-only",
            Status = "Available",
            IsAvailable = true,
            Address = "",
            AdministrativeAddress = new AdministrativeAddressApiDto
            {
                StreetAddress = "Số 12, ngõ 5",
                WardName = "",
                ProvinceName = "Thái Nguyên"
            }
        }));

        var room = await service.GetRoomDetailAsync("room-partial-only");

        Assert.That(room!.FormattedFullAddress, Is.EqualTo("Số 12, ngõ 5, Thái Nguyên"));
    }

    [Test]
    public async Task GetSimilarRoomsAsync_WhenApiResponseContainsNoSimilarRooms_ReturnsEmptyList()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            IsAvailable = false
        }));

        var result = await service.GetSimilarRoomsAsync("room-1");

        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenApiOmitsLandlordAndRating_UsesUnknownInformationState()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            Title = "Room from API"
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.LandlordName, Is.EqualTo("Landlord information unavailable"));
            Assert.That(result.LandlordEmail, Is.Null);
            Assert.That(result.LandlordAvatar, Is.Null);
            Assert.That(result.Rating, Is.Null);
            Assert.That(result.ReviewCount, Is.Null);
            Assert.That(result.RatingDisplay, Is.EqualTo("No ratings yet"));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_MapsOnlyFinancialAndRoomFactsProvidedByApi()
    {
        var updatedAt = new DateTime(2026, 11, 17, 9, 30, 0, DateTimeKind.Utc);
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            Price = 2_000_000m,
            Deposit = 0m,
            Bedrooms = 2,
            Bathrooms = 1,
            LastUpdatedDate = updatedAt,
            ImageUrls = ["https://cdn.example.test/room-1.jpg"]
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Deposit, Is.Zero);
            Assert.That(result.TotalPackage, Is.EqualTo(2_000_000m));
            Assert.That(result.Bedrooms, Is.EqualTo(2));
            Assert.That(result.Bathrooms, Is.EqualTo(1));
            Assert.That(result.LastUpdated, Is.EqualTo(updatedAt));
            Assert.That(result.ImageUrls, Is.EqualTo(new[] { "https://cdn.example.test/room-1.jpg" }));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenApiOmitsOptionalFacts_DoesNotInventValues()
    {
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            ThumbnailUrl = "https://cdn.example.test/thumbnail.jpg"
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Deposit, Is.Null);
            Assert.That(result.FormattedDeposit, Is.EqualTo("Not provided"));
            Assert.That(result.TotalPackage, Is.Null);
            Assert.That(result.FormattedTotalPackage, Is.EqualTo("Not provided"));
            Assert.That(result.Bedrooms, Is.Null);
            Assert.That(result.Bathrooms, Is.Null);
            Assert.That(result.LastUpdated, Is.Null);
            Assert.That(result.HasLastUpdated, Is.False);
            Assert.That(result.ImageUrls, Is.Empty);
            Assert.That(result.HasImages, Is.False);
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenApiProvidesSimilarRoomThumbnail_MapsThumbnailUrl()
    {
        const string thumbnailUrl = "https://cdn.example.test/similar-room.jpg";
        var service = new RoomDetailService(new FakeApiClient(_ => new RoomDetailApiDto
        {
            Id = "room-1",
            SimilarRooms =
            [
                new SimilarRoomApiDto
                {
                    Id = "room-2",
                    ThumbnailUrl = thumbnailUrl
                }
            ]
        }));

        var result = await service.GetRoomDetailAsync("room-1");

        Assert.That(result!.SimilarRooms, Has.Count.EqualTo(1));
        Assert.That(result.SimilarRooms[0].ThumbnailUrl, Is.EqualTo(thumbnailUrl));
    }

    [Test]
    public async Task GetRoomDetailAsync_WhenApiReturns404NotFound_ReturnsNull()
    {
        Uri? requestedUri = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            requestedUri = req.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var service = new RoomDetailService(new ApiClient(httpClient));

        var result = await service.GetRoomDetailAsync("room-removed-404");

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(requestedUri?.AbsolutePath, Does.EndWith("/api/rooms/room-removed-404"));
        });
    }

    [Test]
    public void GetRoomDetailAsync_WhenApiReturns500ServerError_ThrowsHttpRequestException()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var service = new RoomDetailService(new ApiClient(httpClient));

        var ex = Assert.ThrowsAsync<HttpRequestException>(() => service.GetRoomDetailAsync("room-error-500"));

        Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
    }

    private sealed class FakeApiClient(Func<string, object?> handler) : IApiClient
    {
        public Task<TResponse?> GetAsync<TResponse>(string endpoint, CancellationToken cancellationToken = default)
            => Task.FromResult((TResponse?)handler(endpoint));

        public Task<TResponse?> PutAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult<TResponse?>(default);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
