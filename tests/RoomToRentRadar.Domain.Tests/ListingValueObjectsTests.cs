using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public sealed class ListingValueObjectsTests
{
    [Test]
    public void AmenityCatalog_SupportsAll20CodesNormalizesAliasesAndDeduplicates()
    {
        var allAliases = new[]
        {
            "AirConditioner", "WaterHeater", "Refrigerator", "Bed", "Wardrobe",
            "StudyDesk", "Fan", "KitchenCounter", "FullyFurnished",
            "Balcony", "Window", "Mezzanine", "ClothesDryingArea", "Wifi",
            "SecurityCamera", "SecureGate", "FireSafetyEquipment", "EmergencyExit",
            "SecurityGuard", "PrivateDoorLock",
            "wifi", "aircon"
        };

        var normalized = AmenityCatalog.NormalizeAndValidate(allAliases);

        Assert.Multiple(() =>
        {
            Assert.That(AmenityCatalog.AllCanonicalCodes, Has.Count.EqualTo(20));
            Assert.That(normalized, Has.Count.EqualTo(20));
            Assert.That(normalized, Does.Contain(AmenityCatalog.Codes.AirConditioner));
            Assert.That(normalized, Does.Contain(AmenityCatalog.Codes.Wifi));
        });
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("SwimmingPool")]
    [TestCase(null)]
    public void AmenityCatalog_RejectsInvalidOrBlankAmenity(string? invalidCode)
    {
        Assert.Throws<ListingDomainException>(() =>
            AmenityCatalog.NormalizeAndValidate([invalidCode]));
    }

    [Test]
    public void UtilityFee_EnforcesBillingUnitsAndAmountRules()
    {
        var validElectricity = UtilityFee.Create(UtilityFeeKind.Electricity, 3500m, FeeBillingType.PerKwh, "electricityFee");
        var zeroParking = UtilityFee.Create(UtilityFeeKind.Parking, 0m, FeeBillingType.PerVehiclePerMonth, "parkingFee");
        var freeWifi = UtilityFee.Create(UtilityFeeKind.Internet, null, FeeBillingType.Free, "internetFee");
        var includedWater = UtilityFee.Create(UtilityFeeKind.Water, 0m, FeeBillingType.IncludedInRent, "waterFee");

        Assert.Multiple(() =>
        {
            Assert.That(validElectricity.Amount, Is.EqualTo(3500m));
            Assert.That(zeroParking.Amount, Is.Zero);
            Assert.That(freeWifi.Amount, Is.Null);
            Assert.That(includedWater.BillingType, Is.EqualTo(FeeBillingType.IncludedInRent));

            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Electricity, 100m, FeeBillingType.PerCubicMeter, "electricityFee"));
            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Electricity, null, FeeBillingType.PerKwh, "electricityFee"));
            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Internet, 50000m, FeeBillingType.Free, "internetFee"));
            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Water, -1m, FeeBillingType.PerCubicMeter, "waterFee"));
            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Water, 0.5m, FeeBillingType.PerCubicMeter, "waterFee"));
            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Electricity, 3500.25m, FeeBillingType.PerKwh, "electricityFee"));
            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Water, 100.123m, FeeBillingType.PerCubicMeter, "waterFee"));
            Assert.Throws<ListingDomainException>(() =>
                UtilityFee.Create(UtilityFeeKind.Water, 200_000_000m, FeeBillingType.PerCubicMeter, "waterFee"));
        });
    }

    [Test]
    public void AdditionalFee_AndRentalFees_EnforceNameCountAndAmountInvariants()
    {
        var items = Enumerable.Range(1, RentalFees.MaxOtherFeesCount + 1)
            .Select(i => AdditionalFee.Create($"Fee {i}", 10000m, FeeBillingType.PerRoomPerMonth))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.Throws<ListingDomainException>(() => AdditionalFee.Create(" ", 1000m, FeeBillingType.PerMonth));
            Assert.Throws<ListingDomainException>(() => AdditionalFee.Create("Cleaning", null, FeeBillingType.PerRoomPerMonth));
            Assert.Throws<ListingDomainException>(() => AdditionalFee.Create("Cleaning", 100m, FeeBillingType.IncludedInRent));
            Assert.Throws<ListingDomainException>(() => RentalFees.Create(otherFees: items));
        });
    }

    [Test]
    public void AdministrativeAddress_PreservesLeadingZerosAndRejectsBlankFields()
    {
        var address = AdministrativeAddress.Create("01", "00004", "10 Main Street");

        Assert.Multiple(() =>
        {
            Assert.That(address.ProvinceCode, Is.EqualTo("01"));
            Assert.That(address.WardCode, Is.EqualTo("00004"));
            Assert.That(address.FormatFullAddress("Thành phố Hà Nội", "Phường Ba Đình"),
                Is.EqualTo("10 Main Street, Phường Ba Đình, Thành phố Hà Nội"));
            Assert.Throws<ListingDomainException>(() => AdministrativeAddress.Create(" ", "00004", "Street"));
            Assert.Throws<ListingDomainException>(() => AdministrativeAddress.Create("01", "", "Street"));
            Assert.Throws<ListingDomainException>(() => AdministrativeAddress.Create("01", "00004", "   "));
        });
    }

    [Test]
    public void ContactInformation_ValidatesPhoneZaloAndLandlordType()
    {
        var contact = ContactInformation.Create("Alice", "0901234567", null, LandlordType.Owner);

        Assert.Multiple(() =>
        {
            Assert.That(contact.ContactPhone, Is.EqualTo("0901234567"));
            Assert.That(contact.ContactZalo, Is.Null);
            Assert.That(contact.LandlordType, Is.EqualTo(LandlordType.Owner));

            Assert.Throws<ListingDomainException>(() =>
                ContactInformation.Create(" ", "0901234567", null, LandlordType.Owner));
            Assert.Throws<ListingDomainException>(() =>
                ContactInformation.Create("Alice", "12345", null, LandlordType.Owner));
            Assert.Throws<ListingDomainException>(() =>
                ContactInformation.Create("Alice", "0901234567", "bad", LandlordType.Owner));
            Assert.Throws<ListingDomainException>(() =>
                ContactInformation.Create("Alice", "0901234567", null, (LandlordType)0));
        });
    }

    [Test]
    public void RentalRules_EnforcesDependentFieldsAndAllowedLeaseDurations()
    {
        var curfew = RentalRules.Create(
            accessHoursType: AccessHoursType.Curfew,
            curfewTime: new TimeOnly(23, 0),
            livesWithLandlord: false,
            allowsPets: false,
            allowsCooking: true,
            visitorPolicy: VisitorPolicy.Conditional,
            visitorConditions: "Before 10 PM only",
            tenantGenderPreference: TenantGenderPreference.Any,
            minimumLeaseMonths: 0,
            paymentCycleMonths: 1,
            hasRentalContract: true);

        var unrestricted = RentalRules.Create(
            accessHoursType: AccessHoursType.Unrestricted,
            curfewTime: new TimeOnly(23, 0),
            visitorPolicy: VisitorPolicy.Allowed,
            visitorConditions: "Old condition");

        Assert.Multiple(() =>
        {
            Assert.That(curfew.CurfewTime, Is.EqualTo(new TimeOnly(23, 0)));
            Assert.That(curfew.MinimumLeaseMonths, Is.Zero);
            Assert.That(curfew.AllowsPets, Is.False);
            Assert.That(unrestricted.CurfewTime, Is.Null);
            Assert.That(unrestricted.VisitorConditions, Is.Null);

            Assert.Throws<ListingDomainException>(() =>
                RentalRules.Create(accessHoursType: AccessHoursType.Curfew, curfewTime: null));
            Assert.Throws<ListingDomainException>(() =>
                RentalRules.Create(visitorPolicy: VisitorPolicy.Conditional, visitorConditions: " "));
            Assert.Throws<ListingDomainException>(() =>
                RentalRules.Create(minimumLeaseMonths: 5));
            Assert.Throws<ListingDomainException>(() =>
                RentalRules.Create(paymentCycleMonths: 2));
            Assert.Throws<ListingDomainException>(() =>
                RentalRules.Create(accessHoursType: (AccessHoursType)99));
            Assert.Throws<ListingDomainException>(() =>
                RentalRules.Create(visitorPolicy: (VisitorPolicy)0));
        });
    }

    [Test]
    public void Room_UpdateMethodsEnforceAvailabilityAndSyncLandlordPhone()
    {
        var room = new Room { Id = "r1" };
        room.UpdateAvailability(0, 2, new DateOnly(2026, 12, 20));
        room.UpdateContactInformation(ContactInformation.Create("Bob", "0912345678", "0912345678", LandlordType.Broker));

        Assert.Multiple(() =>
        {
            Assert.That(room.AvailableRoomCount, Is.Zero);
            Assert.That(room.MaxOccupants, Is.EqualTo(2));
            Assert.That(room.LandlordPhone, Is.EqualTo("0912345678"));
            Assert.Throws<ListingDomainException>(() => room.UpdateAvailability(-1, 2, null));
            Assert.Throws<ListingDomainException>(() => room.UpdateAvailability(1, 0, null));
        });
    }
}
