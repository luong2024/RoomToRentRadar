using System.Globalization;
using Newtonsoft.Json.Linq;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

/// <summary>
/// Shared raw-JSON evaluation primitives matching Azure Cosmos DB SQL semantics
/// (undefined vs null distinction, case-sensitive ordinal equality, type ordering, and paging).
/// </summary>
internal static class CosmosRawJson
{
    internal static bool IsDefined(JObject document, string propertyName) =>
        document.TryGetValue(propertyName, StringComparison.Ordinal, out _);

    internal static bool EqualsString(JObject document, string propertyName, string expected) =>
        document.TryGetValue(propertyName, StringComparison.Ordinal, out var token) &&
        token.Type == JTokenType.String &&
        string.Equals(token.Value<string>(), expected, StringComparison.Ordinal);

    internal static bool EqualsBoolean(JObject document, string propertyName, bool expected) =>
        document.TryGetValue(propertyName, StringComparison.Ordinal, out var token) &&
        token.Type == JTokenType.Boolean &&
        token.Value<bool>() == expected;

    internal static bool IsMissingOrBoolean(JObject document, string propertyName, bool expected) =>
        !IsDefined(document, propertyName) || EqualsBoolean(document, propertyName, expected);

    internal static bool IsMissingOrString(JObject document, string propertyName, string expected) =>
        !IsDefined(document, propertyName) || EqualsString(document, propertyName, expected);

    internal static bool TryGetNestedObject(JObject document, string propertyName, out JObject? nested)
    {
        if (document.TryGetValue(propertyName, StringComparison.Ordinal, out var token) &&
            token is JObject obj)
        {
            nested = obj;
            return true;
        }

        nested = null;
        return false;
    }

    internal static bool ArrayContainsPartialObject(
        JObject document,
        string arrayPropertyName,
        Func<JObject, bool> elementPredicate)
    {
        if (!document.TryGetValue(arrayPropertyName, StringComparison.Ordinal, out var token) ||
            token is not JArray array)
        {
            return false;
        }

        foreach (var item in array)
        {
            if (item is JObject element && elementPredicate(element))
            {
                return true;
            }
        }

        return false;
    }

    internal static (int PresenceRank, double Value) GetNumberSortKey(JObject document, string propertyName)
    {
        if (!document.TryGetValue(propertyName, StringComparison.Ordinal, out var token))
        {
            return (0, 0);
        }

        return token.Type switch
        {
            JTokenType.Null => (1, 0),
            JTokenType.Integer or JTokenType.Float => (2, token.Value<double>()),
            _ => (3, 0)
        };
    }

    internal static (int PresenceRank, DateTimeOffset Value) GetDateTimeOffsetSortKey(JObject document, string propertyName)
    {
        if (!document.TryGetValue(propertyName, StringComparison.Ordinal, out var token))
        {
            return (0, DateTimeOffset.MinValue);
        }

        if (token.Type == JTokenType.Null)
        {
            return (1, DateTimeOffset.MinValue);
        }

        if (token.Type == JTokenType.Date)
        {
            return (2, token.ToObject<DateTimeOffset>());
        }

        if (token.Type == JTokenType.String &&
            DateTimeOffset.TryParse(
                token.Value<string>(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            return (2, parsed);
        }

        return (3, DateTimeOffset.MinValue);
    }

    internal static (int PresenceRank, string Value) GetStringSortKey(JObject document, string propertyName)
    {
        if (!document.TryGetValue(propertyName, StringComparison.Ordinal, out var token))
        {
            return (0, string.Empty);
        }

        if (token.Type == JTokenType.Null)
        {
            return (1, string.Empty);
        }

        return token.Type == JTokenType.String
            ? (2, token.Value<string>() ?? string.Empty)
            : (3, string.Empty);
    }

    internal static IReadOnlyList<JObject> ApplyOffsetLimit(IEnumerable<JObject> source, int skip, int take)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        return source.Skip(skip).Take(take).ToList();
    }
}
