using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.SqliteDataAccess.Converters;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("chat_messages", table =>
        {
            table.HasCheckConstraint(
                "ck_chat_messages_sender_role",
                "sender_role IN ('student', 'ai_assistant', 'landlord', 'system')");
            table.HasCheckConstraint(
                "ck_chat_messages_content_length",
                $"length(content) >= 1 AND length(content) <= {ChatRules.MaxMessageLength}");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ConversationId).HasColumnName("conversation_id");
        builder.Property(x => x.SenderRole)
            .HasColumnName("sender_role")
            .HasMaxLength(20)
            .HasConversion<ChatSenderRoleConverter>()
            .IsRequired();
        builder.Property(x => x.SenderUserId).HasColumnName("sender_user_id");
        builder.Property(x => x.SenderName)
            .HasColumnName("sender_name")
            .HasMaxLength(120)
            .IsRequired();
        builder.Property(x => x.Content)
            .HasColumnName("content")
            .HasMaxLength(ChatRules.MaxMessageLength)
            .IsRequired();
        builder.Property(x => x.SuggestedHandoff).HasColumnName("suggested_handoff");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");

        builder.HasIndex(x => new { x.ConversationId, x.CreatedAt, x.Id })
            .HasDatabaseName("ix_chat_messages_conversation_created_at");

        builder.HasOne(x => x.Conversation)
            .WithMany(c => c.Messages)
            .HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
