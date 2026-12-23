using System.Text.Json;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class ListingExtendedRequestMapperTests
{
    private static readonly AdministrativeProvinceModel ThaiNguyen = new("19", "Tỉnh Thái Nguyên");
    private static readonly AdministrativeWardModel QuyetThangWard = new("05437", "Xã Quyết Thắng", "19");

    private ListingExtendedFormState CreateState()
    {
        var divisionMock = new Mock<IAdministrativeDivisionService>();
        divisionMock.Setup(s => s.GetProvincesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([ThaiNguyen]);
        divisionMock.Setup(s => s.GetWardsByProvinceAsync("19", It.IsAny<CancellationToken>())).ReturnsAsync([QuyetThangWard]);

        var geocodeMock = new Mock<IAddressGeocodingService>();
        return new ListingExtendedFormState(divisionMock.Object, geocodeMock.Object)
        {
            GeocodeDebounceDelay = TimeSpan.Zero
        };
    }

    [Test]
    public async Task BuildCreatePayload_PreservesZeroFalseCanonicalCodesAndFreeNullAmount()
    {
        using var state = CreateState();
        await state.LoadProvincesAsync();
        state.SelectedProvince = ThaiNguyen;
        await state.LoadWardsForProvinceAsync("19");
        state.SelectedWard = QuyetThangWard;
        state.StreetAddress = "12 Quang Trung";

        state.AvailableRoomCountText = "0";
        state.MaxOccupantsText = "2";
        state.AvailableFromDate = new DateTime(2026, 12, 20);
        state.HasAvailableFrom = true;

        state.ElectricityFee.SelectedOption = ListingFeeBillingOptions.PerKwhOption;
        state.ElectricityFee.AmountText = "3.500";
        state.WaterFee.SelectedOption = ListingFeeBillingOptions.FreeOption;

        state.ContactName = "Nguyen Van A";
        state.ContactPhone = "0901234567";
        state.SelectLandlordType("Owner");

        state.ToggleAmenity(state.AllAmenities.Single(a => a.Code == "aircon"));
        state.ToggleAmenity(state.AllAmenities.Single(a => a.Code == "wifi"));

        state.SelectWashingMachine("Shared");
        state.SelectBathroom("Private");
        state.SelectParking("None");

        state.SelectAccessHours("Unrestricted");
        state.SelectAllowsPets("false");
        state.SelectedMinimumLeaseOption = ListingExtendedFormState.MinimumLeaseOptions.Single(o => o.Code == "0");
        state.SelectedPaymentCycleOption = ListingExtendedFormState.PaymentCycleOptions.Single(o => o.Code == "1");
        state.SelectHasRentalContract("false");

        var payload = ListingExtendedRequestMapper.BuildCreatePayload(state);

        Assert.Multiple(() =>
        {
            Assert.That(payload.Fields["availableRoomCount"], Is.EqualTo("0"));
            Assert.That(payload.Fields["maxOccupants"], Is.EqualTo("2"));
            Assert.That(payload.Fields["availableFrom"], Is.EqualTo("2026-12-20"));
            Assert.That(payload.Fields["provinceCode"], Is.EqualTo("19"));
            Assert.That(payload.Fields["wardCode"], Is.EqualTo("05437"));
            Assert.That(payload.Fields["streetAddress"], Is.EqualTo("12 Quang Trung"));
        });

        using var feesDoc = JsonDocument.Parse(payload.Fields["fees"]);
        Assert.That(feesDoc.RootElement.GetProperty("electricityFee").GetProperty("amount").GetDecimal(), Is.EqualTo(3500m));
        Assert.That(feesDoc.RootElement.GetProperty("waterFee").GetProperty("billingType").GetString(), Is.EqualTo("Free"));
        Assert.That(feesDoc.RootElement.GetProperty("waterFee").GetProperty("amount").ValueKind, Is.EqualTo(JsonValueKind.Null));

        using var amenitiesDoc = JsonDocument.Parse(payload.Fields["amenities"]);
        var codes = amenitiesDoc.RootElement.EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.That(codes, Is.EquivalentTo(new[] { "aircon", "wifi" }));

        using var rulesDoc = JsonDocument.Parse(payload.Fields["rentalRules"]);
        Assert.Multiple(() =>
        {
            Assert.That(rulesDoc.RootElement.GetProperty("allowsPets").GetBoolean(), Is.False);
            Assert.That(rulesDoc.RootElement.GetProperty("hasRentalContract").GetBoolean(), Is.False);
            Assert.That(rulesDoc.RootElement.GetProperty("minimumLeaseMonths").GetInt32(), Is.EqualTo(0));
            Assert.That(rulesDoc.RootElement.GetProperty("paymentCycleMonths").GetInt32(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task BuildUpdatePayload_PreservesSiblingsOmitsUntouchedAndSendsExplicitNullAndEmptyArray()
    {
        using var state = CreateState();
        var detail = new LandlordListingDetailModel(
            "listing-1", "Modern Room", "12 Quang Trung, Xã Quyết Thắng, Tỉnh Thái Nguyên",
            2_500_000m, 1_000_000m, 25, "BoardingRoom", "Nice", "Published", "Verified", true, true,
            ["https://img/1.jpg"], DateTime.UtcNow, null, 21.5855, 105.8075,
            AvailableRoomCount: 2,
            MaxOccupants: 2,
            AvailableFrom: "2026-12-20",
            RentalFees: new RentalFeesDto(
                new UtilityFeeDto(3500m, "PerKwh"),
                new UtilityFeeDto(20000m, "PerCubicMeter"),
                null, null, null,
                [new AdditionalFeeDto("Cleaning", 30_000m, "PerMonth")]),
            AdministrativeAddress: new AdministrativeAddressDto("19", "Tỉnh Thái Nguyên", "05437", "Xã Quyết Thắng", "12 Quang Trung"),
            ContactInformation: new ContactInformationDto("Owner A", "0901234567", "0912345678", "Owner"),
            Amenities: ["aircon", "legacy_token"],
            Facilities: new RoomFacilitiesDto("Shared", "Private", "None", "Shared"),
            RentalRules: new RentalRulesDto("Curfew", "23:00:00", false, true, true, "Conditional", "Register ID", "Any", 6, 1, true));

        await state.HydrateFromDetailAsync(detail);

        // 1. Clear AvailableFrom -> explicit "null"
        state.ClearAvailableFrom();
        // 2. Update ONLY ElectricityFee (WaterFee untouched -> must NOT be in patch)
        state.ElectricityFee.AmountText = "4000";
        // 3. Remove all OtherFees -> must send "[]"
        state.RemoveOtherFee(state.OtherFees[0]);
        // 4. Clear ONLY ContactZalo -> must send {"contactZalo": null} without touching contactPhone/contactName
        state.ContactZalo = string.Empty;
        // 5. Switch Curfew -> Unrestricted (must clear curfewTime to null)
        state.SelectAccessHours("Unrestricted");
        // 6. Do NOT touch Amenities -> must be OMITTED to preserve legacy_token on server!

        var payload = ListingExtendedRequestMapper.BuildUpdatePayload(state);

        Assert.Multiple(() =>
        {
            Assert.That(payload.Fields["availableFrom"], Is.EqualTo("null"));
            Assert.That(payload.Fields.ContainsKey("amenities"), Is.False, "Untouched amenities must be omitted to preserve legacy codes.");
            Assert.That(payload.Fields.ContainsKey("provinceCode"), Is.False);
            Assert.That(payload.Fields["otherFees"], Is.EqualTo("[]"));
        });

        using var feesDoc = JsonDocument.Parse(payload.Fields["fees"]);
        Assert.That(feesDoc.RootElement.TryGetProperty("electricityFee", out _), Is.True);
        Assert.That(feesDoc.RootElement.TryGetProperty("waterFee", out _), Is.False, "Untouched sibling fee must be omitted.");

        using var contactDoc = JsonDocument.Parse(payload.Fields["contactInformation"]);
        Assert.That(contactDoc.RootElement.GetProperty("contactZalo").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(contactDoc.RootElement.TryGetProperty("contactPhone", out _), Is.False);

        using var rulesDoc = JsonDocument.Parse(payload.Fields["rentalRules"]);
        Assert.That(rulesDoc.RootElement.GetProperty("accessHoursType").GetString(), Is.EqualTo("Unrestricted"));
        Assert.That(rulesDoc.RootElement.GetProperty("curfewTime").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }
}
