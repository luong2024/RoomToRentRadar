namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Hands text or a rendered image file to the platform's share sheet.</summary>
public interface IShareService
{
    Task ShareAsync(string title, string text);

    Task ShareFileAsync(string title, string filePath, string contentType);
}
