using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.SqliteDataAccess.Converters;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class ChatConversationConfiguration : IEntityTypeConfiguration<ChatConversation>
{
    public void Configure(EntityTypeBuilder<ChatConversation> builder)
    {
        builder.ToTable("chat_conversations", table =>
        {
            table.HasCheckConstraint(
                "ck_chat_conversations_status",
                "status IN ('ai_active', 'handoff_pending', 'landlord_active', 'closed')");
            table.HasCheckConstraint(
                "ck_chat_conversations_handoff_reason_length",
                $"handoff_reason IS NULL OR length(handoff_reason) <= {ChatRules.MaxHandoffReasonLength}");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ListingId).HasColumnName("listing_id");
        builder.Property(x => x.StudentId).HasColumnName("student_id");
        builder.Property(x => x.LandlordId).HasColumnName("landlord_id");
        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(24)
            .HasConversion<ChatConversationStatusConverter>()
            .IsRequired();
        builder.Property(x => x.HandoffReason)
            .HasColumnName("handoff_reason")
            .HasMaxLength(ChatRules.MaxHandoffReasonLength);
        builder.Property(x => x.HandoffRequestedAt).HasColumnName("handoff_requested_at");
        builder.Property(x => x.LastMessageAt).HasColumnName("last_message_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        builder.HasIndex(x => new { x.ListingId, x.StudentId })
            .IsUnique()
            .HasDatabaseName("ux_chat_conversations_listing_student");
        builder.HasIndex(x => new { x.StudentId, x.LastMessageAt })
            .HasDatabaseName("ix_chat_conversations_student_last_message");
        builder.HasIndex(x => new { x.LandlordId, x.Status, x.LastMessageAt })
            .HasDatabaseName("ix_chat_conversations_landlord_status_last_message");

        builder.HasOne(x => x.Listing)
            .WithMany()
            .HasForeignKey(x => x.ListingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Student)
            .WithMany()
            .HasForeignKey(x => x.StudentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Landlord)
            .WithMany()
            .HasForeignKey(x => x.LandlordId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
