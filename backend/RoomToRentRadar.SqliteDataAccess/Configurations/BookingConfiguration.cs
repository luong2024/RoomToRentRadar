using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.SqliteDataAccess.Converters;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("bookings", table =>
        {
            table.HasCheckConstraint("ck_bookings_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_bookings_currency", "currency = 'VND'");
            table.HasCheckConstraint(
                "ck_bookings_status",
                "status IN ('pending_payment', 'deposited', 'cancelled', 'expired')");
            table.HasCheckConstraint("ck_bookings_expiry", "expires_at >= created_at");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.ListingId).HasColumnName("listing_id");
        builder.Property(x => x.RenterId).HasColumnName("renter_id");
        builder.Property(x => x.Amount).HasColumnName("amount");
        builder.Property(x => x.Currency)
            .HasColumnName("currency")
            .HasMaxLength(3)
            .IsRequired();
        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(20)
            .HasConversion<BookingStatusConverter>()
            .IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.Property(x => x.DepositedAt).HasColumnName("deposited_at");
        builder.Property(x => x.ClosedAt).HasColumnName("closed_at");

        // A room can only have one active deposit reservation at a time; the
        // partial unique index is the last line of defence against concurrent
        // checkouts racing past the pre-checks.
        builder.HasIndex(x => x.ListingId)
            .IsUnique()
            .HasFilter("status IN ('pending_payment', 'deposited')")
            .HasDatabaseName("ux_bookings_listing_id_active");

        // Expiry sweep reads due pending holds oldest-first.
        builder.HasIndex(x => new { x.Status, x.ExpiresAt })
            .HasDatabaseName("ix_bookings_status_expires_at");

        builder.HasOne(x => x.Listing)
            .WithMany()
            .HasForeignKey(x => x.ListingId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Renter)
            .WithMany()
            .HasForeignKey(x => x.RenterId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
