using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services.Profile;

public interface IProfileDetailsStore
{
    string GetAvatarPath(Guid userId);

    void SaveAvatarPath(Guid userId, string avatarPath);

    UserSettings GetSettings(Guid userId);

    void SaveSettings(Guid userId, UserSettings settings);
}
