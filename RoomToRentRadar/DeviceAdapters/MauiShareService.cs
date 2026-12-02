using Microsoft.Maui.ApplicationModel.DataTransfer;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary><see cref="IShareService"/> over the platform share sheet.</summary>
public sealed class MauiShareService : IShareService
{
    public Task ShareAsync(string title, string text) =>
        Share.Default.RequestAsync(new ShareTextRequest { Title = title, Text = text });

    public Task ShareFileAsync(string title, string filePath, string contentType) =>
        Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = title,
            File = new ShareFile(filePath, contentType)
        });
}
