using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomToRentRadar.SqliteDataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddNearbyAmenitiesCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "nearby_amenities_cache",
                columns: table => new
                {
                    cache_key = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    geohash = table.Column<string>(type: "TEXT", maxLength: 12, nullable: false),
                    radius_km = table.Column<double>(type: "REAL", nullable: false),
                    category_codes = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    payload_json = table.Column<string>(type: "TEXT", nullable: false),
                    fetched_at_utc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    stale_until_utc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    attribution = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nearby_amenities_cache", x => x.cache_key);
                });

            migrationBuilder.CreateIndex(
                name: "ix_nearby_amenities_cache_expires_at",
                table: "nearby_amenities_cache",
                column: "expires_at_utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "nearby_amenities_cache");
        }
    }
}
