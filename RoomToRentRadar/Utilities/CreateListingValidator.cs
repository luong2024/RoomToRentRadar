using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Utilities;

public sealed record CreateListingValidationResult(
    bool IsValid,
    string TitleError,
    string DescriptionError,
    string RentError,
    string DepositError,
    string AreaError,
    string AddressError,
    string LandlordNameError,
    string LandlordPhoneError,
    string PhotosError,
    string FormErrorSummary,
    decimal Rent,
    decimal Deposit,
    double Area,
    string NormalizedPhone);

/// <summary>
/// Validator thuần C# cho form đăng tin và kiểm tra file ảnh JPG/PNG &lt;= 10MB (SRP).
/// </summary>
public static class CreateListingValidator
{
    public const int MinimumRequiredPhotos = 3;
    public const int MaxPhotos = 10;
    public const long MaxPhotoSizeBytes = 10L * 1024L * 1024L;
    public const int MinTitleLength = 10;
    public const int MaxTitleLength = 150;
    public const int MinDescriptionLength = 20;
    public const int MaxDescriptionLength = 3000;
    public const decimal MinRent = 300_000m;
    public const decimal MaxRent = 50_000_000m;
    public const double MinArea = 5.0;
    public const double MaxArea = 300.0;

    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png"];
    private static readonly string[] AllowedMimeTypes = ["image/jpeg", "image/jpg", "image/png"];

    public static (bool IsValid, string? ErrorMessage) ValidatePhotoFile(
        string? fileName,
        string? contentType,
        long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return (false, "Tên tệp ảnh không hợp lệ.");
        }

        var ext = Path.GetExtension(fileName.Trim()).ToLowerInvariant();
        var mime = (contentType ?? string.Empty).Trim().ToLowerInvariant();
        var validFormat = AllowedExtensions.Contains(ext) || AllowedMimeTypes.Contains(mime);

        if (!validFormat)
        {
            return (false, $"Tệp \"{fileName}\" không đúng định dạng JPG hoặc PNG.");
        }

        if (sizeBytes <= 0 || sizeBytes > MaxPhotoSizeBytes)
        {
            return (false, $"Ảnh \"{fileName}\" vượt quá giới hạn tối đa 10 MB.");
        }

        return (true, null);
    }

    public static CreateListingValidationResult Validate(
        string? title,
        string? description,
        string? rentText,
        string? depositText,
        string? areaText,
        string? address,
        string? landlordName,
        string? landlordPhone,
        IReadOnlyCollection<ListingPhotoDraftModel> photos)
    {
        var errors = new List<string>();

        var trimmedTitle = (title ?? string.Empty).Trim();
        var titleError = trimmedTitle.Length < MinTitleLength || trimmedTitle.Length > MaxTitleLength
            ? $"Tiêu đề phải từ {MinTitleLength} đến {MaxTitleLength} ký tự."
            : string.Empty;
        if (!string.IsNullOrEmpty(titleError)) errors.Add(titleError);

        var trimmedDescription = (description ?? string.Empty).Trim();
        var descriptionError = trimmedDescription.Length < MinDescriptionLength || trimmedDescription.Length > MaxDescriptionLength
            ? $"Mô tả phải từ {MinDescriptionLength} đến {MaxDescriptionLength} ký tự."
            : string.Empty;
        if (!string.IsNullOrEmpty(descriptionError)) errors.Add(descriptionError);

        var rentError = string.Empty;
        if (!TryParsePositiveDecimal(rentText ?? string.Empty, out var rentValue) || rentValue is < MinRent or > MaxRent)
        {
            rentError = "Giá thuê phải từ 300.000 đến 50.000.000 đ/tháng.";
            errors.Add(rentError);
        }

        var depositError = string.Empty;
        decimal depositValue = 0;
        if (!string.IsNullOrWhiteSpace(depositText) && !TryParseNonNegativeDecimal(depositText, out depositValue))
        {
            depositError = "Tiền cọc phải là số hợp lệ (>= 0).";
            errors.Add(depositError);
        }
        else if (string.IsNullOrWhiteSpace(depositText))
        {
            depositValue = rentValue;
        }

        var areaError = string.Empty;
        if (!TryParseArea(areaText ?? string.Empty, out var areaValue) || areaValue is < MinArea or > MaxArea)
        {
            areaError = "Diện tích phải nằm trong khoảng 5 – 300 m².";
            errors.Add(areaError);
        }

        var addressError = string.IsNullOrWhiteSpace(address) || address.Trim().Length < 8
            ? "Vui lòng nhập địa chỉ cụ thể (ít nhất 8 ký tự)."
            : string.Empty;
        if (!string.IsNullOrEmpty(addressError)) errors.Add(addressError);

        var landlordNameError = string.IsNullOrWhiteSpace(landlordName)
            ? "Vui lòng nhập tên chủ trọ / người liên hệ."
            : string.Empty;
        if (!string.IsNullOrEmpty(landlordNameError)) errors.Add(landlordNameError);

        var normalizedPhone = NormalizeVietnamPhone(landlordPhone);
        var landlordPhoneError = normalizedPhone.Length != 10 || !normalizedPhone.StartsWith('0')
            ? "Số điện thoại liên hệ phải gồm 10 chữ số bắt đầu bằng số 0."
            : string.Empty;
        if (!string.IsNullOrEmpty(landlordPhoneError)) errors.Add(landlordPhoneError);

        var photosError = string.Empty;
        if (photos.Count < MinimumRequiredPhotos)
        {
            photosError = $"Cần tối thiểu {MinimumRequiredPhotos} ảnh thực tế (hiện có {photos.Count} ảnh).";
            errors.Add(photosError);
        }
        else if (photos.Count > MaxPhotos)
        {
            photosError = $"Tối đa {MaxPhotos} ảnh cho mỗi lần đăng tin.";
            errors.Add(photosError);
        }
        else
        {
            var invalidPhoto = photos
                .Select(p => ValidatePhotoFile(p.FileName, p.ContentType, p.SizeBytes))
                .FirstOrDefault(r => !r.IsValid);

            if (!string.IsNullOrEmpty(invalidPhoto.ErrorMessage))
            {
                photosError = invalidPhoto.ErrorMessage;
                errors.Add(photosError);
            }
        }

        var summary = errors.Count > 0
            ? $"Vui lòng kiểm tra {errors.Count} lỗi trước khi gửi: {string.Join(" • ", errors)}"
            : string.Empty;

        return new CreateListingValidationResult(
            IsValid: errors.Count == 0,
            TitleError: titleError,
            DescriptionError: descriptionError,
            RentError: rentError,
            DepositError: depositError,
            AreaError: areaError,
            AddressError: addressError,
            LandlordNameError: landlordNameError,
            LandlordPhoneError: landlordPhoneError,
            PhotosError: photosError,
            FormErrorSummary: summary,
            Rent: rentValue,
            Deposit: depositValue,
            Area: areaValue,
            NormalizedPhone: normalizedPhone);
    }

    public static CreateListingRequestContract BuildRequestContract(
        string title,
        string description,
        CreateListingValidationResult validation,
        string roomType,
        string address,
        IEnumerable<SelectableAmenityModel> amenities,
        CreateListingHouseRulesPayload houseRules,
        string landlordName,
        IEnumerable<ListingPhotoDraftModel> photos) => new()
        {
            CampusId = CreateListingDefaults.DefaultCampusId,
            Title = title.Trim(),
            Description = description.Trim(),
            Rent = validation.Rent,
            Deposit = validation.Deposit,
            Area = validation.Area,
            RoomType = roomType,
            Address = address.Trim(),
            Amenities = amenities.Where(a => a.IsSelected).Select(a => a.Code).ToList(),
            HouseRules = houseRules,
            LandlordName = landlordName.Trim(),
            LandlordPhone = validation.NormalizedPhone,
            Photos = photos.Select(p => new CreateListingPhotoPayload
            {
                FileName = p.FileName,
                ContentType = p.ContentType,
                SizeBytes = p.SizeBytes,
                LocalPathOrUrl = p.LocalPathOrUrl,
                Is360 = p.Is360,
                Order = p.Order
            }).ToList()
        };

    public static string NormalizeVietnamPhone(string? phone)
    {
        var digits = new string((phone ?? string.Empty).Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (digits.StartsWith("+84", StringComparison.Ordinal))
        {
            digits = "0" + digits[3..];
        }
        else if (digits.StartsWith("84", StringComparison.Ordinal) && digits.Length == 11)
        {
            digits = "0" + digits[2..];
        }

        return new string(digits.Where(char.IsDigit).ToArray());
    }

    public static bool TryParsePositiveDecimal(string input, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var digitsOnly = new string(input.Where(char.IsDigit).ToArray());
        return decimal.TryParse(digitsOnly, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    public static bool TryParseNonNegativeDecimal(string input, out decimal value)
    {
        value = 0;
        var digitsOnly = new string(input.Where(char.IsDigit).ToArray());
        return !string.IsNullOrEmpty(digitsOnly)
            && decimal.TryParse(digitsOnly, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value >= 0;
    }

    public static bool TryParseArea(string input, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var normalized = input.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
