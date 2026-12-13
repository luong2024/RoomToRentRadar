using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Inbound.UseCases.Photos;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Photos;

/// <summary>
/// <c>operationId: uploadPhoto</c> (US08 AC4 / UC-30, BR-MED-01..04): validate size and magic bytes,
/// strictly parse the whole file (<see cref="ImageStructureValidator"/>), enforce the pixel caps and
/// the 2:1 panorama ratio, then store the metadata-free original plus the medium/thumb renditions
/// (T03.3) together with the <see cref="RoomPhoto"/> row.
/// </summary>
/// <remarks>
/// The rendition pipeline (T03.3, BR-MED-04 / ADR-008) stores three distinct files per photo: the
/// metadata-free original and the JPEG <c>medium</c> (≤ 1280 px / 300,000 B) and <c>thumb</c>
/// (≤ 400 px / 60,000 B) renditions that listing cards and the gallery load progressively
/// (US03 AC3, NFR-03). Files are written sequentially and any failure — a storage error, the INSERT,
/// even cancellation — removes every file already written before the original exception is rethrown.
/// </remarks>
public sealed class UploadPhotoUseCase : IUploadPhotoUseCase
{
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IPhotoStoragePort _storage;
    private readonly IImageProcessorPort _imageProcessor;
    private readonly IUserRepository _userRepository;
    private readonly IClock _clock;
    private readonly ILogger<UploadPhotoUseCase> _logger;

    public UploadPhotoUseCase(
        IRoomPhotoRepository photoRepository,
        IPhotoStoragePort storage,
        IImageProcessorPort imageProcessor,
        IUserRepository userRepository,
        IClock clock,
        ILogger<UploadPhotoUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(imageProcessor);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);

        _photoRepository = photoRepository;
        _storage = storage;
        _imageProcessor = imageProcessor;
        _userRepository = userRepository;
        _clock = clock;
        _logger = logger;
    }

    public async Task<PhotoUploadDto> ExecuteAsync(UploadPhotoRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.UserId))
        {
            throw new DomainValidationException("The uploader is required.");
        }

        // BR-AUTH-03 / C19: uploads are a verified-landlord action, so reload the account instead of
        // trusting a JWT that may predate an Admin lock or unverification.
        await LandlordPublishGuard
            .EnsureVerifiedPublisherAsync(request.UserId, _userRepository, _clock.UtcNow, ct)
            .ConfigureAwait(false);

        if (!Enum.IsDefined(request.Kind))
        {
            throw new DomainValidationException($"Photo kind '{(int)request.Kind}' is not a recognized photo kind.");
        }

        // BR-MED-02: an empty upload is a validation error (400); anything above 10 MB is 413.
        if (request.Length <= 0)
        {
            throw new DomainValidationException("The uploaded file is empty.", ProblemCodes.ValidationFailed);
        }

        if (request.Length > PhotoFileRules.MaxFileBytes)
        {
            throw new FileTooLargeException();
        }

        var content = request.Content
            ?? throw new DomainValidationException("Photo content is required.");

        // Read exactly the declared length: never allocate or buffer more than the declared size.
        var buffered = await ReadDeclaredLengthAsync(content, request.Length, ct).ConfigureAwait(false);

        // BR-MED-02: the real format comes from magic bytes, never from the client file name.
        var extension = PhotoFileRules.DetectExtension(buffered);
        if (extension is null)
        {
            throw new UnsupportedMediaTypeException();
        }

        var format = extension == ".png" ? ImageFormat.Png : ImageFormat.Jpeg;
        if (!TryParse(format, buffered, out var structure) || structure is null)
        {
            throw new UnsupportedMediaTypeException("The uploaded image is malformed or truncated.");
        }

        var width = structure.Width;
        var height = structure.Height;

        // BR-MED-02: 16,384 px per side / 80 MP total.
        if (!PhotoFileRules.IsWithinPixelLimits(width, height))
        {
            throw new DomainValidationException(
                $"Photo dimensions {width}×{height} exceed the {PhotoFileRules.MaxDimensionPx} px / {PhotoFileRules.MaxTotalPixels:N0} px limit.",
                ProblemCodes.ValidationFailed);
        }

        // Panorama fast guard (plan §2 / §3.5): accept either stored orientation — only when both
        // (width, height) and (height, width) deviate from 2:1 is the upload rejected before the
        // expensive decode. A stored-portrait panorama that the processor cannot normalize to 2:1
        // is still caught by the post-processing check on the stored original below.
        if (request.Kind == PhotoKind.Panorama &&
            !PhotoFileRules.IsPanoramaRatio(width, height) &&
            !PhotoFileRules.IsPanoramaRatio(height, width))
        {
            throw new DomainValidationException(
                "Panorama photos must have a 2:1 aspect ratio (±2%).",
                ProblemCodes.ValidationFailed);
        }

        // T03.3: decode the real pixels, normalize EXIF orientation and build the original/medium/thumb
        // set. Processor failures propagate fail-closed (415/400) and nothing is stored.
        var processed = await _imageProcessor.ProcessAsync(buffered.AsMemory(), ct).ConfigureAwait(false);

        // Defense in depth: the processor must respect every format, budget and cleanliness rule.
        var originalContentType = format == ImageFormat.Png ? RoomPhoto.PngContentType : RoomPhoto.JpegContentType;
        ValidateVariant(processed.Original, format, extension, originalContentType, PhotoFileRules.MaxFileBytes, int.MaxValue);
        ValidateVariant(processed.Medium, ImageFormat.Jpeg, ".jpg", RoomPhoto.JpegContentType, PhotoFileRules.MaxMediumBytes, PhotoFileRules.MediumMaxLongEdgePx);
        ValidateVariant(processed.Thumb, ImageFormat.Jpeg, ".jpg", RoomPhoto.JpegContentType, PhotoFileRules.MaxThumbBytes, PhotoFileRules.ThumbMaxLongEdgePx);

        // The pre-check used the encoded header; the stored original must also be a 2:1 panorama.
        if (request.Kind == PhotoKind.Panorama && !PhotoFileRules.IsPanoramaRatio(processed.Original.Width, processed.Original.Height))
        {
            throw new DomainValidationException(
                "Panorama photos must have a 2:1 aspect ratio (±2%).",
                ProblemCodes.ValidationFailed);
        }

        var utcNow = DateTime.UtcNow;
        var photoId = Guid.NewGuid().ToString("N");
        var originalKey = string.Create(
            CultureInfo.InvariantCulture,
            $"rooms/{utcNow:yyyy}/{utcNow:MM}/{photoId}/original{processed.Original.Extension}");
        var mediumKey = string.Create(
            CultureInfo.InvariantCulture,
            $"rooms/{utcNow:yyyy}/{utcNow:MM}/{photoId}/medium.jpg");
        var thumbKey = string.Create(
            CultureInfo.InvariantCulture,
            $"rooms/{utcNow:yyyy}/{utcNow:MM}/{photoId}/thumb.jpg");

        var photo = RoomPhoto.Reconstitute(
            id: photoId,
            roomId: null,
            uploadedByUserId: request.UserId,
            kind: request.Kind,
            contentType: processed.Original.ContentType,
            sizeBytes: processed.Original.Bytes.Length,
            width: processed.Original.Width,
            height: processed.Original.Height,
            originalPath: originalKey,
            mediumPath: mediumKey,
            thumbPath: thumbKey,
            sortOrder: 0,
            createdAtUtc: utcNow);

        // BR-MED-03: write the three files first (the storage adapter cleans its own partial write),
        // then the row. A key enters savedKeys only after its SaveAsync succeeded, so the rollback
        // below deletes exactly the files that exist — with CancellationToken.None, so a cancelled
        // request never leaves an orphan behind either.
        var savedKeys = new List<string>(3);
        try
        {
            await SaveVariantAsync(originalKey, processed.Original, ct).ConfigureAwait(false);
            savedKeys.Add(originalKey);
            await SaveVariantAsync(mediumKey, processed.Medium, ct).ConfigureAwait(false);
            savedKeys.Add(mediumKey);
            await SaveVariantAsync(thumbKey, processed.Thumb, ct).ConfigureAwait(false);
            savedKeys.Add(thumbKey);

            await _photoRepository.AddAsync(photo, ct).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            if (savedKeys.Count > 0)
            {
                var failures = await PhotoFileCleanup.DeleteKeysAsync(_storage, savedKeys).ConfigureAwait(false);
                foreach (var deleteFailure in failures)
                {
                    _logger.LogWarning(
                        failure,
                        "Failed to delete media file {StorageKey} for photo {PhotoId}: {ExceptionType}",
                        deleteFailure.StorageKey,
                        photo.Id,
                        deleteFailure.ExceptionType);
                }
            }

            throw;
        }

        _logger.LogInformation(
            "Stored photo {PhotoId} ({Kind}): original {OriginalBytes} B, medium {MediumBytes} B, thumb {ThumbBytes} B",
            photo.Id,
            photo.Kind,
            processed.Original.Bytes.Length,
            processed.Medium.Bytes.Length,
            processed.Thumb.Bytes.Length);

        return new PhotoUploadDto(
            Id: photo.Id,
            Kind: photo.Kind,
            ThumbUrl: _storage.GetPublicUrl(photo.ThumbPath),
            MediumUrl: _storage.GetPublicUrl(photo.MediumPath),
            Width: photo.Width,
            Height: photo.Height,
            SizeBytes: photo.SizeBytes);
    }

    /// <summary>
    /// Saves one rendition with a non-copying stream view over its memory (falling back to a copy only
    /// when the buffer is not array-backed).
    /// </summary>
    private async Task SaveVariantAsync(string storageKey, ProcessedPhotoVariant variant, CancellationToken ct)
    {
        if (!MemoryMarshal.TryGetArray<byte>(variant.Bytes, out var segment) || segment.Array is null)
        {
            segment = new ArraySegment<byte>(variant.Bytes.ToArray());
        }

        using var content = new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false);
        await _storage.SaveAsync(storageKey, content, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Defense-in-depth check of one processed variant (T03.3): non-empty within its byte budget, the
    /// expected extension/content type, within its long-edge ceiling, and a complete, metadata-free
    /// structure whose header dimensions match the reported ones.
    /// </summary>
    private static void ValidateVariant(
        ProcessedPhotoVariant variant,
        ImageFormat format,
        string expectedExtension,
        string expectedContentType,
        long maxBytes,
        int maxLongEdgePx)
    {
        if (variant.Bytes.IsEmpty ||
            variant.Bytes.Length > maxBytes ||
            variant.Width <= 0 ||
            variant.Height <= 0 ||
            Math.Max(variant.Width, variant.Height) > maxLongEdgePx ||
            !string.Equals(variant.Extension, expectedExtension, StringComparison.Ordinal) ||
            !string.Equals(variant.ContentType, expectedContentType, StringComparison.Ordinal))
        {
            throw new UnsupportedMediaTypeException("The processed image failed validation.");
        }

        if (!TryParse(format, variant.Bytes.Span, out var structure) ||
            structure is null ||
            structure.Format != format ||
            structure.EndOffset != variant.Bytes.Length ||
            structure.Segments.Any(segment => !segment.Keep) ||
            structure.Width != variant.Width ||
            structure.Height != variant.Height)
        {
            // The processor must return structurally valid, metadata-free images of the reported size.
            throw new UnsupportedMediaTypeException("The processed image failed validation.");
        }
    }

    /// <summary>
    /// Buffers exactly <paramref name="declaredLength"/> bytes. A shorter stream and a longer stream
    /// are both validation errors (400), and no byte beyond the declared length is ever buffered.
    /// </summary>
    private static async Task<byte[]> ReadDeclaredLengthAsync(
        Stream source,
        long declaredLength,
        CancellationToken ct)
    {
        var buffer = new byte[(int)declaredLength];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await source.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        if (total < buffer.Length)
        {
            throw new DomainValidationException(
                "The uploaded file is shorter than its declared length.",
                ProblemCodes.ValidationFailed);
        }

        // One extra read detects a stream that contains more bytes than it declared.
        if (await source.ReadAsync(new byte[1], ct).ConfigureAwait(false) > 0)
        {
            throw new DomainValidationException(
                "The uploaded file is larger than its declared length.",
                ProblemCodes.ValidationFailed);
        }

        return buffer;
    }

    private static bool TryParse(ImageFormat format, ReadOnlySpan<byte> data, out ImageStructure? structure)
    {
        if (format == ImageFormat.Png)
        {
            return ImageStructureValidator.TryParsePng(data, out structure);
        }

        return ImageStructureValidator.TryParseJpeg(data, out structure);
    }
}
