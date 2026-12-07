using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Data
{
    // ============================================================================
    // TASK OWNER: T09.2 (Lâm Minh Hiếu — US09: Build Listing Create/Edit Service)
    // Only T09.2 edits this file. Overrides SaveListingAsync and UpdateStatusAsync.
    // ============================================================================
    public partial class RoomListingRepository
    {
        /// <summary>
        /// Creates a new listing (forced to PendingReview + IsVerified = false per US09 AC2)
        /// or updates an existing listing owned by the landlord (US09 AC3).
        /// </summary>
        public override async Task<int> SaveListingAsync(RoomListing listing)
        {
            ArgumentNullException.ThrowIfNull(listing);

            await using var conn = await Database.GetOpenConnectionAsync();
            var now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            listing.UpdatedAt = now;

            if (listing.Id <= 0)
            {
                // US09 AC2: New listings always start as PendingReview until Admin verifies.
                listing.Status = Constants.ListingStatuses.PendingReview;
                listing.IsVerified = false;

                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO RoomListing (
                        Title, Description, MonthlyRent, Deposit, Area, RoomType,
                        Address, Ward, Latitude, Longitude, DistanceToCampusKm,
                        MotorbikeMinutes, BusMinutes, WalkMinutes,
                        AmenitiesCsv, ThumbnailUrl, PhotosJson, Panorama360Url,
                        LandlordId, LandlordName, LandlordPhone,
                        Status, IsVerified, SecurityScore,
                        QuietHours, GuestPolicy, CookingRules, ParkingRules,
                        RulesVersion, UpdatedAt
                    ) VALUES (
                        @Title, @Description, @MonthlyRent, @Deposit, @Area, @RoomType,
                        @Address, @Ward, @Latitude, @Longitude, @DistanceToCampusKm,
                        @MotorbikeMinutes, @BusMinutes, @WalkMinutes,
                        @AmenitiesCsv, @ThumbnailUrl, @PhotosJson, @Panorama360Url,
                        @LandlordId, @LandlordName, @LandlordPhone,
                        @Status, @IsVerified, @SecurityScore,
                        @QuietHours, @GuestPolicy, @CookingRules, @ParkingRules,
                        @RulesVersion, @UpdatedAt
                    );
                    SELECT last_insert_rowid();
                    """;

                BindListingParameters(cmd, listing);
                var insertedId = await cmd.ExecuteScalarAsync();
                listing.Id = Convert.ToInt32(insertedId, CultureInfo.InvariantCulture);
                return listing.Id;
            }
            else
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE RoomListing
                    SET Title = @Title,
                        Description = @Description,
                        MonthlyRent = @MonthlyRent,
                        Deposit = @Deposit,
                        Area = @Area,
                        RoomType = @RoomType,
                        Address = @Address,
                        Ward = @Ward,
                        Latitude = @Latitude,
                        Longitude = @Longitude,
                        DistanceToCampusKm = @DistanceToCampusKm,
                        MotorbikeMinutes = @MotorbikeMinutes,
                        BusMinutes = @BusMinutes,
                        WalkMinutes = @WalkMinutes,
                        AmenitiesCsv = @AmenitiesCsv,
                        ThumbnailUrl = @ThumbnailUrl,
                        PhotosJson = @PhotosJson,
                        Panorama360Url = @Panorama360Url,
                        LandlordId = @LandlordId,
                        LandlordName = @LandlordName,
                        LandlordPhone = @LandlordPhone,
                        Status = @Status,
                        IsVerified = @IsVerified,
                        SecurityScore = @SecurityScore,
                        QuietHours = @QuietHours,
                        GuestPolicy = @GuestPolicy,
                        CookingRules = @CookingRules,
                        ParkingRules = @ParkingRules,
                        RulesVersion = @RulesVersion,
                        UpdatedAt = @UpdatedAt
                    WHERE Id = @Id;
                    """;

                cmd.Parameters.AddWithValue("@Id", listing.Id);
                BindListingParameters(cmd, listing);

                var rows = await cmd.ExecuteNonQueryAsync();
                return rows > 0 ? listing.Id : 0;
            }
        }

        /// <summary>
        /// Updates listing moderation/availability status (US09 AC2 &amp; AC3).
        /// </summary>
        public override async Task<bool> UpdateStatusAsync(int roomId, string status, bool isVerified)
        {
            if (roomId <= 0 || !IsAllowedListingStatus(status))
            {
                return false;
            }

            await using var conn = await Database.GetOpenConnectionAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE RoomListing
                SET Status = @Status,
                    IsVerified = @IsVerified,
                    UpdatedAt = @UpdatedAt
                WHERE Id = @Id;
                """;

            cmd.Parameters.AddWithValue("@Id", roomId);
            cmd.Parameters.AddWithValue("@Status", status);
            cmd.Parameters.AddWithValue("@IsVerified", isVerified ? 1 : 0);
            cmd.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        private static bool IsAllowedListingStatus(string? status) =>
            string.Equals(status, Constants.ListingStatuses.Available, StringComparison.Ordinal) ||
            string.Equals(status, Constants.ListingStatuses.PendingReview, StringComparison.Ordinal) ||
            string.Equals(status, Constants.ListingStatuses.Unavailable, StringComparison.Ordinal);

        private static void BindListingParameters(SqliteCommand cmd, RoomListing listing)
        {
            cmd.Parameters.AddWithValue("@Title", listing.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("@Description", listing.Description ?? string.Empty);
            cmd.Parameters.AddWithValue("@MonthlyRent", listing.MonthlyRent);
            cmd.Parameters.AddWithValue("@Deposit", listing.Deposit);
            cmd.Parameters.AddWithValue("@Area", listing.Area);
            cmd.Parameters.AddWithValue("@RoomType", listing.RoomType ?? "Phòng khép kín");
            cmd.Parameters.AddWithValue("@Address", listing.Address ?? string.Empty);
            cmd.Parameters.AddWithValue("@Ward", listing.Ward ?? "Quyết Thắng");
            cmd.Parameters.AddWithValue("@Latitude", listing.Latitude);
            cmd.Parameters.AddWithValue("@Longitude", listing.Longitude);
            cmd.Parameters.AddWithValue("@DistanceToCampusKm", listing.DistanceToCampusKm);
            cmd.Parameters.AddWithValue("@MotorbikeMinutes", listing.MotorbikeMinutes);
            cmd.Parameters.AddWithValue("@BusMinutes", listing.BusMinutes);
            cmd.Parameters.AddWithValue("@WalkMinutes", listing.WalkMinutes);
            cmd.Parameters.AddWithValue("@AmenitiesCsv", listing.AmenitiesCsv ?? string.Empty);
            cmd.Parameters.AddWithValue("@ThumbnailUrl", string.IsNullOrWhiteSpace(listing.ThumbnailUrl) ? "dotnet_bot.png" : listing.ThumbnailUrl);
            cmd.Parameters.AddWithValue("@PhotosJson", string.IsNullOrWhiteSpace(listing.PhotosJson) ? "[]" : listing.PhotosJson);
            cmd.Parameters.AddWithValue("@Panorama360Url", listing.Panorama360Url ?? string.Empty);
            cmd.Parameters.AddWithValue("@LandlordId", listing.LandlordId);
            cmd.Parameters.AddWithValue("@LandlordName", listing.LandlordName ?? string.Empty);
            cmd.Parameters.AddWithValue("@LandlordPhone", listing.LandlordPhone ?? string.Empty);
            cmd.Parameters.AddWithValue("@Status", listing.Status ?? Constants.ListingStatuses.PendingReview);
            cmd.Parameters.AddWithValue("@IsVerified", listing.IsVerified ? 1 : 0);
            cmd.Parameters.AddWithValue("@SecurityScore", listing.SecurityScore);
            cmd.Parameters.AddWithValue("@QuietHours", listing.QuietHours ?? string.Empty);
            cmd.Parameters.AddWithValue("@GuestPolicy", listing.GuestPolicy ?? string.Empty);
            cmd.Parameters.AddWithValue("@CookingRules", listing.CookingRules ?? string.Empty);
            cmd.Parameters.AddWithValue("@ParkingRules", listing.ParkingRules ?? string.Empty);
            cmd.Parameters.AddWithValue("@RulesVersion", listing.RulesVersion);
            cmd.Parameters.AddWithValue("@UpdatedAt", listing.UpdatedAt);
        }
    }
}
