using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Seed;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

/// <summary>One seeded photo row attached to a <see cref="CompareSeedRoom"/>.</summary>
public sealed record CompareSeedPhoto(
    string Id,
    PhotoKind Kind,
    string ThumbPath,
    string MediumPath,
    int SortOrder);

/// <summary>
/// Deterministic room definition for US10 / T10.2 comparison test fixtures, covering all 13 fields of
/// <see cref="CompareRoomDto"/>, all 3 <see cref="WaterPriceUnit"/> modes, verified/unverified safety
/// scores, cover photo sort order, unavailable states (UC-13 A2), and hidden states (BR-LST-04a).
/// </summary>
public sealed record CompareSeedRoom(
    string Id,
    string LandlordId,
    string Title,
    RoomType RoomType,
    ListingStatus Status,
    long MonthlyRentVnd,
    long DepositVnd,
    double AreaM2,
    double Latitude,
    double Longitude,
    long? ElectricityPriceVndPerKwh,
    long? WaterPriceVnd,
    WaterPriceUnit? WaterPriceUnit,
    long? InternetFeeVnd,
    long? ParkingFeeVnd,
    IReadOnlyList<Amenity> Amenities,
    bool IsSafetyVerified,
    IReadOnlyList<(SafetyFeature Feature, bool IsConfirmed)> SafetyFeatures,
    IReadOnlyList<CompareSeedPhoto> Photos,
    string? StatusReason = null,
    string? OtherFeesNote = null);

/// <summary>Seeded user account for Guest / Student / Landlord / Admin compare tests.</summary>
public sealed record CompareSeedUser(
    string Id,
    string Email,
    string FullName,
    string Role,
    bool IsVerified,
    string SelectedCampusId,
    string? PhoneNumber = null);

/// <summary>
/// US10 / T10.2 deterministic SQLite dataset seeder matching Plan §6.
/// Inserts rooms, child tables (<c>RoomAmenities</c>, <c>RoomSafetyFeatures</c>, <c>RoomPhotos</c>),
/// and test accounts directly via parameterised SQL so adversarial states (<c>PendingReview</c>,
/// <c>Suspended</c>, <c>Rented</c>, <c>Unpublished</c>) are reproducible without relying on demo seed data.
/// </summary>
public static class CompareDatasetSeeder
{
    public const double KmPerDegreeLatitude = 111.19492664455873;

    public const string OwnerLandlordId = "cmp-landlord-owner";
    public const string OtherLandlordId = "cmp-landlord-other";
    public const string StudentTuebaId = "cmp-student-tueba";
    public const string StudentTnueId = "cmp-student-tnue";
    public const string AdminUserId = "cmp-admin";

    public const string CheapSmallId = "cmp-cheap-small";
    public const string MidBalancedId = "cmp-mid-balanced";
    public const string BigSafeId = "cmp-big-safe";
    public const string TieRentId = "cmp-tie-rent";
    public const string RentedCheapestId = "cmp-rented-cheapest";
    public const string UnpublishedId = "cmp-unpublished";
    public const string PendingId = "cmp-pending";
    public const string SuspendedId = "cmp-suspended";

    public const string ValueIncompleteNoteId = "cmp-val-incomplete-note";
    public const string ValueFullGoldenId = "cmp-val-full-golden";
    public const string ValuePerPersonRoundId = "cmp-val-perperson-round";

    private const string CreatedAtUtc = "2026-11-01T07:00:00.0000000Z";
    private const string VerifiedAtUtc = "2026-11-01T07:30:00.0000000Z";
    private const string PublishedAtUtc = "2026-11-01T08:00:00.0000000Z";

    public static Campus Campus(string campusId) =>
        CampusSeedData.CreateCampuses().Single(campus => campus.Id == campusId);

    public static double OffsetNorth(double latitude, double km) => latitude + km / KmPerDegreeLatitude;

    public static double OffsetEast(double longitude, double latitude, double km) =>
        longitude + km / (KmPerDegreeLatitude * Math.Cos(latitude * Math.PI / 180.0));

    public static IReadOnlyList<CompareSeedUser> CreateUsers() =>
    [
        new(OwnerLandlordId, "owner@compare.local", "Compare Landlord Owner", "Landlord", true, "ICTU", "0988111222"),
        new(OtherLandlordId, "other@compare.local", "Compare Landlord Other", "Landlord", true, "ICTU", "0988333444"),
        new(StudentTuebaId, "student.tueba@compare.local", "Student TUEBA", "Student", true, "TUEBA", "0911222333"),
        new(StudentTnueId, "student.tnue@compare.local", "Student TNUE", "Student", true, "TNUE", "0911444555"),
        new(AdminUserId, "admin@compare.local", "Compare Admin", "Admin", true, "ICTU", null)
    ];

    /// <summary>
    /// Creates the canonical 8-room comparison dataset specified in <c>US10_T10.2_COMPARE_TEST_PLAN.md</c> §6.
    /// </summary>
    public static IReadOnlyList<CompareSeedRoom> CreateDataset()
    {
        var ictu = Campus("ICTU");
        var tnue = Campus("TNUE");

        return
        [
            // 1. Cheapest Available room, smallest area, farthest from ICTU, WaterPriceUnit.PerCubicMeter, 2 photos (BR-MED-05).
            new CompareSeedRoom(
                Id: CheapSmallId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Cheap Small Boarding",
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.Available,
                MonthlyRentVnd: 1_800_000,
                DepositVnd: 1_800_000,
                AreaM2: 16.0,
                Latitude: OffsetNorth(ictu.Latitude, 2.8),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: 3_500,
                WaterPriceVnd: 20_000,
                WaterPriceUnit: WaterPriceUnit.PerCubicMeter,
                InternetFeeVnd: 80_000,
                ParkingFeeVnd: 0,
                Amenities: [Amenity.Wifi, Amenity.Window],
                IsSafetyVerified: true,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, true),
                    (SafetyFeature.FireSafety, false)
                ],
                Photos:
                [
                    new("cmp-p-cheap-1", PhotoKind.Standard, "rooms/cmp-cheap-small/extra-t.jpg", "rooms/cmp-cheap-small/extra-m.jpg", SortOrder: 1),
                    new("cmp-p-cheap-0", PhotoKind.Standard, "rooms/cmp-cheap-small/cover-t.jpg", "rooms/cmp-cheap-small/cover-m.jpg", SortOrder: 0)
                ]),

            // 2. Balanced mid-tier room, closest Available room to ICTU, WaterPriceUnit.PerPerson, no photos (null CoverThumbUrl).
            new CompareSeedRoom(
                Id: MidBalancedId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Mid Balanced Studio",
                RoomType: RoomType.MiniApartment,
                Status: ListingStatus.Available,
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 25.0,
                Latitude: OffsetNorth(ictu.Latitude, 0.8),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: 3_500,
                WaterPriceVnd: 50_000,
                WaterPriceUnit: WaterPriceUnit.PerPerson,
                InternetFeeVnd: 100_000,
                ParkingFeeVnd: 50_000,
                Amenities: [Amenity.AirConditioner, Amenity.PrivateBathroom, Amenity.WaterHeater, Amenity.Wifi],
                IsSafetyVerified: true,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, true),
                    (SafetyFeature.SecureEntrance, true),
                    (SafetyFeature.FireSafety, true),
                    (SafetyFeature.WellLitAccess, true),
                    (SafetyFeature.OwnerOrGuardOnSite, false)
                ],
                Photos: []),

            // 3. Largest & safest Available room, placed near TNUE so switching campus from ICTU -> TNUE flips distance winner.
            new CompareSeedRoom(
                Id: BigSafeId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Big Safe House",
                RoomType: RoomType.WholeHouse,
                Status: ListingStatus.Available,
                MonthlyRentVnd: 3_800_000,
                DepositVnd: 3_800_000,
                AreaM2: 36.0,
                Latitude: OffsetNorth(tnue.Latitude, 0.2),
                Longitude: tnue.Longitude,
                ElectricityPriceVndPerKwh: 3_500,
                WaterPriceVnd: 90_000,
                WaterPriceUnit: WaterPriceUnit.Included,
                InternetFeeVnd: 0,
                ParkingFeeVnd: 0,
                Amenities:
                [
                    Amenity.AirConditioner, Amenity.Balcony, Amenity.Fridge, Amenity.Kitchen,
                    Amenity.PrivateBathroom, Amenity.WashingMachine, Amenity.WaterHeater, Amenity.Wifi
                ],
                IsSafetyVerified: true,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, true),
                    (SafetyFeature.SecureEntrance, true),
                    (SafetyFeature.FireSafety, true),
                    (SafetyFeature.OwnerOrGuardOnSite, true),
                    (SafetyFeature.WellLitAccess, true)
                ],
                Photos:
                [
                    new("cmp-p-big-0", PhotoKind.Standard, "rooms/cmp-big-safe/cover-t.jpg", "rooms/cmp-big-safe/cover-m.jpg", SortOrder: 0)
                ]),

            // 4. Ties MidBalanced on Rent & Deposit (2.5M), tests unverified SafetyScore (BR-LST-08: 3 declared features).
            new CompareSeedRoom(
                Id: TieRentId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Tie Rent Dorm",
                RoomType: RoomType.Dormitory,
                Status: ListingStatus.Available,
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 2_500_000,
                AreaM2: 20.0,
                Latitude: OffsetNorth(ictu.Latitude, -1.2),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: 4_000,
                WaterPriceVnd: 60_000,
                WaterPriceUnit: WaterPriceUnit.PerPerson,
                InternetFeeVnd: 100_000,
                ParkingFeeVnd: 0,
                Amenities: [Amenity.Bed, Amenity.Desk, Amenity.Wifi],
                IsSafetyVerified: false,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, false),
                    (SafetyFeature.SecureEntrance, false),
                    (SafetyFeature.WellLitAccess, false)
                ],
                Photos:
                [
                    new("cmp-p-tie-0", PhotoKind.Standard, "rooms/cmp-tie-rent/cover-t.jpg", "rooms/cmp-tie-rent/cover-m.jpg", SortOrder: 0)
                ]),

            // 5. UC-13 A2: Rented room with the best numbers overall — must stay visible but never win Best Value.
            new CompareSeedRoom(
                Id: RentedCheapestId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Rented Cheapest",
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.Rented,
                MonthlyRentVnd: 1_200_000,
                DepositVnd: 1_000_000,
                AreaM2: 50.0,
                Latitude: OffsetNorth(ictu.Latitude, 0.2),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: null,
                WaterPriceVnd: null,
                WaterPriceUnit: WaterPriceUnit.Included,
                InternetFeeVnd: null,
                ParkingFeeVnd: null,
                Amenities: [Amenity.Wifi],
                IsSafetyVerified: true,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, true),
                    (SafetyFeature.SecureEntrance, true),
                    (SafetyFeature.FireSafety, true),
                    (SafetyFeature.OwnerOrGuardOnSite, true),
                    (SafetyFeature.WellLitAccess, true)
                ],
                Photos: []),

            // 6. UC-13 A2: Unpublished room — publicly viewable with status = Unpublished, excluded from Best Value.
            new CompareSeedRoom(
                Id: UnpublishedId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Unpublished Room",
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.Unpublished,
                MonthlyRentVnd: 2_200_000,
                DepositVnd: 2_200_000,
                AreaM2: 22.0,
                Latitude: ictu.Latitude,
                Longitude: OffsetEast(ictu.Longitude, ictu.Latitude, -1.0),
                ElectricityPriceVndPerKwh: 3_500,
                WaterPriceVnd: 50_000,
                WaterPriceUnit: WaterPriceUnit.PerPerson,
                InternetFeeVnd: 80_000,
                ParkingFeeVnd: 0,
                Amenities: [Amenity.Wifi, Amenity.MotorbikeParking],
                IsSafetyVerified: true,
                SafetyFeatures: [(SafetyFeature.SecureEntrance, true)],
                Photos: []),

            // 7. BR-LST-04a: PendingReview — hidden from Guest/Student/OtherLandlord (404 ROOM_NOT_FOUND).
            new CompareSeedRoom(
                Id: PendingId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Pending Review Room",
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.PendingReview,
                MonthlyRentVnd: 1_900_000,
                DepositVnd: 1_900_000,
                AreaM2: 19.0,
                Latitude: OffsetNorth(ictu.Latitude, 0.5),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: 3_500,
                WaterPriceVnd: 50_000,
                WaterPriceUnit: WaterPriceUnit.PerPerson,
                InternetFeeVnd: 100_000,
                ParkingFeeVnd: 0,
                Amenities: [Amenity.Wifi],
                IsSafetyVerified: false,
                SafetyFeatures: [(SafetyFeature.Cctv, false)],
                Photos: []),

            // 8. BR-LST-04a: Suspended — hidden from Guest/Student/OtherLandlord (404 ROOM_NOT_FOUND).
            new CompareSeedRoom(
                Id: SuspendedId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Suspended Room",
                RoomType: RoomType.MiniApartment,
                Status: ListingStatus.Suspended,
                MonthlyRentVnd: 2_100_000,
                DepositVnd: 2_100_000,
                AreaM2: 24.0,
                Latitude: OffsetNorth(ictu.Latitude, 0.6),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: 3_500,
                WaterPriceVnd: 50_000,
                WaterPriceUnit: WaterPriceUnit.PerPerson,
                InternetFeeVnd: 100_000,
                ParkingFeeVnd: 0,
                Amenities: [Amenity.Wifi, Amenity.AirConditioner],
                IsSafetyVerified: true,
                SafetyFeatures: [(SafetyFeature.Cctv, true)],
                Photos: [],
                StatusReason: "Flagged by moderation")
        ];
    }

    /// <summary>
    /// Three deterministic <see cref="ListingStatus.Available"/> rooms for the US10 / T10.5 BR-CPR-04
    /// golden fixtures (fully priced, incomplete fees with a trimmed note, and Included water with a
    /// <c>null</c> price / free parking). Kept separate so <see cref="CreateDataset"/> stays canonical.
    /// </summary>
    public static IReadOnlyList<CompareSeedRoom> CreateValueMetricsSupplementalRooms()
    {
        var ictu = Campus("ICTU");

        return
        [
            // Undeclared electricity/internet, Included water without a price, parking 0 (declared free), note present.
            new CompareSeedRoom(
                Id: ValueIncompleteNoteId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Value Incomplete Note Boarding",
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.Available,
                MonthlyRentVnd: 2_000_000,
                DepositVnd: 0,
                AreaM2: 20.0,
                Latitude: OffsetNorth(ictu.Latitude, 0.4),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: null,
                WaterPriceVnd: null,
                WaterPriceUnit: WaterPriceUnit.Included,
                InternetFeeVnd: null,
                ParkingFeeVnd: 0,
                Amenities: [Amenity.Wifi],
                IsSafetyVerified: true,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, true),
                    (SafetyFeature.FireSafety, true)
                ],
                Photos: [],
                OtherFeesNote: "Phí rác theo hợp đồng"),

            // Fully priced utilities: every component declared so the breakdown is complete.
            new CompareSeedRoom(
                Id: ValueFullGoldenId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Value Full Golden Boarding",
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.Available,
                MonthlyRentVnd: 2_500_000,
                DepositVnd: 1_000_000,
                AreaM2: 25.0,
                Latitude: OffsetNorth(ictu.Latitude, -0.4),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: 3_000,
                WaterPriceVnd: 20_000,
                WaterPriceUnit: WaterPriceUnit.PerCubicMeter,
                InternetFeeVnd: 100_000,
                ParkingFeeVnd: 50_000,
                Amenities: [Amenity.Wifi],
                IsSafetyVerified: true,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, true),
                    (SafetyFeature.FireSafety, true)
                ],
                Photos: []),

            // Per-person water, free (0) electricity/internet/parking, half-VND per-m² rounding.
            new CompareSeedRoom(
                Id: ValuePerPersonRoundId,
                LandlordId: OwnerLandlordId,
                Title: "Compare Value Per Person Round Boarding",
                RoomType: RoomType.BoardingRoom,
                Status: ListingStatus.Available,
                MonthlyRentVnd: 1_000_005,
                DepositVnd: 500_000,
                AreaM2: 10.0,
                Latitude: OffsetNorth(ictu.Latitude, 0.6),
                Longitude: ictu.Longitude,
                ElectricityPriceVndPerKwh: 0,
                WaterPriceVnd: 50_000,
                WaterPriceUnit: WaterPriceUnit.PerPerson,
                InternetFeeVnd: 0,
                ParkingFeeVnd: 0,
                Amenities: [Amenity.Wifi],
                IsSafetyVerified: true,
                SafetyFeatures:
                [
                    (SafetyFeature.Cctv, true),
                    (SafetyFeature.FireSafety, true)
                ],
                Photos: [])
        ];
    }

    /// <summary>
    /// Computes the exact <see cref="CompareRoomDto"/> that the API is expected to return for
    /// <paramref name="room"/> relative to <paramref name="campus"/> using <see cref="CompareOracle"/>.
    /// </summary>
    public static CompareRoomDto ToExpectedCompareDto(
        CompareSeedRoom room,
        Campus campus,
        string publicBaseUrl = "http://localhost")
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(campus);

        var coverPhoto = room.Photos
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Id, StringComparer.Ordinal)
            .FirstOrDefault();

        var coverThumbUrl = coverPhoto is null
            ? null
            : $"{publicBaseUrl.TrimEnd('/')}/media/{coverPhoto.ThumbPath.TrimStart('/')}";

        return new CompareRoomDto(
            Id: room.Id,
            Title: room.Title,
            CoverThumbUrl: coverThumbUrl,
            Status: room.Status,
            MonthlyRentVnd: room.MonthlyRentVnd,
            DepositVnd: room.DepositVnd,
            AreaM2: room.AreaM2,
            RoomType: room.RoomType,
            DistanceKm: CompareOracle.CalculateDistanceKm(room.Latitude, room.Longitude, campus),
            Amenities: room.Amenities.OrderBy(a => a.ToString(), StringComparer.Ordinal).ToList(),
            SafetyScore: CompareOracle.CalculateSafetyScore(room.IsSafetyVerified, room.SafetyFeatures),
            IsSafetyVerified: room.IsSafetyVerified,
            EstimatedMonthlyTotalVnd: CompareOracle.CalculateEstimatedMonthlyTotalVnd(
                room.MonthlyRentVnd,
                room.ElectricityPriceVndPerKwh,
                room.WaterPriceVnd,
                room.WaterPriceUnit,
                room.InternetFeeVnd,
                room.ParkingFeeVnd),
            ValueMetrics: CompareOracle.CalculateValueMetrics(
                room.MonthlyRentVnd,
                room.DepositVnd,
                room.AreaM2,
                room.ElectricityPriceVndPerKwh,
                room.WaterPriceVnd,
                room.WaterPriceUnit,
                room.InternetFeeVnd,
                room.ParkingFeeVnd,
                room.OtherFeesNote));
    }

    public static void Seed(
        SqliteConnection connection,
        IReadOnlyList<CompareSeedRoom> rooms,
        IReadOnlyList<CompareSeedUser>? users = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(rooms);

        using var tx = connection.BeginTransaction();
        InsertUsers(connection, tx, users ?? CreateUsers());
        InsertRooms(connection, tx, rooms);
        InsertAmenities(connection, tx, rooms);
        InsertSafetyFeatures(connection, tx, rooms);
        InsertPhotos(connection, tx, rooms);
        tx.Commit();
    }

    private static void InsertUsers(
        SqliteConnection connection,
        SqliteTransaction tx,
        IReadOnlyList<CompareSeedUser> users)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, NULL, @role, 'Local',
                NULL, @phoneNumber, NULL, @isVerified, 0,
                NULL, @createdAtUtc, @createdAtUtc, @selectedCampusId, 'en', 1
            );
            """;

        var id = cmd.Parameters.Add("@id", SqliteType.Text);
        var email = cmd.Parameters.Add("@email", SqliteType.Text);
        var normalizedEmail = cmd.Parameters.Add("@normalizedEmail", SqliteType.Text);
        var fullName = cmd.Parameters.Add("@fullName", SqliteType.Text);
        var role = cmd.Parameters.Add("@role", SqliteType.Text);
        var phoneNumber = cmd.Parameters.Add("@phoneNumber", SqliteType.Text);
        var isVerified = cmd.Parameters.Add("@isVerified", SqliteType.Integer);
        var selectedCampusId = cmd.Parameters.Add("@selectedCampusId", SqliteType.Text);
        cmd.Parameters.AddWithValue("@createdAtUtc", CreatedAtUtc);

        foreach (var user in users)
        {
            id.Value = user.Id;
            email.Value = user.Email;
            normalizedEmail.Value = user.Email.ToLowerInvariant();
            fullName.Value = user.FullName;
            role.Value = user.Role;
            phoneNumber.Value = (object?)user.PhoneNumber ?? DBNull.Value;
            isVerified.Value = user.IsVerified ? 1 : 0;
            selectedCampusId.Value = user.SelectedCampusId;
            cmd.ExecuteNonQuery();
        }
    }

    private static void InsertRooms(
        SqliteConnection connection,
        SqliteTransaction tx,
        IReadOnlyList<CompareSeedRoom> rooms)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                MaxOccupants, Furnishing, AvailableFrom, AddressLine, Ward, District, Latitude, Longitude,
                ElectricityPriceVndPerKwh, WaterPriceVnd, WaterPriceUnit, InternetFeeVnd, ParkingFeeVnd,
                OtherFeesNote, Status, StatusReason, NeedsReReview, IsSafetyVerified, VerifiedAtUtc,
                VerifiedByUserId, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, @description, @roomType, @monthlyRentVnd, @depositVnd, @areaM2,
                2, 'Basic', '2026-11-01', @addressLine, 'Tân Thịnh', 'TP. Thái Nguyên', @latitude, @longitude,
                @electricityPriceVndPerKwh, @waterPriceVnd, @waterPriceUnit, @internetFeeVnd, @parkingFeeVnd,
                @otherFeesNote, @status, @statusReason, 0, @isSafetyVerified, @verifiedAtUtc,
                @verifiedByUserId, @publishedAtUtc, @lastUpdatedAtUtc, @createdAtUtc, 1
            );
            """;

        var id = cmd.Parameters.Add("@id", SqliteType.Text);
        var landlordId = cmd.Parameters.Add("@landlordId", SqliteType.Text);
        var title = cmd.Parameters.Add("@title", SqliteType.Text);
        var description = cmd.Parameters.Add("@description", SqliteType.Text);
        var roomType = cmd.Parameters.Add("@roomType", SqliteType.Text);
        var monthlyRentVnd = cmd.Parameters.Add("@monthlyRentVnd", SqliteType.Integer);
        var depositVnd = cmd.Parameters.Add("@depositVnd", SqliteType.Integer);
        var areaM2 = cmd.Parameters.Add("@areaM2", SqliteType.Real);
        var addressLine = cmd.Parameters.Add("@addressLine", SqliteType.Text);
        var latitude = cmd.Parameters.Add("@latitude", SqliteType.Real);
        var longitude = cmd.Parameters.Add("@longitude", SqliteType.Real);
        var electricity = cmd.Parameters.Add("@electricityPriceVndPerKwh", SqliteType.Integer);
        var water = cmd.Parameters.Add("@waterPriceVnd", SqliteType.Integer);
        var waterUnit = cmd.Parameters.Add("@waterPriceUnit", SqliteType.Text);
        var internet = cmd.Parameters.Add("@internetFeeVnd", SqliteType.Integer);
        var parking = cmd.Parameters.Add("@parkingFeeVnd", SqliteType.Integer);
        var otherFeesNote = cmd.Parameters.Add("@otherFeesNote", SqliteType.Text);
        var status = cmd.Parameters.Add("@status", SqliteType.Text);
        var statusReason = cmd.Parameters.Add("@statusReason", SqliteType.Text);
        var isSafetyVerified = cmd.Parameters.Add("@isSafetyVerified", SqliteType.Integer);
        var verifiedAt = cmd.Parameters.Add("@verifiedAtUtc", SqliteType.Text);
        var verifiedBy = cmd.Parameters.Add("@verifiedByUserId", SqliteType.Text);
        var publishedAt = cmd.Parameters.Add("@publishedAtUtc", SqliteType.Text);
        var lastUpdatedAt = cmd.Parameters.Add("@lastUpdatedAtUtc", SqliteType.Text);
        cmd.Parameters.AddWithValue("@createdAtUtc", CreatedAtUtc);

        foreach (var room in rooms)
        {
            var isPublicHistory = room.Status is ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished;
            // docs/erd.md §4.4: a Suspended listing with IsSafetyVerified=true was verified and published before moderation suspended it.
            var hasVerifiedHistory = isPublicHistory || room.IsSafetyVerified;
            id.Value = room.Id;
            landlordId.Value = room.LandlordId;
            title.Value = room.Title;
            description.Value = $"Fixture description for {room.Id}";
            roomType.Value = room.RoomType.ToString();
            monthlyRentVnd.Value = room.MonthlyRentVnd;
            depositVnd.Value = room.DepositVnd;
            areaM2.Value = room.AreaM2;
            addressLine.Value = $"12 {room.Id} Street";
            latitude.Value = room.Latitude;
            longitude.Value = room.Longitude;
            electricity.Value = (object?)room.ElectricityPriceVndPerKwh ?? DBNull.Value;
            water.Value = (object?)room.WaterPriceVnd ?? DBNull.Value;
            waterUnit.Value = room.WaterPriceUnit.HasValue ? room.WaterPriceUnit.Value.ToString() : DBNull.Value;
            internet.Value = (object?)room.InternetFeeVnd ?? DBNull.Value;
            parking.Value = (object?)room.ParkingFeeVnd ?? DBNull.Value;
            otherFeesNote.Value = (object?)room.OtherFeesNote ?? DBNull.Value;
            status.Value = room.Status.ToString();
            statusReason.Value = (object?)room.StatusReason ?? DBNull.Value;
            isSafetyVerified.Value = room.IsSafetyVerified ? 1 : 0;
            verifiedAt.Value = hasVerifiedHistory ? VerifiedAtUtc : DBNull.Value;
            verifiedBy.Value = hasVerifiedHistory ? AdminUserId : DBNull.Value;
            publishedAt.Value = hasVerifiedHistory ? PublishedAtUtc : DBNull.Value;
            lastUpdatedAt.Value = PublishedAtUtc;
            cmd.ExecuteNonQuery();
        }
    }

    private static void InsertAmenities(
        SqliteConnection connection,
        SqliteTransaction tx,
        IReadOnlyList<CompareSeedRoom> rooms)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO RoomAmenities (RoomId, AmenityCode) VALUES (@roomId, @amenityCode);";

        var roomId = cmd.Parameters.Add("@roomId", SqliteType.Text);
        var amenityCode = cmd.Parameters.Add("@amenityCode", SqliteType.Text);

        foreach (var room in rooms)
        {
            foreach (var amenity in room.Amenities)
            {
                roomId.Value = room.Id;
                amenityCode.Value = amenity.ToString();
                cmd.ExecuteNonQuery();
            }
        }
    }

    private static void InsertSafetyFeatures(
        SqliteConnection connection,
        SqliteTransaction tx,
        IReadOnlyList<CompareSeedRoom> rooms)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO RoomSafetyFeatures (RoomId, FeatureCode, IsConfirmed)
            VALUES (@roomId, @featureCode, @isConfirmed);
            """;

        var roomId = cmd.Parameters.Add("@roomId", SqliteType.Text);
        var featureCode = cmd.Parameters.Add("@featureCode", SqliteType.Text);
        var isConfirmed = cmd.Parameters.Add("@isConfirmed", SqliteType.Integer);

        foreach (var room in rooms)
        {
            foreach (var (feature, confirmed) in room.SafetyFeatures)
            {
                roomId.Value = room.Id;
                featureCode.Value = feature.ToString();
                isConfirmed.Value = confirmed ? 1 : 0;
                cmd.ExecuteNonQuery();
            }
        }
    }

    private static void InsertPhotos(
        SqliteConnection connection,
        SqliteTransaction tx,
        IReadOnlyList<CompareSeedRoom> rooms)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO RoomPhotos (
                Id, RoomId, UploadedByUserId, Kind, ContentType, SizeBytes, Width, Height,
                OriginalPath, MediumPath, ThumbPath, SortOrder, CreatedAtUtc, AttachedAtUtc
            ) VALUES (
                @id, @roomId, @uploadedByUserId, @kind, 'image/jpeg', 65536, 1280, 720,
                @mediumPath, @mediumPath, @thumbPath, @sortOrder, @createdAtUtc, @createdAtUtc
            );
            """;

        var id = cmd.Parameters.Add("@id", SqliteType.Text);
        var roomId = cmd.Parameters.Add("@roomId", SqliteType.Text);
        var uploadedBy = cmd.Parameters.Add("@uploadedByUserId", SqliteType.Text);
        var kind = cmd.Parameters.Add("@kind", SqliteType.Text);
        var mediumPath = cmd.Parameters.Add("@mediumPath", SqliteType.Text);
        var thumbPath = cmd.Parameters.Add("@thumbPath", SqliteType.Text);
        var sortOrder = cmd.Parameters.Add("@sortOrder", SqliteType.Integer);
        cmd.Parameters.AddWithValue("@createdAtUtc", CreatedAtUtc);

        foreach (var room in rooms)
        {
            foreach (var photo in room.Photos)
            {
                id.Value = photo.Id;
                roomId.Value = room.Id;
                uploadedBy.Value = room.LandlordId;
                kind.Value = photo.Kind.ToString();
                mediumPath.Value = photo.MediumPath;
                thumbPath.Value = photo.ThumbPath;
                sortOrder.Value = photo.SortOrder;
                cmd.ExecuteNonQuery();
            }
        }
    }
}
