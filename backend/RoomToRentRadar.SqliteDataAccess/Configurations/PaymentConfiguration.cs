using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.SqliteDataAccess.Converters;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", table =>
        {
            table.HasCheckConstraint("ck_payments_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_payments_currency", "currency = 'VND'");
            table.HasCheckConstraint(
                "ck_payments_status",
                "status IN ('pending', 'succeeded', 'failed', 'expired', 'refunded')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.BookingId).HasColumnName("booking_id");
        builder.Property(x => x.TxnRef)
            .HasColumnName("txn_ref")
            .HasMaxLength(PaymentLimits.MaximumTxnRefLength)
            .IsRequired();
        builder.Property(x => x.Amount).HasColumnName("amount");
        builder.Property(x => x.Currency)
            .HasColumnName("currency")
            .HasMaxLength(3)
            .IsRequired();
        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(20)
            .HasConversion<PaymentStatusConverter>()
            .IsRequired();
        builder.Property(x => x.ProviderTransactionId)
            .HasColumnName("provider_transaction_id")
            .HasMaxLength(64);
        builder.Property(x => x.FailureCode)
            .HasColumnName("failure_code")
            .HasMaxLength(20);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");

        builder.HasIndex(x => x.TxnRef)
            .IsUnique()
            .HasDatabaseName("ux_payments_txn_ref");
        builder.HasIndex(x => x.BookingId)
            .HasDatabaseName("ix_payments_booking_id");

        builder.HasOne(x => x.Booking)
            .WithMany(x => x.Payments)
            .HasForeignKey(x => x.BookingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
