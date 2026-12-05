using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services.Profile;

/// <summary>Session-scoped stand-ins for the local data the API does not expose yet.</summary>
public sealed class InMemoryProfileDetailsStore : IProfileDetailsStore
{
    private readonly Dictionary<Guid, string> _avatarPaths = [];
    private readonly Dictionary<Guid, UserSettings> _settings = [];

    public string GetAvatarPath(Guid userId)
        => _avatarPaths.TryGetValue(userId, out var avatarPath) ? avatarPath : string.Empty;

    public void SaveAvatarPath(Guid userId, string avatarPath)
        => _avatarPaths[userId] = avatarPath;

    public UserSettings GetSettings(Guid userId)
    {
        if (_settings.TryGetValue(userId, out var existing))
        {
            return existing;
        }

        var seeded = new UserSettings();
        _settings[userId] = seeded;
        return seeded;
    }

    public void SaveSettings(Guid userId, UserSettings settings)
        => _settings[userId] = settings;
}
