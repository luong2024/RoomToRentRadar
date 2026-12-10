using System.Net;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.RentalConfirmations;

namespace RoomToRentRadar.Services.RentalConfirmations;

public interface IRentalContractPicker
{
    Task<RentalUpload?> PickAsync(CancellationToken cancellationToken);
}

public sealed class RentalContractPicker : IRentalContractPicker
{
    public async Task<RentalUpload?> PickAsync(CancellationToken cancellationToken)
    {
        var file = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = LocalizationResourceManager.Instance["Rental_ChooseFile"],
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.Android] = new[] { "image/jpeg", "image/png", "application/pdf" },
                [DevicePlatform.iOS] = new[] { "public.jpeg", "public.png", "com.adobe.pdf" },
                [DevicePlatform.MacCatalyst] = new[] { "public.jpeg", "public.png", "com.adobe.pdf" },
                [DevicePlatform.WinUI] = new[] { ".jpg", ".jpeg", ".png", ".pdf" }
            })
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (file is null)
            return null;

        await using var stream = await file.OpenReadAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var count = await stream.ReadAsync(chunk, cancellationToken);
            if (count == 0)
                break;
            if (buffer.Length + count > RentalUpload.MaxBytes)
                throw InvalidFile("file_too_large");
            buffer.Write(chunk, 0, count);
        }

        var bytes = buffer.ToArray();
        var mediaType = DetectMediaType(bytes) ?? throw InvalidFile(bytes.Length == 0 ? "required" : "unsupported_file_type");
        return new RentalUpload(file.FileName, mediaType, bytes);
    }

    private static string? DetectMediaType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("%PDF-"u8))
            return "application/pdf";
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return "image/png";
        return bytes.StartsWith(new byte[] { 255, 216, 255 }) ? "image/jpeg" : null;
    }

    private static RentalRequestException InvalidFile(string code) =>
        new(HttpStatusCode.BadRequest, errors: new Dictionary<string, string[]> { ["contract"] = [code] });
}
