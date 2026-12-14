namespace RoomToRentRadar.Application.Mappers;

using System.Globalization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Pure mapping functions between Domain aggregates/candidates and Response DTOs.
/// Adheres strictly to BR-LST-03 for utility estimates and BR-SRCH-03 for distance precision.
/// </summary>
public static class RoomMapper
{
    public static RoomDetailDto ToDetailDto(
        Room room,
        User? landlord,
        Campus campus,
        bool isPhoneVisible,
        IReadOnlyList<PhotoDto>? photos = null)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(campus);

        var distanceKm = HaversineDistanceCalculator.CalculateDistanceKm(
            room.Latitude, room.Longitude, campus.Latitude, campus.Longitude);

        // BR-LST-03: estimated monthly total = rent + 100 kWh × electricity price + water (4 m³ × price, or 1 × per-person price, or 0 if included) + internet + parking
        var waterUnit = Enum.TryParse<WaterPriceUnit>(room.WaterPriceUnit?.Trim(), true, out var parsedUnit)
            ? parsedUnit
            : WaterPriceUnit.PerCubicMeter;

        var totalEstimate = MonthlyCostCalculator.EstimateMonthlyTotalVnd(
            room.MonthlyRentVnd,
            room.ElectricityPriceVndPerKwh,
            room.WaterPriceVnd,
            waterUnit,
            room.InternetFeeVnd,
            room.ParkingFeeVnd);

        var utilities = new UtilitiesView(
            ElectricityPriceVndPerKwh: room.ElectricityPriceVndPerKwh,
            WaterPriceVnd: room.WaterPriceVnd,
            WaterPriceUnit: waterUnit,
            InternetFeeVnd: room.InternetFeeVnd,
            ParkingFeeVnd: room.ParkingFeeVnd,
            OtherFeesNote: room.OtherFeesNote,
            EstimatedMonthlyTotalVnd: totalEstimate);

        var phone = isPhoneVisible ? landlord?.PhoneNumber : null;
        var zaloUrl = isPhoneVisible && !string.IsNullOrWhiteSpace(landlord?.PhoneNumber)
            ? $"https://zalo.me/{landlord.PhoneNumber}"
            : null;

        var landlordContact = new LandlordContactDto(
            Id: landlord?.Id ?? room.LandlordId,
            DisplayName: landlord?.FullName ?? "Chủ nhà",
            IsVerified: landlord?.IsVerified ?? false,
            MemberSinceUtc: landlord?.CreatedAtUtc ?? room.CreatedAtUtc,
            PhoneNumber: phone,
            ZaloUrl: zaloUrl);

        var address = new AddressDto(
            AddressLine: room.AddressLine,
            Ward: room.Ward,
            District: string.IsNullOrWhiteSpace(room.District) ? "TP. Thái Nguyên" : room.District,
            ProvinceId: room.ProvinceId,
            ProvinceName: room.ProvinceName,
            WardId: room.WardId,
            WardName: room.WardName,
            HamletId: room.HamletId,
            HamletName: room.HamletName,
            StreetName: room.StreetName);

        var location = new GeoPointDto(
            Latitude: room.Latitude,
            Longitude: room.Longitude);

        // BR-LST-08: the features listed are exactly the ones the score counts.
        var safety = new SafetyDto(
            Score: room.SafetyScore,
            IsVerified: room.IsSafetyVerified,
            Features: room.SafetyFeatures
                .Where(f => !room.IsSafetyVerified || f.IsConfirmed)
                .Select(f => f.Feature)
                .ToList());

        var furnishing = Enum.TryParse<Furnishing>(room.Furnishing, true, out var parsedFurnishing)
            ? parsedFurnishing
            : Furnishing.Unfurnished;

        return new RoomDetailDto(
            Id: room.Id,
            Title: room.Title,
            Description: room.Description,
            RoomType: room.RoomType,
            Status: room.Status,
            IsVerified: room.VerifiedAtUtc.HasValue,
            MonthlyRentVnd: room.MonthlyRentVnd,
            DepositVnd: room.DepositVnd,
            AreaM2: room.AreaM2,
            MaxOccupants: room.MaxOccupants,
            Furnishing: furnishing,
            AvailableFrom: room.AvailableFrom,
            Address: address,
            Location: location,
            DistanceKm: distanceKm,
            Utilities: utilities,
            Amenities: room.Amenities,
            Safety: safety,
            HouseRules: LandlordListingMapper.ToHouseRulesDto(room.CurrentHouseRules),
            Photos: photos ?? Array.Empty<PhotoDto>(),
            Landlord: landlordContact,
            IsFavourite: false,
            PublishedAtUtc: room.PublishedAtUtc,
            LastUpdatedAtUtc: room.LastUpdatedAtUtc);
    }

    public static RoomCardDto ToCardDto(
        RoomSearchCandidate candidate,
        Campus campus,
        IPhotoStoragePort storage)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(campus);
        ArgumentNullException.ThrowIfNull(storage);

        var distanceKm = HaversineDistanceCalculator.CalculateDistanceKm(
            candidate.Latitude, candidate.Longitude, campus.Latitude, campus.Longitude);

        var ratingTier = RoomRatingSummary.ClassifyTier(candidate.AverageRating, candidate.ReviewCount);

        return new RoomCardDto(
            Id: candidate.Id,
            Title: candidate.Title,
            MonthlyRentVnd: candidate.MonthlyRentVnd,
            AreaM2: candidate.AreaM2,
            RoomType: candidate.RoomType,
            DistanceKm: distanceKm,
            IsVerified: candidate.IsVerified,
            Status: candidate.Status,
            CoverThumbUrl: candidate.CoverThumbPath is null ? null : storage.GetPublicUrl(candidate.CoverThumbPath),
            Latitude: candidate.Latitude,
            Longitude: candidate.Longitude,
            PublishedAtUtc: candidate.PublishedAtUtc,
            IsFavourite: false,
            Furnishing: candidate.Furnishing,
            AverageRating: candidate.AverageRating,
            ReviewCount: candidate.ReviewCount,
            RatingTier: ratingTier);
    }

    public static CompareRoomDto ToCompareRoomDto(
        Room room,
        Campus campus,
        string? coverThumbUrl)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(campus);

        var distanceKm = HaversineDistanceCalculator.CalculateDistanceKm(
            room.Latitude, room.Longitude, campus.Latitude, campus.Longitude);

        // BR-CPR-04: value metrics and the BR-LST-03 estimated monthly total come from the single
        // domain formula (MonthlyCostCalculator.CalculateBreakdown via RoomValueMetricsCalculator).
        var waterUnit = Enum.TryParse<WaterPriceUnit>(room.WaterPriceUnit?.Trim(), true, out var parsedUnit)
            ? parsedUnit
            : WaterPriceUnit.PerCubicMeter;

        var metrics = RoomValueMetricsCalculator.Calculate(
            room.MonthlyRentVnd,
            room.DepositVnd,
            room.AreaM2,
            room.ElectricityPriceVndPerKwh,
            room.WaterPriceVnd,
            waterUnit,
            room.InternetFeeVnd,
            room.ParkingFeeVnd,
            room.OtherFeesNote);

        return new CompareRoomDto(
            Id: room.Id,
            Title: room.Title,
            CoverThumbUrl: coverThumbUrl,
            Status: room.Status,
            MonthlyRentVnd: room.MonthlyRentVnd,
            DepositVnd: room.DepositVnd,
            AreaM2: room.AreaM2,
            RoomType: room.RoomType,
            DistanceKm: distanceKm,
            Amenities: room.Amenities.ToList(),
            SafetyScore: room.SafetyScore,
            IsSafetyVerified: room.IsSafetyVerified,
            EstimatedMonthlyTotalVnd: metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd,
            ValueMetrics: ToCompareRoomValueMetricsDto(metrics));
    }

    /// <summary>
    /// BR-CPR-04: maps the domain <see cref="RoomValueMetrics"/> block to the additive
    /// <see cref="CompareRoomValueMetricsDto"/> response contract, field by field.
    /// </summary>
    private static CompareRoomValueMetricsDto ToCompareRoomValueMetricsDto(RoomValueMetrics metrics)
    {
        var breakdown = metrics.MonthlyCostBreakdown;

        return new CompareRoomValueMetricsDto(
            RentPerM2Vnd: metrics.RentPerM2Vnd,
            EstimatedMonthlyCostPerM2Vnd: metrics.EstimatedMonthlyCostPerM2Vnd,
            EstimatedMoveInCostVnd: metrics.EstimatedMoveInCostVnd,
            MonthlyCostBreakdown: new MonthlyCostBreakdownDto(
                MonthlyRentVnd: breakdown.MonthlyRentVnd,
                ElectricityPriceVndPerKwh: breakdown.ElectricityPriceVndPerKwh,
                AssumedElectricityKwh: breakdown.AssumedElectricityKwh,
                EstimatedElectricityVnd: breakdown.EstimatedElectricityVnd,
                WaterPriceVnd: breakdown.WaterPriceVnd,
                WaterPriceUnit: breakdown.WaterPriceUnit,
                AssumedWaterCubicMeters: breakdown.AssumedWaterCubicMeters,
                EstimatedWaterVnd: breakdown.EstimatedWaterVnd,
                InternetFeeVnd: breakdown.InternetFeeVnd,
                ParkingFeeVnd: breakdown.ParkingFeeVnd,
                OtherFeesNote: breakdown.OtherFeesNote,
                HasOtherFeesNote: breakdown.HasOtherFeesNote,
                IsUtilityPricingComplete: breakdown.IsUtilityPricingComplete,
                EstimatedMonthlyTotalVnd: breakdown.EstimatedMonthlyTotalVnd));
    }
}
