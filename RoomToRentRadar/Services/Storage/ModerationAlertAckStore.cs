namespace RoomToRentRadar.Services.Storage;

/// <summary>
/// Remembers which moderation alert batch the landlord already acknowledged so the
/// warning popup only appears once per new batch.
/// </summary>
public interface IModerationAlertAckStore
{
    string? GetAcknowledgedKey();

    void SetAcknowledgedKey(string key);
}

public sealed class PreferencesModerationAlertAckStore(IPreferences preferences) : IModerationAlertAckStore
{
    public const string PreferencesKey = "listings.moderation_ack.v1";

    public string? GetAcknowledgedKey()
    {
        var value = preferences.Get(PreferencesKey, string.Empty);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public void SetAcknowledgedKey(string key)
        => preferences.Set(PreferencesKey, key);
}
