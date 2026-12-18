using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class UtilityFeeDocument
{
    [JsonProperty("amount", NullValueHandling = NullValueHandling.Ignore)]
    public decimal? Amount { get; set; }

    [JsonProperty("billingType")]
    public string BillingType { get; set; } = string.Empty;

    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }
}

public sealed class AdditionalFeeDocument
{
    [JsonProperty("name")]
    public string Name { get; set; } = string.Empty;

    [JsonProperty("amount", NullValueHandling = NullValueHandling.Ignore)]
    public decimal? Amount { get; set; }

    [JsonProperty("billingType")]
    public string BillingType { get; set; } = string.Empty;

    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }
}

public sealed class RentalFeesDocument
{
    [JsonProperty("electricityFee", NullValueHandling = NullValueHandling.Ignore)]
    public UtilityFeeDocument? ElectricityFee { get; set; }

    [JsonProperty("waterFee", NullValueHandling = NullValueHandling.Ignore)]
    public UtilityFeeDocument? WaterFee { get; set; }

    [JsonProperty("garbageFee", NullValueHandling = NullValueHandling.Ignore)]
    public UtilityFeeDocument? GarbageFee { get; set; }

    [JsonProperty("internetFee", NullValueHandling = NullValueHandling.Ignore)]
    public UtilityFeeDocument? InternetFee { get; set; }

    [JsonProperty("parkingFee", NullValueHandling = NullValueHandling.Ignore)]
    public UtilityFeeDocument? ParkingFee { get; set; }

    [JsonProperty("otherFees", NullValueHandling = NullValueHandling.Ignore)]
    public List<AdditionalFeeDocument>? OtherFees { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }
}

public sealed class AdministrativeAddressDocument
{
    [JsonProperty("provinceCode")]
    public string ProvinceCode { get; set; } = string.Empty;

    [JsonProperty("wardCode")]
    public string WardCode { get; set; } = string.Empty;

    [JsonProperty("streetAddress")]
    public string StreetAddress { get; set; } = string.Empty;

    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }
}

public sealed class ContactInformationDocument
{
    [JsonProperty("contactName")]
    public string ContactName { get; set; } = string.Empty;

    [JsonProperty("contactPhone")]
    public string ContactPhone { get; set; } = string.Empty;

    [JsonProperty("contactZalo", NullValueHandling = NullValueHandling.Ignore)]
    public string? ContactZalo { get; set; }

    [JsonProperty("landlordType")]
    public string LandlordType { get; set; } = string.Empty;

    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }
}

public sealed class RoomFacilitiesDocument
{
    [JsonProperty("washingMachineType", NullValueHandling = NullValueHandling.Ignore)]
    public string? WashingMachineType { get; set; }

    [JsonProperty("bathroomType", NullValueHandling = NullValueHandling.Ignore)]
    public string? BathroomType { get; set; }

    [JsonProperty("kitchenType", NullValueHandling = NullValueHandling.Ignore)]
    public string? KitchenType { get; set; }

    [JsonProperty("parkingType", NullValueHandling = NullValueHandling.Ignore)]
    public string? ParkingType { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }
}

public sealed class RentalRulesDocument
{
    [JsonProperty("accessHoursType", NullValueHandling = NullValueHandling.Ignore)]
    public string? AccessHoursType { get; set; }

    [JsonProperty("curfewTime", NullValueHandling = NullValueHandling.Ignore)]
    public string? CurfewTime { get; set; }

    [JsonProperty("livesWithLandlord", NullValueHandling = NullValueHandling.Ignore)]
    public bool? LivesWithLandlord { get; set; }

    [JsonProperty("allowsPets", NullValueHandling = NullValueHandling.Ignore)]
    public bool? AllowsPets { get; set; }

    [JsonProperty("allowsCooking", NullValueHandling = NullValueHandling.Ignore)]
    public bool? AllowsCooking { get; set; }

    [JsonProperty("visitorPolicy", NullValueHandling = NullValueHandling.Ignore)]
    public string? VisitorPolicy { get; set; }

    [JsonProperty("visitorConditions", NullValueHandling = NullValueHandling.Ignore)]
    public string? VisitorConditions { get; set; }

    [JsonProperty("tenantGenderPreference", NullValueHandling = NullValueHandling.Ignore)]
    public string? TenantGenderPreference { get; set; }

    [JsonProperty("minimumLeaseMonths", NullValueHandling = NullValueHandling.Ignore)]
    public int? MinimumLeaseMonths { get; set; }

    [JsonProperty("paymentCycleMonths", NullValueHandling = NullValueHandling.Ignore)]
    public int? PaymentCycleMonths { get; set; }

    [JsonProperty("hasRentalContract", NullValueHandling = NullValueHandling.Ignore)]
    public bool? HasRentalContract { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }
}

public sealed class CosmosPoint
{
    [JsonProperty("type")]
    public string Type { get; set; } = "Point";

    [JsonProperty("coordinates")]
    public double[] Coordinates { get; set; } = []; // [longitude, latitude]
}

public sealed class RoomDocument : IProjectionVersionedDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("campusId")]
    public string CampusId { get; set; } = string.Empty;

    [JsonProperty("title")]
    public string Title { get; set; } = string.Empty;

    [JsonProperty("description")]
    public string Description { get; set; } = string.Empty;

    [JsonProperty("price")]
    public decimal Price { get; set; }

    [JsonProperty("area")]
    public double Area { get; set; }

    [JsonProperty("address")]
    public string Address { get; set; } = string.Empty;

    [JsonProperty("thumbnailUrl")]
    public string? ThumbnailUrl { get; set; }

    [JsonProperty("coverImageId", NullValueHandling = NullValueHandling.Ignore)]
    public string? CoverImageId { get; set; }

    [JsonProperty("imageUrls")]
    public List<string> ImageUrls { get; set; } = [];

    [JsonProperty("isVerified")]
    public bool IsVerified { get; set; }

    [JsonProperty("isPublished")]
    public bool IsPublished { get; set; }

    [JsonProperty("requiresAdminApproval", NullValueHandling = NullValueHandling.Ignore)]
    public bool RequiresAdminApproval { get; set; }

    [JsonProperty("galleryStateVersion", NullValueHandling = NullValueHandling.Ignore)]
    public long GalleryStateVersion { get; set; }

    [JsonProperty("status")]
    public int Status { get; set; }

    [JsonProperty("moderationStatus", NullValueHandling = NullValueHandling.Ignore)]
    public int? ModerationStatus { get; set; }

    [JsonProperty("moderatedBy", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? ModeratedBy { get; set; }

    [JsonProperty("moderatedAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? ModeratedAt { get; set; }

    [JsonProperty("rejectionReason", NullValueHandling = NullValueHandling.Ignore)]
    public string? RejectionReason { get; set; }

    [JsonProperty("removalReason", NullValueHandling = NullValueHandling.Ignore)]
    public string? RemovalReason { get; set; }

    [JsonProperty("removedByAdminId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? RemovedByAdminId { get; set; }

    [JsonProperty("removedAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? RemovedAtUtc { get; set; }

    [JsonProperty("reportsReconciled", NullValueHandling = NullValueHandling.Ignore)]
    public bool? ReportsReconciled { get; set; }

    [JsonProperty("deposit")]
    public decimal? Deposit { get; set; }

    [JsonProperty("roomType")]
    public string RoomType { get; set; } = string.Empty;

    [JsonProperty("bedrooms")]
    public int? Bedrooms { get; set; }

    [JsonProperty("bathrooms")]
    public int? Bathrooms { get; set; }

    [JsonProperty("amenities")]
    public List<string> Amenities { get; set; } = [];

    [JsonProperty("houseRules")]
    public List<string> HouseRules { get; set; } = [];

    [JsonProperty("landlordId")]
    public Guid? LandlordId { get; set; }

    [JsonProperty("landlordPhone")]
    public string LandlordPhone { get; set; } = string.Empty;

    [JsonProperty("createdAt")]
    public DateTime CreatedAt { get; set; }

    [JsonProperty("lastUpdatedDate")]
    public DateTime? LastUpdatedDate { get; set; }

    [JsonProperty("latitude")]
    public double? Latitude { get; set; }

    [JsonProperty("longitude")]
    public double? Longitude { get; set; }

    [JsonProperty("location")]
    public CosmosPoint? Location { get; set; }

    [JsonProperty("availableRoomCount", NullValueHandling = NullValueHandling.Ignore)]
    public int? AvailableRoomCount { get; set; }

    [JsonProperty("maxOccupants", NullValueHandling = NullValueHandling.Ignore)]
    public int? MaxOccupants { get; set; }

    [JsonProperty("availableFrom", NullValueHandling = NullValueHandling.Ignore)]
    public string? AvailableFrom { get; set; }

    [JsonProperty("rentalFees", NullValueHandling = NullValueHandling.Ignore)]
    public RentalFeesDocument? RentalFees { get; set; }

    [JsonProperty("administrativeAddress", NullValueHandling = NullValueHandling.Ignore)]
    public AdministrativeAddressDocument? AdministrativeAddress { get; set; }

    [JsonProperty("contactInformation", NullValueHandling = NullValueHandling.Ignore)]
    public ContactInformationDocument? ContactInformation { get; set; }

    [JsonProperty("facilities", NullValueHandling = NullValueHandling.Ignore)]
    public RoomFacilitiesDocument? Facilities { get; set; }

    [JsonProperty("rentalRules", NullValueHandling = NullValueHandling.Ignore)]
    public RentalRulesDocument? RentalRules { get; set; }

    [JsonProperty("projectionVersion")]
    public long ProjectionVersion { get; set; }

    [JsonProperty("pendingVisibilitySyncId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? PendingVisibilitySyncId { get; set; }

    [JsonProperty("pendingPublicationSyncId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? PendingPublicationSyncId { get; set; }

    [JsonProperty("pendingGallerySync", NullValueHandling = NullValueHandling.Ignore)]
    public PendingGallerySyncDocument? PendingGallerySync { get; set; }

    [JsonProperty("lastUpdateIdempotencyKey", NullValueHandling = NullValueHandling.Ignore)]
    public string? LastUpdateIdempotencyKey { get; set; }

    [JsonProperty("lastWriteOperationId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? LastWriteOperationId { get; set; }

    [JsonProperty("isDeleted")]
    public bool IsDeleted { get; set; }

    [JsonProperty("_etag")]
    public string? ETag { get; set; }

    /// <summary>
    /// Captures unmapped or legacy JSON properties from Cosmos DB so document replacements never drop existing fields.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JToken>? AdditionalProperties { get; set; }

    private static readonly HashSet<string> CosmosSystemProperties = new(StringComparer.Ordinal)
    {
        "_rid",
        "_self",
        "_attachments",
        "_ts",
        "_etag"
    };

    /// <summary>
    /// Copies unmapped non-system JSON properties and untouched legacy/unsupported sub-documents
    /// from an existing Cosmos DB document onto this replacement document without resurrecting
    /// fee or rental rule slots that the caller explicitly cleared or replaced.
    /// </summary>
    internal void PreserveUnmappedPropertiesFrom(
        RoomDocument existing,
        RentalFeeFieldMask modifiedFeeFields = RentalFeeFieldMask.None,
        RentalRuleFieldMask modifiedRuleFields = RentalRuleFieldMask.None)
    {
        ArgumentNullException.ThrowIfNull(existing);

        AdditionalProperties = CloneNonSystemProperties(existing.AdditionalProperties);

        PreserveLegacyRentalFees(existing.RentalFees, modifiedFeeFields);

        if (AdministrativeAddress is not null && existing.AdministrativeAddress is not null)
        {
            AdministrativeAddress.AdditionalProperties = CloneNonSystemProperties(existing.AdministrativeAddress.AdditionalProperties);
        }

        if (ContactInformation is not null && existing.ContactInformation is not null)
        {
            ContactInformation.AdditionalProperties = CloneNonSystemProperties(existing.ContactInformation.AdditionalProperties);
        }
        else if (ContactInformation is null &&
                 existing.ContactInformation is not null &&
                 !TryParseEnum<LandlordType>(existing.ContactInformation.LandlordType, out _))
        {
            ContactInformation = new ContactInformationDocument
            {
                ContactName = existing.ContactInformation.ContactName,
                ContactPhone = existing.ContactInformation.ContactPhone,
                ContactZalo = existing.ContactInformation.ContactZalo,
                LandlordType = existing.ContactInformation.LandlordType,
                AdditionalProperties = CloneNonSystemProperties(existing.ContactInformation.AdditionalProperties)
            };
        }

        PreserveLegacyFacilities(existing.Facilities);
        PreserveLegacyRentalRules(existing.RentalRules, modifiedRuleFields);
    }

    private void PreserveLegacyRentalFees(RentalFeesDocument? existingFees, RentalFeeFieldMask modifiedFeeFields)
    {
        if (existingFees is null)
        {
            return;
        }

        var electricity = PreserveUtilityFeeSlot(
            RentalFees?.ElectricityFee,
            existingFees.ElectricityFee,
            modifiedFeeFields.HasFlag(RentalFeeFieldMask.Electricity));
        var water = PreserveUtilityFeeSlot(
            RentalFees?.WaterFee,
            existingFees.WaterFee,
            modifiedFeeFields.HasFlag(RentalFeeFieldMask.Water));
        var garbage = PreserveUtilityFeeSlot(
            RentalFees?.GarbageFee,
            existingFees.GarbageFee,
            modifiedFeeFields.HasFlag(RentalFeeFieldMask.Garbage));
        var internet = PreserveUtilityFeeSlot(
            RentalFees?.InternetFee,
            existingFees.InternetFee,
            modifiedFeeFields.HasFlag(RentalFeeFieldMask.Internet));
        var parking = PreserveUtilityFeeSlot(
            RentalFees?.ParkingFee,
            existingFees.ParkingFee,
            modifiedFeeFields.HasFlag(RentalFeeFieldMask.Parking));
        var otherFees = PreserveOtherFees(
            RentalFees?.OtherFees,
            existingFees.OtherFees,
            modifiedFeeFields.HasFlag(RentalFeeFieldMask.OtherFees));
        var containerAdditional = CloneNonSystemProperties(existingFees.AdditionalProperties);

        var hasAnyFeeContent =
            electricity is not null ||
            water is not null ||
            garbage is not null ||
            internet is not null ||
            parking is not null ||
            (otherFees is { Count: > 0 }) ||
            (containerAdditional is { Count: > 0 } && !modifiedFeeFields.HasFlag(RentalFeeFieldMask.All));

        if (!hasAnyFeeContent)
        {
            return;
        }

        RentalFees ??= new RentalFeesDocument();
        RentalFees.ElectricityFee = electricity;
        RentalFees.WaterFee = water;
        RentalFees.GarbageFee = garbage;
        RentalFees.InternetFee = internet;
        RentalFees.ParkingFee = parking;
        RentalFees.OtherFees = otherFees is { Count: > 0 } ? otherFees : null;
        RentalFees.AdditionalProperties = containerAdditional;
    }

    private static UtilityFeeDocument? PreserveUtilityFeeSlot(
        UtilityFeeDocument? current,
        UtilityFeeDocument? existing,
        bool wasExplicitlyModified)
    {
        if (existing is null)
        {
            return current;
        }

        if (current is not null)
        {
            current.AdditionalProperties = CloneNonSystemProperties(existing.AdditionalProperties);
            return current;
        }

        // Preserve untouched legacy fee entries whose BillingType could not be parsed into FeeBillingType.
        if (!wasExplicitlyModified && !TryParseEnum<FeeBillingType>(existing.BillingType, out _))
        {
            return new UtilityFeeDocument
            {
                Amount = existing.Amount,
                BillingType = existing.BillingType,
                AdditionalProperties = CloneNonSystemProperties(existing.AdditionalProperties)
            };
        }

        return null;
    }

    private static List<AdditionalFeeDocument>? PreserveOtherFees(
        List<AdditionalFeeDocument>? current,
        List<AdditionalFeeDocument>? existing,
        bool wasExplicitlyModified)
    {
        if (existing is null || existing.Count == 0)
        {
            return current;
        }

        var result = current is null ? new List<AdditionalFeeDocument>() : new List<AdditionalFeeDocument>(current);
        var matchedExistingIndices = new HashSet<int>();

        foreach (var item in result)
        {
            var matchIndex = FindMatchingAdditionalFeeIndex(existing, item, matchedExistingIndices);
            if (matchIndex >= 0)
            {
                matchedExistingIndices.Add(matchIndex);
                item.AdditionalProperties = CloneNonSystemProperties(existing[matchIndex].AdditionalProperties);
            }
        }

        // If the caller did not replace/clear otherFees, preserve unparseable legacy entries intact.
        if (!wasExplicitlyModified)
        {
            for (var i = 0; i < existing.Count; i++)
            {
                var legacyItem = existing[i];
                if (legacyItem is null || matchedExistingIndices.Contains(i))
                {
                    continue;
                }

                if (!TryParseEnum<FeeBillingType>(legacyItem.BillingType, out _))
                {
                    result.Add(new AdditionalFeeDocument
                    {
                        Name = legacyItem.Name,
                        Amount = legacyItem.Amount,
                        BillingType = legacyItem.BillingType,
                        AdditionalProperties = CloneNonSystemProperties(legacyItem.AdditionalProperties)
                    });
                }
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static int FindMatchingAdditionalFeeIndex(
        List<AdditionalFeeDocument> existing,
        AdditionalFeeDocument target,
        HashSet<int> usedIndices)
    {
        // Prefer exact match on (Name, BillingType, Amount) before falling back to (Name, BillingType).
        for (var i = 0; i < existing.Count; i++)
        {
            if (usedIndices.Contains(i) || existing[i] is null) continue;
            if (string.Equals(existing[i].Name?.Trim(), target.Name?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing[i].BillingType?.Trim(), target.BillingType?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                existing[i].Amount == target.Amount)
            {
                return i;
            }
        }

        for (var i = 0; i < existing.Count; i++)
        {
            if (usedIndices.Contains(i) || existing[i] is null) continue;
            if (string.Equals(existing[i].Name?.Trim(), target.Name?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(existing[i].BillingType?.Trim(), target.BillingType?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void PreserveLegacyFacilities(RoomFacilitiesDocument? existingFacilities)
    {
        if (existingFacilities is null)
        {
            return;
        }

        var washing = PreserveLegacyFacilityValue(Facilities?.WashingMachineType, existingFacilities.WashingMachineType);
        var bathroom = PreserveLegacyFacilityValue(Facilities?.BathroomType, existingFacilities.BathroomType);
        var kitchen = PreserveLegacyFacilityValue(Facilities?.KitchenType, existingFacilities.KitchenType);
        var parking = PreserveLegacyFacilityValue(Facilities?.ParkingType, existingFacilities.ParkingType);
        var additional = CloneNonSystemProperties(existingFacilities.AdditionalProperties);

        if (washing is null && bathroom is null && kitchen is null && parking is null && additional is not { Count: > 0 })
        {
            return;
        }

        Facilities ??= new RoomFacilitiesDocument();
        Facilities.WashingMachineType = washing;
        Facilities.BathroomType = bathroom;
        Facilities.KitchenType = kitchen;
        Facilities.ParkingType = parking;
        Facilities.AdditionalProperties = additional;
    }

    private static string? PreserveLegacyFacilityValue(string? current, string? existing) =>
        PreserveLegacyEnumValue<FacilityAccessType>(current, existing, wasExplicitlyModified: false);

    private void PreserveLegacyRentalRules(RentalRulesDocument? existingRules, RentalRuleFieldMask modifiedRuleFields)
    {
        if (existingRules is null)
        {
            return;
        }

        var accessHours = PreserveLegacyEnumValue<AccessHoursType>(
            RentalRules?.AccessHoursType,
            existingRules.AccessHoursType,
            modifiedRuleFields.HasFlag(RentalRuleFieldMask.AccessHoursType));
        var curfewTime = PreserveLegacyTimeValue(
            RentalRules?.CurfewTime,
            existingRules.CurfewTime,
            modifiedRuleFields.HasFlag(RentalRuleFieldMask.CurfewTime) ||
            modifiedRuleFields.HasFlag(RentalRuleFieldMask.AccessHoursType));
        var visitorPolicy = PreserveLegacyEnumValue<VisitorPolicy>(
            RentalRules?.VisitorPolicy,
            existingRules.VisitorPolicy,
            modifiedRuleFields.HasFlag(RentalRuleFieldMask.VisitorPolicy));
        var tenantGenderPreference = PreserveLegacyEnumValue<TenantGenderPreference>(
            RentalRules?.TenantGenderPreference,
            existingRules.TenantGenderPreference,
            modifiedRuleFields.HasFlag(RentalRuleFieldMask.TenantGenderPreference));
        var additional = CloneNonSystemProperties(existingRules.AdditionalProperties);

        var hasAnyLegacyContent =
            !string.IsNullOrWhiteSpace(accessHours) ||
            !string.IsNullOrWhiteSpace(curfewTime) ||
            !string.IsNullOrWhiteSpace(visitorPolicy) ||
            !string.IsNullOrWhiteSpace(tenantGenderPreference) ||
            (additional is { Count: > 0 } && !modifiedRuleFields.HasFlag(RentalRuleFieldMask.All));

        if (RentalRules is null && !hasAnyLegacyContent)
        {
            return;
        }

        RentalRules ??= new RentalRulesDocument();
        RentalRules.AccessHoursType = accessHours;
        RentalRules.CurfewTime = curfewTime;
        RentalRules.VisitorPolicy = visitorPolicy;
        RentalRules.TenantGenderPreference = tenantGenderPreference;
        RentalRules.AdditionalProperties = additional;
    }

    private static string? PreserveLegacyEnumValue<TEnum>(
        string? current,
        string? existing,
        bool wasExplicitlyModified) where TEnum : struct, Enum
    {
        if (!string.IsNullOrWhiteSpace(current))
        {
            return current;
        }

        if (wasExplicitlyModified)
        {
            return null;
        }

        return !string.IsNullOrWhiteSpace(existing) && !TryParseEnum<TEnum>(existing, out _)
            ? existing
            : null;
    }

    private static string? PreserveLegacyTimeValue(
        string? current,
        string? existing,
        bool wasExplicitlyModified)
    {
        if (!string.IsNullOrWhiteSpace(current))
        {
            return current;
        }

        if (wasExplicitlyModified)
        {
            return null;
        }

        return !string.IsNullOrWhiteSpace(existing) && ParseOptionalTime(existing) is null
            ? existing
            : null;
    }

    private static Dictionary<string, JToken>? CloneNonSystemProperties(Dictionary<string, JToken>? source)
    {
        if (source is null || source.Count == 0)
        {
            return null;
        }

        Dictionary<string, JToken>? cloned = null;
        foreach (var (key, value) in source)
        {
            if (CosmosSystemProperties.Contains(key))
            {
                continue;
            }

            cloned ??= new Dictionary<string, JToken>(StringComparer.Ordinal);
            cloned[key] = value.DeepClone();
        }

        return cloned;
    }

    /// <summary>
    /// Applies only fields owned by <see cref="RoomListingDocument"/> to an
    /// existing detail document. Detail-only fields, including the gallery,
    /// deposit, room type, amenities, house rules, contact details, and room
    /// counts, must survive listing synchronization.
    /// </summary>
    public static RoomDocument MergeListingFields(
        RoomListingDocument listing,
        RoomDocument? existingDetail)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var detail = existingDetail ?? new RoomDocument { Id = listing.Id };

        detail.Id = listing.Id;
        detail.CampusId = listing.CampusId;
        detail.Title = listing.Title;
        detail.Description = listing.Description;
        detail.Price = listing.MonthlyRentAmount;
        detail.Area = listing.AreaSquareMeters;
        detail.Address = listing.Address;
        detail.ThumbnailUrl = listing.ThumbnailUrl;
        detail.IsVerified = listing.VerificationStatus == 2;
        if (listing.VerificationStatus == 3 || listing.Status == (int)Domain.Enums.RoomStatus.Hidden)
        {
            detail.IsPublished = false;
        }
        else if (listing.IsPublished)
        {
            detail.IsPublished = true;
        }
        detail.Status = listing.Status;
        if (listing.VerificationStatus == 2)
        {
            detail.ModerationStatus = (int)Domain.Enums.ModerationStatus.Approved;
            detail.RequiresAdminApproval = false;
            detail.RejectionReason = null;
            detail.ModeratedBy = listing.ModeratedBy ?? detail.ModeratedBy;
            detail.ModeratedAt = listing.ModeratedAt ?? detail.ModeratedAt;
        }
        else if (listing.VerificationStatus == 3)
        {
            detail.ModerationStatus = (int)Domain.Enums.ModerationStatus.Rejected;
            detail.RequiresAdminApproval = true;
            detail.RejectionReason = listing.RejectionReason ?? detail.RejectionReason;
            detail.ModeratedBy = listing.ModeratedBy ?? detail.ModeratedBy;
            detail.ModeratedAt = listing.ModeratedAt ?? detail.ModeratedAt;
        }
        else if (existingDetail?.ModerationStatus is not ((int)Domain.Enums.ModerationStatus.Rejected or (int)Domain.Enums.ModerationStatus.Unpublished or (int)Domain.Enums.ModerationStatus.Removed))
        {
            detail.ModerationStatus = (int)Domain.Enums.ModerationStatus.Pending;
        }
        detail.LandlordId ??= listing.LandlordId;
        // A listing's creation timestamp is only a valid initial value. It must
        // never overwrite the detail record's actual last-update timestamp.
        detail.LastUpdatedDate ??= listing.CreatedAtUtc;
        detail.Latitude = listing.Latitude;
        detail.Longitude = listing.Longitude;
        detail.Location = new CosmosPoint
        {
            Coordinates = [listing.Longitude, listing.Latitude]
        };

        // Preserve explicitly assigned room owner; backfill from trusted listing source only if missing.
        detail.LandlordId ??= listing.LandlordId;

        // A new document has no gallery yet, so its thumbnail is a reasonable
        // initial image. Existing galleries are never replaced by listing data.
        if (existingDetail is null && !string.IsNullOrWhiteSpace(listing.ThumbnailUrl))
        {
            detail.ImageUrls = [listing.ThumbnailUrl];
        }

        return detail;
    }

    public static RoomDocument FromDomain(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);

        var document = new RoomDocument
        {
            Id = room.Id,
            CampusId = room.CampusId,
            Title = room.Title,
            Description = room.Description,
            Price = room.Price,
            Area = room.Area,
            Address = room.Address,
            ThumbnailUrl = room.ThumbnailUrl,
            CoverImageId = room.CoverImageId,
            ImageUrls = room.ImageUrls?.ToList() ?? [],
            IsVerified = room.IsVerified,
            IsPublished = room.IsPublished,
            RequiresAdminApproval = room.RequiresAdminApproval,
            GalleryStateVersion = room.GalleryStateVersion,
            Status = (int)room.Status,
            ModerationStatus = (int)room.ModerationStatus,
            ModeratedBy = room.ModeratedBy,
            ModeratedAt = room.ModeratedAt,
            RejectionReason = room.RejectionReason,
            RemovalReason = room.RemovalReason,
            RemovedByAdminId = room.RemovedByAdminId,
            RemovedAtUtc = room.RemovedAtUtc,
            Deposit = room.Deposit,
            RoomType = room.RoomType,
            Bedrooms = room.Bedrooms,
            Bathrooms = room.Bathrooms,
            Amenities = room.Amenities?.ToList() ?? [],
            HouseRules = room.HouseRules?.ToList() ?? [],
            LandlordId = room.LandlordId,
            LandlordPhone = room.LandlordPhone,
            LastUpdatedDate = room.LastUpdatedDate,
            CreatedAt = room.CreatedAt != default ? room.CreatedAt : (room.LastUpdatedDate ?? DateTime.UtcNow),
            Latitude = room.Latitude,
            Longitude = room.Longitude,
            AvailableRoomCount = room.AvailableRoomCount,
            MaxOccupants = room.MaxOccupants,
            AvailableFrom = room.AvailableFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RentalFees = ToDocument(room.RentalFees),
            AdministrativeAddress = ToDocument(room.AdministrativeAddress),
            ContactInformation = ToDocument(room.ContactInformation),
            Facilities = ToDocument(room.Facilities),
            RentalRules = ToDocument(room.RentalRules),
            PendingGallerySync = ToDocument(room.PendingGallerySync),
            LastUpdateIdempotencyKey = room.LastUpdateIdempotencyKey,
            LastWriteOperationId = room.LastWriteOperationId
        };

        if (room.GetLocation() is { } location)
        {
            document.SetLocation(location);
        }

        return document;
    }

    internal void SetLocation(GeoLocation location)
    {
        Latitude = location.Latitude;
        Longitude = location.Longitude;
        Location = new CosmosPoint { Coordinates = [location.Longitude, location.Latitude] };
    }

    public Room ToDomain()
    {
        double? lat = Latitude;
        double? lon = Longitude;

        if ((!lat.HasValue || !lon.HasValue) &&
            Location is { Type: "Point", Coordinates: [var longitude, var latitude, ..] })
        {
            lon = longitude;
            lat = latitude;
        }

        var room = new Room
        {
            Id = Id ?? string.Empty,
            CampusId = CampusId ?? string.Empty,
            Title = Title ?? string.Empty,
            Description = Description ?? string.Empty,
            Price = Price,
            Area = Area,
            Address = Address ?? string.Empty,
            ThumbnailUrl = ThumbnailUrl,
            CoverImageId = CoverImageId,
            ImageUrls = ImageUrls ?? [],
            IsVerified = IsVerified,
            IsPublished = IsPublished,
            GalleryStateVersion = GalleryStateVersion,
            Status = (DetailRoomStatus)Status,
            ModeratedBy = ModeratedBy,
            ModeratedAt = ModeratedAt,
            RejectionReason = RejectionReason,
            RemovalReason = RemovalReason,
            RemovedByAdminId = RemovedByAdminId,
            RemovedAtUtc = RemovedAtUtc,
            Deposit = Deposit,
            RoomType = RoomType ?? string.Empty,
            Bedrooms = Bedrooms,
            Bathrooms = Bathrooms,
            Amenities = Amenities ?? [],
            HouseRules = HouseRules ?? [],
            LandlordId = LandlordId,
            LandlordPhone = LandlordPhone ?? string.Empty,
            ConcurrencyToken = ETag,
            LastUpdatedDate = LastUpdatedDate,
            CreatedAt = CreatedAt != default ? CreatedAt : (LastUpdatedDate ?? DateTime.UtcNow),
            Latitude = lat,
            Longitude = lon,
            AvailableRoomCount = AvailableRoomCount,
            MaxOccupants = MaxOccupants,
            AvailableFrom = ParseOptionalDate(AvailableFrom),
            RentalFees = ToDomain(RentalFees),
            AdministrativeAddress = ToDomain(AdministrativeAddress),
            ContactInformation = ToDomain(ContactInformation),
            Facilities = ToDomain(Facilities),
            RentalRules = ToDomain(RentalRules),
            PendingGallerySync = ToDomain(PendingGallerySync),
            LastUpdateIdempotencyKey = LastUpdateIdempotencyKey,
            LastWriteOperationId = LastWriteOperationId
        };

        if (ModerationStatus.HasValue && Enum.IsDefined((Domain.Enums.ModerationStatus)ModerationStatus.Value))
        {
            room.ModerationStatus = (Domain.Enums.ModerationStatus)ModerationStatus.Value;
        }

        room.RequiresAdminApproval = RequiresAdminApproval ||
            room.ModerationStatus is Domain.Enums.ModerationStatus.Rejected or Domain.Enums.ModerationStatus.Removed;

        return room;
    }

    private static RentalFeesDocument? ToDocument(RentalFees? fees)
    {
        if (fees is null || fees.IsEmpty)
        {
            return null;
        }

        return new RentalFeesDocument
        {
            ElectricityFee = ToDocument(fees.ElectricityFee),
            WaterFee = ToDocument(fees.WaterFee),
            GarbageFee = ToDocument(fees.GarbageFee),
            InternetFee = ToDocument(fees.InternetFee),
            ParkingFee = ToDocument(fees.ParkingFee),
            OtherFees = fees.OtherFees.Count == 0
                ? null
                : fees.OtherFees.Select(f => new AdditionalFeeDocument
                {
                    Name = f.Name,
                    Amount = f.Amount,
                    BillingType = f.BillingType.ToString()
                }).ToList()
        };
    }

    private static UtilityFeeDocument? ToDocument(UtilityFee? fee) =>
        fee is null
            ? null
            : new UtilityFeeDocument
            {
                Amount = fee.Amount,
                BillingType = fee.BillingType.ToString()
            };

    private static AdministrativeAddressDocument? ToDocument(AdministrativeAddress? address) =>
        address is null
            ? null
            : new AdministrativeAddressDocument
            {
                ProvinceCode = address.ProvinceCode,
                WardCode = address.WardCode,
                StreetAddress = address.StreetAddress
            };

    private static ContactInformationDocument? ToDocument(ContactInformation? contact) =>
        contact is null
            ? null
            : new ContactInformationDocument
            {
                ContactName = contact.ContactName,
                ContactPhone = contact.ContactPhone,
                ContactZalo = contact.ContactZalo,
                LandlordType = contact.LandlordType.ToString()
            };

    private static RoomFacilitiesDocument? ToDocument(RoomFacilities? facilities) =>
        facilities is null || !facilities.HasAnyValue
            ? null
            : new RoomFacilitiesDocument
            {
                WashingMachineType = facilities.WashingMachineType?.ToString(),
                BathroomType = facilities.BathroomType?.ToString(),
                KitchenType = facilities.KitchenType?.ToString(),
                ParkingType = facilities.ParkingType?.ToString()
            };

    private static RentalRulesDocument? ToDocument(RentalRules? rules) =>
        rules is null || !rules.HasAnyValue
            ? null
            : new RentalRulesDocument
            {
                AccessHoursType = rules.AccessHoursType?.ToString(),
                CurfewTime = rules.CurfewTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                LivesWithLandlord = rules.LivesWithLandlord,
                AllowsPets = rules.AllowsPets,
                AllowsCooking = rules.AllowsCooking,
                VisitorPolicy = rules.VisitorPolicy?.ToString(),
                VisitorConditions = rules.VisitorConditions,
                TenantGenderPreference = rules.TenantGenderPreference?.ToString(),
                MinimumLeaseMonths = rules.MinimumLeaseMonths,
                PaymentCycleMonths = rules.PaymentCycleMonths,
                HasRentalContract = rules.HasRentalContract
            };

    private static RentalFees? ToDomain(RentalFeesDocument? doc)
    {
        if (doc is null)
        {
            return null;
        }

        List<AdditionalFee>? otherFees = null;
        if (doc.OtherFees is not null)
        {
            otherFees = [];
            foreach (var fee in doc.OtherFees)
            {
                if (fee is null || !TryParseEnum<FeeBillingType>(fee.BillingType, out var billingType))
                {
                    continue;
                }

                otherFees.Add(AdditionalFee.Rehydrate(fee.Name, fee.Amount, billingType));
            }
        }

        var result = Domain.ValueObjects.RentalFees.Rehydrate(
            ToDomain(doc.ElectricityFee),
            ToDomain(doc.WaterFee),
            ToDomain(doc.GarbageFee),
            ToDomain(doc.InternetFee),
            ToDomain(doc.ParkingFee),
            otherFees);

        return result.IsEmpty ? null : result;
    }

    private static UtilityFee? ToDomain(UtilityFeeDocument? doc) =>
        doc is not null && TryParseEnum<FeeBillingType>(doc.BillingType, out var billingType)
            ? UtilityFee.Rehydrate(doc.Amount, billingType)
            : null;

    private static AdministrativeAddress? ToDomain(AdministrativeAddressDocument? doc)
    {
        if (doc is null ||
            (string.IsNullOrWhiteSpace(doc.ProvinceCode) &&
             string.IsNullOrWhiteSpace(doc.WardCode) &&
             string.IsNullOrWhiteSpace(doc.StreetAddress)))
        {
            return null;
        }

        return Domain.ValueObjects.AdministrativeAddress.Rehydrate(
            doc.ProvinceCode,
            doc.WardCode,
            doc.StreetAddress);
    }

    private static ContactInformation? ToDomain(ContactInformationDocument? doc)
    {
        if (doc is null || !TryParseEnum<LandlordType>(doc.LandlordType, out var landlordType))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(doc.ContactName) && string.IsNullOrWhiteSpace(doc.ContactPhone))
        {
            return null;
        }

        return Domain.ValueObjects.ContactInformation.Rehydrate(
            doc.ContactName,
            doc.ContactPhone,
            doc.ContactZalo,
            landlordType);
    }

    private static RoomFacilities? ToDomain(RoomFacilitiesDocument? doc)
    {
        if (doc is null)
        {
            return null;
        }

        var result = RoomFacilities.Rehydrate(
            TryParseNullableEnum<FacilityAccessType>(doc.WashingMachineType),
            TryParseNullableEnum<FacilityAccessType>(doc.BathroomType),
            TryParseNullableEnum<FacilityAccessType>(doc.KitchenType),
            TryParseNullableEnum<FacilityAccessType>(doc.ParkingType));

        return result.HasAnyValue ? result : null;
    }

    private static RentalRules? ToDomain(RentalRulesDocument? doc)
    {
        if (doc is null)
        {
            return null;
        }

        var result = Domain.ValueObjects.RentalRules.Rehydrate(
            TryParseNullableEnum<AccessHoursType>(doc.AccessHoursType),
            ParseOptionalTime(doc.CurfewTime),
            doc.LivesWithLandlord,
            doc.AllowsPets,
            doc.AllowsCooking,
            TryParseNullableEnum<VisitorPolicy>(doc.VisitorPolicy),
            doc.VisitorConditions,
            TryParseNullableEnum<TenantGenderPreference>(doc.TenantGenderPreference),
            doc.MinimumLeaseMonths,
            doc.PaymentCycleMonths,
            doc.HasRentalContract);

        return result.HasAnyValue ? result : null;
    }

    private static DateOnly? ParseOptionalDate(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? null
            : DateOnly.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : null;

    private static TimeOnly? ParseOptionalTime(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? null
            : TimeOnly.TryParseExact(raw.Trim(), "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : TimeOnly.TryParseExact(raw.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var shortParsed)
                    ? shortParsed
                    : null;

    private static bool TryParseEnum<TEnum>(string? raw, out TEnum value) where TEnum : struct, Enum
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            Enum.TryParse<TEnum>(raw.Trim(), ignoreCase: true, out value) &&
            Enum.IsDefined(value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static TEnum? TryParseNullableEnum<TEnum>(string? raw) where TEnum : struct, Enum =>
        TryParseEnum<TEnum>(raw, out var parsed) ? parsed : null;

    private static PendingGallerySyncDocument? ToDocument(PendingGallerySyncState? state)
    {
        if (state is null)
        {
            return null;
        }

        return new PendingGallerySyncDocument
        {
            SyncId = state.SyncId,
            ExpectedStateVersion = state.ExpectedStateVersion,
            MinStandardPhotosRequired = state.MinStandardPhotosRequired,
            Photos = state.Photos.Select(p => new PendingGalleryPhotoDocument
            {
                Id = p.Id,
                RoomId = p.RoomId,
                Url = p.Url,
                ThumbnailUrl = p.ThumbnailUrl,
                ObjectKey = p.ObjectKey,
                ThumbnailObjectKey = p.ThumbnailObjectKey,
                ContentType = p.ContentType,
                SizeBytes = p.SizeBytes,
                Width = p.Width,
                Height = p.Height,
                Is360 = p.Is360,
                IsCover = p.IsCover,
                DisplayOrder = p.DisplayOrder,
                Caption = p.Caption,
                UploadedByUserId = p.UploadedByUserId,
                UploadedAtUtc = p.UploadedAtUtc
            }).ToList()
        };
    }

    private static PendingGallerySyncState? ToDomain(PendingGallerySyncDocument? doc)
    {
        if (doc is null || doc.SyncId == Guid.Empty)
        {
            return null;
        }

        return new PendingGallerySyncState(
            doc.SyncId,
            doc.ExpectedStateVersion,
            doc.MinStandardPhotosRequired,
            (doc.Photos ?? []).Select(p => new PendingGalleryPhotoRecord(
                p.Id,
                p.RoomId,
                p.Url,
                p.ThumbnailUrl,
                p.ObjectKey,
                p.ThumbnailObjectKey,
                p.ContentType,
                p.SizeBytes,
                p.Width,
                p.Height,
                p.Is360,
                p.IsCover,
                p.DisplayOrder,
                p.Caption,
                p.UploadedByUserId,
                p.UploadedAtUtc)).ToList());
    }
}

public sealed class PendingGallerySyncDocument
{
    [JsonProperty("syncId")]
    public Guid SyncId { get; set; }

    [JsonProperty("expectedStateVersion", NullValueHandling = NullValueHandling.Ignore)]
    public long? ExpectedStateVersion { get; set; }

    [JsonProperty("minStandardPhotosRequired")]
    public int MinStandardPhotosRequired { get; set; }

    [JsonProperty("photos")]
    public List<PendingGalleryPhotoDocument> Photos { get; set; } = [];
}

public sealed class PendingGalleryPhotoDocument
{
    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonProperty("url")]
    public string Url { get; set; } = string.Empty;

    [JsonProperty("thumbnailUrl")]
    public string ThumbnailUrl { get; set; } = string.Empty;

    [JsonProperty("objectKey")]
    public string ObjectKey { get; set; } = string.Empty;

    [JsonProperty("thumbnailObjectKey")]
    public string ThumbnailObjectKey { get; set; } = string.Empty;

    [JsonProperty("contentType")]
    public string ContentType { get; set; } = "image/jpeg";

    [JsonProperty("sizeBytes")]
    public long SizeBytes { get; set; }

    [JsonProperty("width")]
    public int Width { get; set; }

    [JsonProperty("height")]
    public int Height { get; set; }

    [JsonProperty("is360")]
    public bool Is360 { get; set; }

    [JsonProperty("isCover")]
    public bool IsCover { get; set; }

    [JsonProperty("displayOrder")]
    public int DisplayOrder { get; set; }

    [JsonProperty("caption", NullValueHandling = NullValueHandling.Ignore)]
    public string? Caption { get; set; }

    [JsonProperty("uploadedByUserId")]
    public Guid UploadedByUserId { get; set; }

    [JsonProperty("uploadedAtUtc")]
    public DateTimeOffset UploadedAtUtc { get; set; }
}
