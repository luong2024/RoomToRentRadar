using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.SqliteDataAccess.Entities;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class NearbyAmenitiesCacheConfiguration
    : IEntityTypeConfiguration<NearbyAmenitiesCacheEntry>
{
    public void Configure(EntityTypeBuilder<NearbyAmenitiesCacheEntry> builder)
    {
        builder.ToTable("nearby_amenities_cache");

        builder.HasKey(entry => entry.CacheKey);
        builder.Property(entry => entry.CacheKey).HasColumnName("cache_key").HasMaxLength(160);
        builder.Property(entry => entry.GeoHash).HasColumnName("geohash").HasMaxLength(12).IsRequired();
        builder.Property(entry => entry.RadiusKm).HasColumnName("radius_km");
        builder.Property(entry => entry.CategoryCodes).HasColumnName("category_codes").HasMaxLength(160).IsRequired();
        builder.Property(entry => entry.PayloadJson).HasColumnName("payload_json").IsRequired();
        builder.Property(entry => entry.FetchedAtUtc).HasColumnName("fetched_at_utc");
        builder.Property(entry => entry.ExpiresAtUtc).HasColumnName("expires_at_utc");
        builder.Property(entry => entry.StaleUntilUtc).HasColumnName("stale_until_utc");
        builder.Property(entry => entry.Attribution).HasColumnName("attribution").HasMaxLength(120).IsRequired();

        builder.HasIndex(entry => entry.ExpiresAtUtc)
            .HasDatabaseName("ix_nearby_amenities_cache_expires_at");
    }
}
