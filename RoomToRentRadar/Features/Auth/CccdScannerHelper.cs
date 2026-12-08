using System.Text.RegularExpressions;

namespace RoomToRentRadar.Features.Auth
{
    public sealed record CccdScanResult(
        bool Success,
        string? ImagePath,
        string CccdNumber,
        string FullName,
        string DateOfBirth,
        string Address,
        string Message,
        bool HasExtractedFields);

    /// <summary>
    /// Captures/picks a Vietnamese Citizen ID (CCCD) photo and extracts identity fields
    /// via Windows OCR (when available) or standard Vietnamese chip-CCCD QR payload parsing.
    /// </summary>
    internal static partial class CccdScannerHelper
    {
        [GeneratedRegex(@"\b\d{12}\b")]
        private static partial Regex TwelveDigitRegex();

        [GeneratedRegex(@"\b(\d{2}[/-]\d{2}[/-]\d{4})\b")]
        private static partial Regex DateRegex();

        public static bool IsCameraSupported => MediaPicker.Default.IsCaptureSupported;

        public static async Task<CccdScanResult> CaptureAndScanAsync()
        {
            if (!MediaPicker.Default.IsCaptureSupported)
            {
                return new CccdScanResult(
                    false,
                    null,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    "Thiết bị chưa hỗ trợ mở camera trực tiếp. Vui lòng chọn ảnh CCCD hoặc quét chuỗi QR.",
                    false);
            }

            var photo = await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions
            {
                Title = "Chụp mặt trước Căn cước công dân"
            });

            return await ProcessPickedPhotoAsync(photo);
        }

        public static async Task<CccdScanResult> PickAndScanAsync()
        {
            var photo = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions
            {
                Title = "Chọn ảnh Căn cước công dân"
            });

            return await ProcessPickedPhotoAsync(photo);
        }

        public static CccdScanResult TryParseQrPayload(string? payload, string? imagePath = null)
        {
            if (string.IsNullOrWhiteSpace(payload))
            {
                return new CccdScanResult(
                    false,
                    imagePath,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    "Chuỗi QR CCCD đang trống.",
                    false);
            }

            // Standard Vietnam chip-CCCD QR format:
            // CCCD|OldCMND|FullName|ddMMyyyy|Gender|Address|IssueDate
            var parts = payload.Trim().Split('|');
            if (parts.Length >= 6 && TwelveDigitRegex().IsMatch(parts[0].Trim()))
            {
                var cccd = parts[0].Trim();
                var fullName = parts[2].Trim();
                var dob = FormatCompactDate(parts[3].Trim());
                var address = parts[5].Trim();

                return new CccdScanResult(
                    true,
                    imagePath,
                    cccd,
                    fullName,
                    dob,
                    address,
                    "Đã đọc thông tin từ mã QR Căn cước công dân.",
                    true);
            }

            // Fallback: try parsing OCR-like free text
            return ParseOcrText(payload, imagePath);
        }

        private static async Task<CccdScanResult> ProcessPickedPhotoAsync(FileResult? photo)
        {
            if (photo is null)
            {
                return new CccdScanResult(
                    false,
                    null,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    "Đã hủy chụp/chọn ảnh CCCD.",
                    false);
            }

            var cachedPath = await CopyToCacheAsync(photo);
            var ocrText = await TryRunOcrAsync(cachedPath);

            if (!string.IsNullOrWhiteSpace(ocrText))
            {
                var parsed = ParseOcrText(ocrText, cachedPath);
                if (parsed.HasExtractedFields)
                    return parsed;
            }

            return new CccdScanResult(
                true,
                cachedPath,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                "Đã tải ảnh CCCD. Vui lòng kiểm tra hoặc bổ sung thông tin CCCD bên dưới (hoặc dán chuỗi QR trên thẻ).",
                false);
        }

        private static async Task<string> CopyToCacheAsync(FileResult photo)
        {
            var extension = Path.GetExtension(photo.FileName);
            if (string.IsNullOrWhiteSpace(extension))
                extension = ".jpg";

            var destinationPath = Path.Combine(
                FileSystem.CacheDirectory,
                $"cccd_{DateTime.UtcNow:yyyyMMddHHmmssfff}{extension}");

            await using var sourceStream = await photo.OpenReadAsync();
            await using var destinationStream = File.Create(destinationPath);
            await sourceStream.CopyToAsync(destinationStream);

            return destinationPath;
        }

        private static async Task<string> TryRunOcrAsync(string localPath)
        {
#if WINDOWS
            try
            {
                var storageFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(localPath);
                using var stream = await storageFile.OpenAsync(Windows.Storage.FileAccessMode.Read);
                var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
                var softwareBitmap = await decoder.GetSoftwareBitmapAsync();

                var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine is not null)
                {
                    var result = await engine.RecognizeAsync(softwareBitmap);
                    return result.Text ?? string.Empty;
                }
            }
            catch
            {
                // Ignore OCR failure on unsupported image formats or missing OCR pack
            }
#else
            await Task.CompletedTask;
#endif
            return string.Empty;
        }

        private static CccdScanResult ParseOcrText(string text, string? imagePath)
        {
            var cccdMatch = TwelveDigitRegex().Match(text);
            var dateMatch = DateRegex().Match(text);

            var lines = text
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            var fullName = ExtractFieldAfterLabel(lines, "Họ và tên", "Full name", "Ho va ten");
            var address = ExtractFieldAfterLabel(lines, "Nơi thường trú", "Place of residence", "Thường trú");

            var hasFields = cccdMatch.Success || !string.IsNullOrWhiteSpace(fullName);
            var message = hasFields
                ? "Đã quét và trích xuất thông tin từ ảnh CCCD. Vui lòng xác nhận lại trước khi đăng ký."
                : "Chưa nhận diện được chữ rõ từ ảnh CCCD. Bạn có thể nhập tay hoặc quét chuỗi QR.";

            return new CccdScanResult(
                true,
                imagePath,
                cccdMatch.Success ? cccdMatch.Value : string.Empty,
                fullName,
                dateMatch.Success ? dateMatch.Value.Replace('-', '/') : string.Empty,
                address,
                message,
                hasFields);
        }

        private static string ExtractFieldAfterLabel(List<string> lines, params string[] labels)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                foreach (var label in labels)
                {
                    var idx = line.IndexOf(label, StringComparison.OrdinalIgnoreCase);
                    if (idx < 0)
                        continue;

                    var colonIdx = line.IndexOf(':', idx);
                    if (colonIdx >= 0 && colonIdx < line.Length - 1)
                    {
                        var inlineValue = line[(colonIdx + 1)..].Trim();
                        if (!string.IsNullOrWhiteSpace(inlineValue))
                            return inlineValue;
                    }

                    if (i + 1 < lines.Count)
                        return lines[i + 1].Trim();
                }
            }

            return string.Empty;
        }

        private static string FormatCompactDate(string raw)
        {
            if (raw.Length == 8 && raw.All(char.IsDigit))
            {
                return $"{raw[..2]}/{raw.Substring(2, 2)}/{raw.Substring(4, 4)}";
            }

            return raw;
        }
    }
}
