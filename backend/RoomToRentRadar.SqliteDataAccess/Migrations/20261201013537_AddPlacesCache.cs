using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomToRentRadar.SqliteDataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddPlacesCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "places_cache_entries",
                columns: table => new
                {
                    cache_key = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    cell = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    radius_meters = table.Column<int>(type: "INTEGER", nullable: false),
                    types_hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    payload_json = table.Column<string>(type: "TEXT", nullable: false),
                    attribution = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    provider_id = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    fetched_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    expires_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_places_cache_entries", x => x.cache_key);
                });

            migrationBuilder.CreateIndex(
                name: "ix_places_cache_entries_expires_at",
                table: "places_cache_entries",
                column: "expires_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "places_cache_entries");
        }
    }
}
