using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomToRentRadar.SqliteDataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddUserProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_profiles",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    phone = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    date_of_birth = table.Column<DateTime>(type: "TEXT", nullable: true),
                    gender = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    university = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    major = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    academic_year = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    budget = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    preferred_location = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    room_type = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    move_in_date = table.Column<DateTime>(type: "TEXT", nullable: true),
                    rental_duration = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    occupants = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    gender_preference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    has_pets = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_smoker = table.Column<bool>(type: "INTEGER", nullable: false),
                    introduction = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    business_name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    contact_address = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_profiles", x => x.user_id);
                    table.CheckConstraint("ck_user_profiles_gender", "gender IN ('', 'Nam', 'Nữ', 'Khác')");
                    table.ForeignKey(
                        name: "FK_user_profiles_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_profiles");
        }
    }
}
