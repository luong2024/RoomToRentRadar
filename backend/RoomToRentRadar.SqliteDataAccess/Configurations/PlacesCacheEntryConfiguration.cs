using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.SqliteDataAccess.Configurations;

public sealed class PlacesCacheEntryConfiguration : IEntityTypeConfiguration<PlaceCacheEntry>
{
    public void Configure(EntityTypeBuilder<PlaceCacheEntry> builder)
    {
        builder.ToTable("places_cache_entries");

        builder.HasKey(x => x.CacheKey);
        builder.Property(x => x.CacheKey).HasColumnName("cache_key").HasMaxLength(200);
        builder.Property(x => x.Cell).HasColumnName("cell").HasMaxLength(20).IsRequired();
        builder.Property(x => x.RadiusMeters).HasColumnName("radius_meters");
        builder.Property(x => x.TypesHash).HasColumnName("types_hash").HasMaxLength(64).IsRequired();
        builder.Property(x => x.PayloadJson).HasColumnName("payload_json").IsRequired();
        builder.Property(x => x.Attribution).HasColumnName("attribution").HasMaxLength(200).IsRequired();
        builder.Property(x => x.ProviderId).HasColumnName("provider_id").HasMaxLength(50).IsRequired();
        builder.Property(x => x.FetchedAt).HasColumnName("fetched_at");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");

        builder.HasIndex(x => x.ExpiresAt).HasDatabaseName("ix_places_cache_entries_expires_at");
    }
}
