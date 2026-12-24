namespace RoomToRentRadar.Services;

public interface IAuthSessionService
{
    bool IsAuthenticated { get; }
    string? UserId { get; }
    string UserRole { get; }
    string? AccessToken { get; }
    event EventHandler? Changed;
    Task RestoreAsync();
    Task SetTokenAsync(string token);
    Task SignOutAsync();
}
