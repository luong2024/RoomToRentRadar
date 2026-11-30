using System.Text.Json;

namespace RoomToRentRadar.Services.Media;

public enum PanoramaBridgeMessage
{
    Unknown,
    ViewerReady,
    Ready,
    Error
}

/// <summary>
/// Parses the JSON messages posted by the vendored Pannellum page.
/// Anything that is not a recognisable command is reported as
/// <see cref="PanoramaBridgeMessage.Unknown"/> instead of throwing.
/// </summary>
public static class PanoramaBridgeProtocol
{
    private const string ViewerReadyType = "viewer-ready";
    private const string ReadyType = "ready";
    private const string ErrorType = "error";

    public static PanoramaBridgeMessage Parse(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return PanoramaBridgeMessage.Unknown;
        }

        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;

            // TryGetProperty throws on non-object roots, and GetString throws on
            // non-string values; both are checked before they are reached.
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var typeProperty)
                || typeProperty.ValueKind != JsonValueKind.String)
            {
                return PanoramaBridgeMessage.Unknown;
            }

            return typeProperty.GetString() switch
            {
                ViewerReadyType => PanoramaBridgeMessage.ViewerReady,
                ReadyType => PanoramaBridgeMessage.Ready,
                ErrorType => PanoramaBridgeMessage.Error,
                _ => PanoramaBridgeMessage.Unknown
            };
        }
        catch (JsonException)
        {
            return PanoramaBridgeMessage.Unknown;
        }
    }
}