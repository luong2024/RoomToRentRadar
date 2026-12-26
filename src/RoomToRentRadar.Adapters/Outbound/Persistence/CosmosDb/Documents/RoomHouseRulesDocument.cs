using System.Globalization;
using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class RoomHouseRulesDocument
{
    public const string CurrentDocumentType = "current";
    public const string RevisionDocumentType = "revision";

    private static readonly string[] CurfewTimeFormats = ["HH:mm", "H:mm", "HH:mm:ss"];

    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonProperty("documentType")]
    public string DocumentType { get; set; } = CurrentDocumentType;

    [JsonProperty("landlordId")]
    public Guid? LandlordId { get; set; }

    [JsonProperty("version")]
    public int Version { get; set; }

    [JsonProperty("quietHours")]
    public string QuietHours { get; set; } = string.Empty;

    [JsonProperty("guestPolicy")]
    public string GuestPolicy { get; set; } = string.Empty;

    [JsonProperty("cookingRules")]
    public string CookingRules { get; set; } = string.Empty;

    [JsonProperty("parkingRules")]
    public string ParkingRules { get; set; } = string.Empty;

    [JsonProperty("additionalRules")]
    public List<string> AdditionalRules { get; set; } = [];

    [JsonProperty("accessHoursType", NullValueHandling = NullValueHandling.Ignore)]
    [JsonConverter(typeof(SafeNullableEnumConverter<AccessHoursType>))]
    public AccessHoursType? AccessHoursType { get; set; }

    [JsonProperty("curfewTime", NullValueHandling = NullValueHandling.Ignore)]
    public string? CurfewTime { get; set; }

    [JsonProperty("livesWithLandlord", NullValueHandling = NullValueHandling.Ignore)]
    public bool? LivesWithLandlord { get; set; }

    [JsonProperty("allowsPets", NullValueHandling = NullValueHandling.Ignore)]
    public bool? AllowsPets { get; set; }

    [JsonProperty("allowsCooking", NullValueHandling = NullValueHandling.Ignore)]
    public bool? AllowsCooking { get; set; }

    [JsonProperty("visitorPolicy", NullValueHandling = NullValueHandling.Ignore)]
    [JsonConverter(typeof(SafeNullableEnumConverter<VisitorPolicy>))]
    public VisitorPolicy? VisitorPolicy { get; set; }

    [JsonProperty("visitorConditions", NullValueHandling = NullValueHandling.Ignore)]
    public string? VisitorConditions { get; set; }

    [JsonProperty("tenantGenderPreference", NullValueHandling = NullValueHandling.Ignore)]
    [JsonConverter(typeof(SafeNullableEnumConverter<TenantGenderPreference>))]
    public TenantGenderPreference? TenantGenderPreference { get; set; }

    [JsonProperty("minimumLeaseMonths", NullValueHandling = NullValueHandling.Ignore)]
    public int? MinimumLeaseMonths { get; set; }

    [JsonProperty("paymentCycleMonths", NullValueHandling = NullValueHandling.Ignore)]
    public int? PaymentCycleMonths { get; set; }

    [JsonProperty("hasRentalContract", NullValueHandling = NullValueHandling.Ignore)]
    public bool? HasRentalContract { get; set; }

    [JsonProperty("changeNote")]
    public string? ChangeNote { get; set; }

    [JsonProperty("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonProperty("updatedByUserId")]
    public Guid UpdatedByUserId { get; set; }

    [JsonProperty("_etag")]
    public string? ETag { get; set; }

    public static RoomHouseRulesDocument FromCurrentDomain(RoomHouseRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var doc = new RoomHouseRulesDocument
        {
            Id = rules.Id,
            RoomId = rules.RoomId,
            DocumentType = CurrentDocumentType,
            LandlordId = rules.LandlordId,
            Version = rules.CurrentVersion,
            QuietHours = rules.CurrentPolicy.QuietHours,
            GuestPolicy = rules.CurrentPolicy.GuestPolicy,
            CookingRules = rules.CurrentPolicy.CookingRules,
            ParkingRules = rules.CurrentPolicy.ParkingRules,
            AdditionalRules = rules.CurrentPolicy.AdditionalRules.ToList(),
            UpdatedAtUtc = rules.UpdatedAtUtc,
            UpdatedByUserId = rules.UpdatedByUserId,
            ETag = rules.ETag
        };

        ApplyPolicyExtendedFields(doc, rules.CurrentPolicy);
        return doc;
    }

    public static RoomHouseRulesDocument FromRevisionDomain(HouseRulesRevision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);

        var doc = new RoomHouseRulesDocument
        {
            Id = $"{RoomHouseRules.BuildId(revision.RoomId)}:v{revision.Version}",
            RoomId = revision.RoomId,
            DocumentType = RevisionDocumentType,
            Version = revision.Version,
            QuietHours = revision.Policy.QuietHours,
            GuestPolicy = revision.Policy.GuestPolicy,
            CookingRules = revision.Policy.CookingRules,
            ParkingRules = revision.Policy.ParkingRules,
            AdditionalRules = revision.Policy.AdditionalRules.ToList(),
            ChangeNote = revision.ChangeNote,
            UpdatedAtUtc = revision.UpdatedAtUtc,
            UpdatedByUserId = revision.UpdatedByUserId
        };

        ApplyPolicyExtendedFields(doc, revision.Policy);
        return doc;
    }

    public RoomHouseRules ToCurrentDomain()
    {
        var policy = BuildPolicy();

        return RoomHouseRules.Rehydrate(
            Id,
            RoomId,
            LandlordId,
            Version,
            policy,
            UpdatedAtUtc,
            UpdatedByUserId,
            ETag);
    }

    public HouseRulesRevision ToRevisionDomain()
    {
        var policy = BuildPolicy();

        return new HouseRulesRevision(
            RoomId,
            Version,
            policy,
            ChangeNote,
            UpdatedByUserId,
            UpdatedAtUtc);
    }

    private HouseRulesPolicy BuildPolicy() =>
        HouseRulesPolicy.Rehydrate(
            quietHours: QuietHours,
            guestPolicy: GuestPolicy,
            cookingRules: CookingRules,
            parkingRules: ParkingRules,
            additionalRules: AdditionalRules,
            accessHoursType: AccessHoursType,
            curfewTime: ParseCurfewTime(CurfewTime),
            livesWithLandlord: LivesWithLandlord,
            allowsPets: AllowsPets,
            allowsCooking: AllowsCooking,
            visitorPolicy: VisitorPolicy,
            visitorConditions: VisitorConditions,
            tenantGenderPreference: TenantGenderPreference,
            minimumLeaseMonths: MinimumLeaseMonths,
            paymentCycleMonths: PaymentCycleMonths,
            hasRentalContract: HasRentalContract);

    private static void ApplyPolicyExtendedFields(RoomHouseRulesDocument doc, HouseRulesPolicy policy)
    {
        doc.AccessHoursType = policy.AccessHoursType;
        doc.CurfewTime = policy.CurfewTime?.ToString("HH:mm", CultureInfo.InvariantCulture);
        doc.LivesWithLandlord = policy.LivesWithLandlord;
        doc.AllowsPets = policy.AllowsPets;
        doc.AllowsCooking = policy.AllowsCooking;
        doc.VisitorPolicy = policy.VisitorPolicy;
        doc.VisitorConditions = policy.VisitorConditions;
        doc.TenantGenderPreference = policy.TenantGenderPreference;
        doc.MinimumLeaseMonths = policy.MinimumLeaseMonths;
        doc.PaymentCycleMonths = policy.PaymentCycleMonths;
        doc.HasRentalContract = policy.HasRentalContract;
    }

    private static TimeOnly? ParseCurfewTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return TimeOnly.TryParseExact(
            raw.Trim(),
            CurfewTimeFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? parsed
            : null;
    }

    private sealed class SafeNullableEnumConverter<TEnum> : JsonConverter<TEnum?> where TEnum : struct, Enum
    {
        public override TEnum? ReadJson(
            JsonReader reader,
            Type objectType,
            TEnum? existingValue,
            bool hasExistingValue,
            JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null)
            {
                return null;
            }

            if (reader.TokenType == JsonToken.String)
            {
                var raw = reader.Value?.ToString();
                if (Enum.TryParse<TEnum>(raw, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
                {
                    return parsed;
                }

                return null;
            }

            if (reader.TokenType == JsonToken.Integer && reader.Value is not null)
            {
                try
                {
                    var intVal = Convert.ToInt32(reader.Value, CultureInfo.InvariantCulture);
                    var enumVal = (TEnum)Enum.ToObject(typeof(TEnum), intVal);
                    return Enum.IsDefined(enumVal) ? enumVal : null;
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }

        public override void WriteJson(JsonWriter writer, TEnum? value, JsonSerializer serializer)
        {
            if (value.HasValue)
            {
                writer.WriteValue(Convert.ToInt32(value.Value, CultureInfo.InvariantCulture));
            }
            else
            {
                writer.WriteNull();
            }
        }
    }
}
