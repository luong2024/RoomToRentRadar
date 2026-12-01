using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class NearbyAmenitiesCacheEntryConfiguration
    : IEntityTypeConfiguration<NearbyAmenitiesCacheEntry>
{
    public const int MaximumKeyLength = 120;

    public void Configure(EntityTypeBuilder<NearbyAmenitiesCacheEntry> builder)
    {
        builder.ToTable("nearby_amenities_cache");

        builder.HasKey(x => x.Key);
        builder.Property(x => x.Key)
            .HasColumnName("cache_key")
            .HasMaxLength(MaximumKeyLength)
            .IsRequired();
        builder.Property(x => x.PayloadJson)
            .HasColumnName("payload_json")
            .IsRequired();
        builder.Property(x => x.FetchedAtUtc).HasColumnName("fetched_at_utc");
        builder.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
        builder.Property(x => x.StaleUntilUtc).HasColumnName("stale_until_utc");
    }
}
