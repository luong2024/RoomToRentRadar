using System.Globalization;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Reference data for the university campuses used as distance origins (BR-CMP-01..03, BR-ADM-06, <c>docs/erd.md</c> §4.1).
/// Supports Admin master-data updates with optimistic concurrency (<see cref="Version"/>).
/// </summary>
public sealed class Campus
{
    public const int MaxNameLength = 200;
    public const int MaxShortNameLength = 32;
    public const int MaxAddressLength = 300;

    public string Id { get; }
    public string Name { get; private set; }
    public string ShortName { get; private set; }
    public string? Address { get; private set; }
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public bool IsCoordinatesVerified { get; private set; }
    public bool IsDefault { get; }
    public int SortOrder { get; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    public Campus(
        string id,
        string name,
        string shortName,
        double latitude,
        double longitude,
        bool isDefault,
        int sortOrder,
        string? address = null,
        bool isCoordinatesVerified = false,
        DateTime? updatedAtUtc = null,
        long version = 1)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Campus Id is required.");
        }

        var (normalizedName, normalizedShortName, normalizedAddress) =
            ValidateDetails(name, shortName, address, latitude, longitude);

        if (version < 1)
        {
            throw new DomainValidationException("Campus version must be at least 1.");
        }

        Id = id.Trim();
        Name = normalizedName;
        ShortName = normalizedShortName;
        Address = normalizedAddress;
        Latitude = latitude;
        Longitude = longitude;
        IsCoordinatesVerified = isCoordinatesVerified;
        IsDefault = isDefault;
        SortOrder = sortOrder;
        UpdatedAtUtc = NormalizeUtc(updatedAtUtc);
        Version = version;
    }

    /// <summary>
    /// Updates editable master-data fields (BR-ADM-06) and advances <see cref="Version"/> for optimistic concurrency.
    /// </summary>
    public void UpdateDetails(
        string name,
        string shortName,
        string? address,
        double latitude,
        double longitude,
        bool isCoordinatesVerified,
        DateTime updatedAtUtc)
    {
        var (normalizedName, normalizedShortName, normalizedAddress) =
            ValidateDetails(name, shortName, address, latitude, longitude);

        Name = normalizedName;
        ShortName = normalizedShortName;
        Address = normalizedAddress;
        Latitude = latitude;
        Longitude = longitude;
        IsCoordinatesVerified = isCoordinatesVerified;
        UpdatedAtUtc = EnsureUtc(updatedAtUtc);
        Version++;
    }

    private static (string Name, string ShortName, string? Address) ValidateDetails(
        string name,
        string shortName,
        string? address,
        double latitude,
        double longitude)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainValidationException("Campus name is required.");
        }

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength)
        {
            throw new DomainValidationException($"Campus name cannot exceed {MaxNameLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(shortName))
        {
            throw new DomainValidationException("Campus short name is required.");
        }

        var trimmedShortName = shortName.Trim();
        if (trimmedShortName.Length > MaxShortNameLength)
        {
            throw new DomainValidationException($"Campus short name cannot exceed {MaxShortNameLength} characters.");
        }

        string? normalizedAddress = null;
        if (!string.IsNullOrWhiteSpace(address))
        {
            normalizedAddress = address.Trim();
            if (normalizedAddress.Length > MaxAddressLength)
            {
                throw new DomainValidationException($"Campus address cannot exceed {MaxAddressLength} characters.");
            }
        }

        if (!double.IsFinite(latitude) || latitude < -90 || latitude > 90)
        {
            throw new DomainValidationException("Campus latitude must be finite and between -90 and 90.");
        }

        if (!double.IsFinite(longitude) || longitude < -180 || longitude > 180)
        {
            throw new DomainValidationException("Campus longitude must be finite and between -180 and 180.");
        }

        return (trimmedName, trimmedShortName, normalizedAddress);
    }

    private static DateTime? NormalizeUtc(DateTime? value) =>
        value.HasValue ? EnsureUtc(value.Value) : null;

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
