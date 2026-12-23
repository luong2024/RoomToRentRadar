using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

/// <summary>
/// Parses multipart/form-data scalar and JSON-string listing fields with presence tracking
/// (distinguishing omitted, explicit null, 0, false, and empty arrays) without modifying global JSON settings.
/// </summary>
internal static class ListingFormJsonParser
{
    private static readonly JsonSerializerOptions LocalEnumOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private static readonly JsonDocumentOptions StrictJsonDocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow
    };

    public static bool TryGetRawField(HttpRequest httpRequest, string fieldName, string? fallbackPropertyValue, out string? rawValue)
    {
        if (httpRequest.HasFormContentType)
        {
            if (httpRequest.Form.Files.GetFile(fieldName) is not null)
            {
                throw new RequestValidationException(fieldName, $"Send {fieldName} once as a text field.");
            }

            if (!httpRequest.Form.TryGetValue(fieldName, out var values))
            {
                rawValue = null;
                return false;
            }

            if (values.Count > 1)
            {
                throw new RequestValidationException(fieldName, $"Send {fieldName} once as a text field.");
            }

            rawValue = values[0];
            return true;
        }

        if (fallbackPropertyValue is null)
        {
            rawValue = null;
            return false;
        }

        rawValue = fallbackPropertyValue;
        return true;
    }

    public static OptionalField<int?> ParseOptionalInt(HttpRequest httpRequest, string fieldName, string? fallbackValue)
    {
        if (!TryGetRawField(httpRequest, fieldName, fallbackValue, out var raw))
        {
            return OptionalField<int?>.Omitted;
        }

        if (IsLiteralNull(raw))
        {
            return OptionalField<int?>.ExplicitNull;
        }

        if (string.IsNullOrWhiteSpace(raw) ||
            raw.Contains('\0') ||
            !int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            throw new RequestValidationException(fieldName, $"{fieldName} must be an integer or null.");
        }

        return OptionalField<int?>.FromValue(parsed);
    }

    public static OptionalField<DateOnly?> ParseOptionalDate(HttpRequest httpRequest, string fieldName, string? fallbackValue)
    {
        if (!TryGetRawField(httpRequest, fieldName, fallbackValue, out var raw))
        {
            return OptionalField<DateOnly?>.Omitted;
        }

        if (string.IsNullOrWhiteSpace(raw) || IsLiteralNull(raw))
        {
            return OptionalField<DateOnly?>.ExplicitNull;
        }

        if (!DateOnly.TryParseExact(raw.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            throw new RequestValidationException(fieldName, $"{fieldName} must use yyyy-MM-dd format.");
        }

        return OptionalField<DateOnly?>.FromValue(parsed);
    }

    public static OptionalField<string?> ParseOptionalText(HttpRequest httpRequest, string fieldName, string? fallbackValue)
    {
        if (!TryGetRawField(httpRequest, fieldName, fallbackValue, out var raw))
        {
            return OptionalField<string?>.Omitted;
        }

        if (raw is null || IsLiteralNull(raw))
        {
            return OptionalField<string?>.ExplicitNull;
        }

        return OptionalField<string?>.FromValue(raw);
    }

    public static OptionalField<RentalFeesPatch?> ParseFees(HttpRequest httpRequest, string? fallbackValue) =>
        ParseJsonObject(httpRequest, "fees", fallbackValue, root => new RentalFeesPatch
        {
            ElectricityFee = ReadUtilityFeeProperty(root, "electricityFee"),
            WaterFee = ReadUtilityFeeProperty(root, "waterFee"),
            GarbageFee = ReadUtilityFeeProperty(root, "garbageFee"),
            InternetFee = ReadUtilityFeeProperty(root, "internetFee"),
            ParkingFee = ReadUtilityFeeProperty(root, "parkingFee")
        });

    public static OptionalField<IReadOnlyList<AdditionalFeeInput>?> ParseOtherFees(HttpRequest httpRequest, string? fallbackValue) =>
        ParseJsonArray(httpRequest, "otherFees", fallbackValue, item =>
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new RequestValidationException("otherFees", "Each additional fee must be a JSON object.");
            }

            var name = ReadOptionalStringProperty(item, "name", "otherFees").Value;
            var amount = ReadOptionalDecimalProperty(item, "amount", "otherFees");
            var billingType = ReadRequiredEnumProperty<FeeBillingType>(item, "billingType", "otherFees");

            return new AdditionalFeeInput(name, amount.Value, billingType);
        });

    public static OptionalField<ContactInformationPatch?> ParseContactInformation(HttpRequest httpRequest, string? fallbackValue) =>
        ParseJsonObject(httpRequest, "contactInformation", fallbackValue, root => new ContactInformationPatch
        {
            ContactName = ReadOptionalStringProperty(root, "contactName", "contactName"),
            ContactPhone = ReadOptionalStringProperty(root, "contactPhone", "contactPhone"),
            ContactZalo = ReadOptionalStringProperty(root, "contactZalo", "contactZalo"),
            LandlordType = ReadOptionalEnumProperty<LandlordType>(root, "landlordType", "landlordType")
        });

    public static OptionalField<IReadOnlyList<string>?> ParseAmenities(HttpRequest httpRequest, string? fallbackValue) =>
        ParseJsonArray(httpRequest, "amenities", fallbackValue, item =>
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new RequestValidationException("amenities", "Each amenity code must be a string.");
            }

            return item.GetString() ?? string.Empty;
        });

    public static OptionalField<RoomFacilitiesPatch?> ParseFacilities(HttpRequest httpRequest, string? fallbackValue) =>
        ParseJsonObject(httpRequest, "facilities", fallbackValue, root => new RoomFacilitiesPatch
        {
            WashingMachineType = ReadOptionalEnumProperty<FacilityAccessType>(root, "washingMachineType", "washingMachineType"),
            BathroomType = ReadOptionalEnumProperty<FacilityAccessType>(root, "bathroomType", "bathroomType"),
            KitchenType = ReadOptionalEnumProperty<FacilityAccessType>(root, "kitchenType", "kitchenType"),
            ParkingType = ReadOptionalEnumProperty<FacilityAccessType>(root, "parkingType", "parkingType")
        });

    public static OptionalField<RentalRulesPatch?> ParseRentalRules(HttpRequest httpRequest, string? fallbackValue) =>
        ParseJsonObject(httpRequest, "rentalRules", fallbackValue, root => new RentalRulesPatch
        {
            AccessHoursType = ReadOptionalEnumProperty<AccessHoursType>(root, "accessHoursType", "accessHoursType"),
            CurfewTime = ReadOptionalTimeProperty(root, "curfewTime", "curfewTime"),
            LivesWithLandlord = ReadOptionalBoolProperty(root, "livesWithLandlord", "livesWithLandlord"),
            AllowsPets = ReadOptionalBoolProperty(root, "allowsPets", "allowsPets"),
            AllowsCooking = ReadOptionalBoolProperty(root, "allowsCooking", "allowsCooking"),
            VisitorPolicy = ReadOptionalEnumProperty<VisitorPolicy>(root, "visitorPolicy", "visitorPolicy"),
            VisitorConditions = ReadOptionalStringProperty(root, "visitorConditions", "visitorConditions"),
            TenantGenderPreference = ReadOptionalEnumProperty<TenantGenderPreference>(root, "tenantGenderPreference", "tenantGenderPreference"),
            MinimumLeaseMonths = ReadOptionalIntProperty(root, "minimumLeaseMonths", "minimumLeaseMonths"),
            PaymentCycleMonths = ReadOptionalIntProperty(root, "paymentCycleMonths", "paymentCycleMonths"),
            HasRentalContract = ReadOptionalBoolProperty(root, "hasRentalContract", "hasRentalContract")
        });

    private static OptionalField<T?> ParseJsonObject<T>(
        HttpRequest httpRequest,
        string fieldName,
        string? fallbackValue,
        Func<JsonElement, T> mapper) where T : class
    {
        if (!TryGetRawField(httpRequest, fieldName, fallbackValue, out var raw))
        {
            return OptionalField<T?>.Omitted;
        }

        using var doc = ParseJsonDocument(fieldName, raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<T?>.ExplicitNull;
        }

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new RequestValidationException(fieldName, $"{fieldName} must be a JSON object.");
        }

        return OptionalField<T?>.FromValue(mapper(doc.RootElement));
    }

    private static OptionalField<IReadOnlyList<T>?> ParseJsonArray<T>(
        HttpRequest httpRequest,
        string fieldName,
        string? fallbackValue,
        Func<JsonElement, T> itemMapper)
    {
        if (!TryGetRawField(httpRequest, fieldName, fallbackValue, out var raw))
        {
            return OptionalField<IReadOnlyList<T>?>.Omitted;
        }

        using var doc = ParseJsonDocument(fieldName, raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<IReadOnlyList<T>?>.ExplicitNull;
        }

        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new RequestValidationException(fieldName, $"{fieldName} must be a JSON array.");
        }

        var list = new List<T>();
        foreach (var element in doc.RootElement.EnumerateArray())
        {
            list.Add(itemMapper(element));
        }

        return OptionalField<IReadOnlyList<T>?>.FromValue(list);
    }

    private static JsonDocument ParseJsonDocument(string fieldName, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('\0'))
        {
            throw new RequestValidationException(fieldName, $"{fieldName} must contain valid JSON.");
        }

        try
        {
            return JsonDocument.Parse(raw, StrictJsonDocumentOptions);
        }
        catch (JsonException)
        {
            throw new RequestValidationException(fieldName, $"{fieldName} contains invalid JSON.");
        }
    }

    private static OptionalField<UtilityFeeInput?> ReadUtilityFeeProperty(JsonElement root, string propertyName)
    {
        if (!TryGetPropertyIgnoreCase(root, propertyName, out var prop))
        {
            return OptionalField<UtilityFeeInput?>.Omitted;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<UtilityFeeInput?>.ExplicitNull;
        }

        if (prop.ValueKind != JsonValueKind.Object)
        {
            throw new RequestValidationException(propertyName, $"{propertyName} must be a JSON object or null.");
        }

        var amount = ReadOptionalDecimalProperty(prop, "amount", propertyName);
        var billingType = ReadRequiredEnumProperty<FeeBillingType>(prop, "billingType", propertyName);
        return OptionalField<UtilityFeeInput?>.FromValue(new UtilityFeeInput(amount.Value, billingType));
    }

    private static OptionalField<string?> ReadOptionalStringProperty(JsonElement obj, string propName, string errorField)
    {
        if (!TryGetPropertyIgnoreCase(obj, propName, out var prop))
        {
            return OptionalField<string?>.Omitted;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<string?>.ExplicitNull;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            throw new RequestValidationException(errorField, $"{propName} must be a string or null.");
        }

        return OptionalField<string?>.FromValue(prop.GetString());
    }

    private static OptionalField<decimal?> ReadOptionalDecimalProperty(JsonElement obj, string propName, string errorField)
    {
        if (!TryGetPropertyIgnoreCase(obj, propName, out var prop))
        {
            return OptionalField<decimal?>.Omitted;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<decimal?>.ExplicitNull;
        }

        if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetDecimal(out var value))
        {
            throw new RequestValidationException(errorField, $"{propName} must be a valid decimal number.");
        }

        return OptionalField<decimal?>.FromValue(value);
    }

    private static OptionalField<int?> ReadOptionalIntProperty(JsonElement obj, string propName, string errorField)
    {
        if (!TryGetPropertyIgnoreCase(obj, propName, out var prop))
        {
            return OptionalField<int?>.Omitted;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<int?>.ExplicitNull;
        }

        if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetInt32(out var value))
        {
            throw new RequestValidationException(errorField, $"{propName} must be a valid integer.");
        }

        return OptionalField<int?>.FromValue(value);
    }

    private static OptionalField<bool?> ReadOptionalBoolProperty(JsonElement obj, string propName, string errorField)
    {
        if (!TryGetPropertyIgnoreCase(obj, propName, out var prop))
        {
            return OptionalField<bool?>.Omitted;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.Null => OptionalField<bool?>.ExplicitNull,
            JsonValueKind.True => OptionalField<bool?>.FromValue(true),
            JsonValueKind.False => OptionalField<bool?>.FromValue(false),
            _ => throw new RequestValidationException(errorField, $"{propName} must be a boolean.")
        };
    }

    private static OptionalField<TimeOnly?> ReadOptionalTimeProperty(JsonElement obj, string propName, string errorField)
    {
        if (!TryGetPropertyIgnoreCase(obj, propName, out var prop))
        {
            return OptionalField<TimeOnly?>.Omitted;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<TimeOnly?>.ExplicitNull;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            throw new RequestValidationException(errorField, $"{propName} must be a time string (HH:mm:ss or HH:mm).");
        }

        var raw = prop.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return OptionalField<TimeOnly?>.ExplicitNull;
        }

        if (!TimeOnly.TryParseExact(raw, "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) &&
            !TimeOnly.TryParseExact(raw, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
        {
            throw new RequestValidationException(errorField, $"{propName} must use HH:mm:ss or HH:mm format.");
        }

        return OptionalField<TimeOnly?>.FromValue(parsed);
    }

    private static OptionalField<TEnum?> ReadOptionalEnumProperty<TEnum>(JsonElement obj, string propName, string errorField)
        where TEnum : struct, Enum
    {
        if (!TryGetPropertyIgnoreCase(obj, propName, out var prop))
        {
            return OptionalField<TEnum?>.Omitted;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return OptionalField<TEnum?>.ExplicitNull;
        }

        return OptionalField<TEnum?>.FromValue(DeserializeStrictEnum<TEnum>(prop, propName, errorField));
    }

    private static TEnum ReadRequiredEnumProperty<TEnum>(JsonElement obj, string propName, string errorField)
        where TEnum : struct, Enum
    {
        if (!TryGetPropertyIgnoreCase(obj, propName, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            throw new RequestValidationException(errorField, $"{propName} is required.");
        }

        return DeserializeStrictEnum<TEnum>(prop, propName, errorField);
    }

    private static TEnum DeserializeStrictEnum<TEnum>(JsonElement element, string propName, string errorField)
        where TEnum : struct, Enum
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            throw new RequestValidationException(errorField, $"{propName} must be a valid string enum value for {typeof(TEnum).Name}.");
        }

        try
        {
            var value = JsonSerializer.Deserialize<TEnum>(element.GetRawText(), LocalEnumOptions);
            if (!Enum.IsDefined(value))
            {
                throw new RequestValidationException(errorField, $"{propName} has an invalid enum value for {typeof(TEnum).Name}.");
            }

            return value;
        }
        catch (JsonException)
        {
            throw new RequestValidationException(errorField, $"{propName} has an invalid enum value for {typeof(TEnum).Name}.");
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string propertyName, out JsonElement value)
    {
        if (obj.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool IsLiteralNull(string? raw) =>
        raw is not null && string.Equals(raw.Trim(), "null", StringComparison.OrdinalIgnoreCase);
}
