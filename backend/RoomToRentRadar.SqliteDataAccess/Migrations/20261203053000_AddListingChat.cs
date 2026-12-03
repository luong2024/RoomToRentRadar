using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomToRentRadar.SqliteDataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddListingChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chat_conversations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    listing_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    student_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    landlord_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    status = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    handoff_reason = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    handoff_requested_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    last_message_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_conversations", x => x.id);
                    table.CheckConstraint("ck_chat_conversations_handoff_reason_length", "handoff_reason IS NULL OR length(handoff_reason) <= 300");
                    table.CheckConstraint("ck_chat_conversations_status", "status IN ('ai_active', 'handoff_pending', 'landlord_active', 'closed')");
                    table.ForeignKey(
                        name: "FK_chat_conversations_listings_listing_id",
                        column: x => x.listing_id,
                        principalTable: "listings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_chat_conversations_users_landlord_id",
                        column: x => x.landlord_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_chat_conversations_users_student_id",
                        column: x => x.student_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "chat_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    conversation_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    sender_role = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    sender_user_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    sender_name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    content = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    suggested_handoff = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_messages", x => x.id);
                    table.CheckConstraint("ck_chat_messages_content_length", "length(content) >= 1 AND length(content) <= 1000");
                    table.CheckConstraint("ck_chat_messages_sender_role", "sender_role IN ('student', 'ai_assistant', 'landlord', 'system')");
                    table.ForeignKey(
                        name: "FK_chat_messages_chat_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "chat_conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_chat_conversations_landlord_status_last_message",
                table: "chat_conversations",
                columns: new[] { "landlord_id", "status", "last_message_at" });

            migrationBuilder.CreateIndex(
                name: "ix_chat_conversations_student_last_message",
                table: "chat_conversations",
                columns: new[] { "student_id", "last_message_at" });

            migrationBuilder.CreateIndex(
                name: "ux_chat_conversations_listing_student",
                table: "chat_conversations",
                columns: new[] { "listing_id", "student_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_chat_messages_conversation_created_at",
                table: "chat_messages",
                columns: new[] { "conversation_id", "created_at", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_messages");

            migrationBuilder.DropTable(
                name: "chat_conversations");
        }
    }
}
