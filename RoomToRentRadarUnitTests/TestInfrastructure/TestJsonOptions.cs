using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Shared <see cref="JsonSerializerOptions"/> matching the API contract (ADR-012: camelCase, string enums).
/// </summary>
public static class TestJsonOptions
{
    public static JsonSerializerOptions Default { get; } = CreateDefault();

    private static JsonSerializerOptions CreateDefault()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
