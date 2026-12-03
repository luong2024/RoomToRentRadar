using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Client.Adapters.Session;

/// <summary>
/// Device-local persistence for per-room house rules acknowledgement (BR-HR-03, erd §5).
/// </summary>
public sealed class HouseRulesAcknowledgement : IHouseRulesAcknowledgement
{
    public const string KeyPrefix = "SeenHouseRules:";
    private const string SeenValue = "1";

    private readonly IPreferencesStore _preferences;

    public HouseRulesAcknowledgement(IPreferencesStore preferences)
    {
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
    }

    public bool HasSeen(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        return string.Equals(_preferences.GetString(BuildKey(roomId)), SeenValue, StringComparison.Ordinal);
    }

    public void MarkSeen(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        _preferences.SetString(BuildKey(roomId), SeenValue);
    }

    private static string BuildKey(string roomId) => $"{KeyPrefix}{roomId.Trim()}";
}
