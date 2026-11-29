namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Hands a short text to the platform's share sheet.</summary>
public interface IShareService
{
    Task ShareAsync(string title, string text);
}
