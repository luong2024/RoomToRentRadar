using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomToRentRadar.SqliteDataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddListingModerationAlertStateAndOwnerIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "moderation_alert_at",
                table: "listings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_listings_owner_id_updated_at",
                table: "listings",
                columns: new[] { "owner_id", "updated_at" },
                descending: new[] { false, true });

            // Backfill the explicit flag from the legacy timestamp rule: the latest
            // non-dismiss resolution is still active while it is not older than the
            // listing's last owner update.
            migrationBuilder.Sql(
                """
                UPDATE listings
                SET moderation_alert_at = (
                    SELECT MAX(log.created_at)
                    FROM moderation_audit_logs AS log
                    WHERE log.listing_id = listings.id
                      AND log.action = 'resolve'
                      AND log.resolution_action IS NOT NULL
                      AND log.resolution_action <> 'dismiss')
                WHERE EXISTS (
                    SELECT 1
                    FROM moderation_audit_logs AS log
                    WHERE log.listing_id = listings.id
                      AND log.action = 'resolve'
                      AND log.resolution_action IS NOT NULL
                      AND log.resolution_action <> 'dismiss'
                      AND log.created_at >= listings.updated_at);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_listings_owner_id_updated_at",
                table: "listings");

            migrationBuilder.DropColumn(
                name: "moderation_alert_at",
                table: "listings");
        }
    }
}
