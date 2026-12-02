using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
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
/// the 2:1 panorama ratio, strip metadata fail-closed, then store the file and the
/// <see cref="RoomPhoto"/> row. A failed INSERT removes the just-written file again.
/// </summary>
/// <remarks>
/// The zero-NuGet decision (implementation_plan §1.3 / ADR-008) rules out re-encoding the image, so no
/// 400 px / 1280 px renditions are generated: the stripped original is stored once and
/// <see cref="RoomPhoto.MediumPath"/>/<see cref="RoomPhoto.ThumbPath"/> point at the same key. The
/// three URL fields therefore resolve to the same file until a resizer task exists.
/// </remarks>
public sealed class UploadPhotoUseCase : IUploadPhotoUseCase
{
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IPhotoStoragePort _storage;
    private readonly IImageProcessorPort _imageProcessor;
    private readonly ILogger<UploadPhotoUseCase> _logger;

    public UploadPhotoUseCase(
        IRoomPhotoRepository photoRepository,
        IPhotoStoragePort storage,
        IImageProcessorPort imageProcessor,
        ILogger<UploadPhotoUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(imageProcessor);
        ArgumentNullException.ThrowIfNull(logger);

        _photoRepository = photoRepository;
        _storage = storage;
        _imageProcessor = imageProcessor;
        _logger = logger;
    }

    public async Task<PhotoUploadDto> ExecuteAsync(UploadPhotoRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.UserId))
        {
            throw new DomainValidationException("The uploader is required.");
        }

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

        if (request.Kind == PhotoKind.Panorama && !PhotoFileRules.IsPanoramaRatio(width, height))
        {
            throw new DomainValidationException(
                "Panorama photos must have a 2:1 aspect ratio (±2%).",
                ProblemCodes.ValidationFailed);
        }

        // Fail-closed strip (BR-MED-04): a processor failure propagates as 415 and nothing is stored.
        // The adapter already returns one bounded, stripped buffer, so no extra copy is made here.
        var processed = await _imageProcessor
            .ProcessAndStripExifAsync(new MemoryStream(buffered, writable: false), extension, ct)
            .ConfigureAwait(false);

        if (processed.IsEmpty)
        {
            throw new UnsupportedMediaTypeException("The image could not be processed.");
        }

        if (processed.Length > PhotoFileRules.MaxFileBytes)
        {
            throw new FileTooLargeException();
        }

        if (!TryParse(format, processed.Span, out var outputStructure) ||
            outputStructure is null ||
            outputStructure.Format != format ||
            outputStructure.Width != width ||
            outputStructure.Height != height ||
            outputStructure.EndOffset != processed.Length ||
            outputStructure.Segments.Any(segment => !segment.Keep))
        {
            // The processor must return a structurally valid, metadata-free image with the same size.
            throw new UnsupportedMediaTypeException("The processed image failed validation.");
        }

        var utcNow = DateTime.UtcNow;
        var photoId = Guid.NewGuid().ToString("N");
        var storageKey = string.Create(
            CultureInfo.InvariantCulture,
            $"rooms/{utcNow:yyyy}/{utcNow:MM}/{photoId}/original{extension}");
        var contentType = format == ImageFormat.Png ? RoomPhoto.PngContentType : RoomPhoto.JpegContentType;

        var photo = RoomPhoto.Reconstitute(
            id: photoId,
            roomId: null,
            uploadedByUserId: request.UserId,
            kind: request.Kind,
            contentType: contentType,
            sizeBytes: processed.Length,
            width: width,
            height: height,
            originalPath: storageKey,
            mediumPath: storageKey,
            thumbPath: storageKey,
            sortOrder: 0,
            createdAtUtc: utcNow);

        // Save first; a storage failure must not delete anything (the adapter cleans its own partial).
        // A non-copying stream view over the processed memory avoids a third buffer for the save.
        if (!MemoryMarshal.TryGetArray(processed, out var segment) || segment.Array is null)
        {
            segment = new ArraySegment<byte>(processed.ToArray());
        }

        using var output = new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false);
        await _storage.SaveAsync(storageKey, output, ct).ConfigureAwait(false);

        try
        {
            await _photoRepository.AddAsync(photo, ct).ConfigureAwait(false);
        }
        catch (Exception insertException)
        {
            // BR-MED-03: never keep a file whose row failed to persist.
            var failures = await PhotoFileCleanup.DeleteAsync(_storage, photo).ConfigureAwait(false);
            foreach (var failure in failures)
            {
                _logger.LogWarning(
                    insertException,
                    "Failed to delete media file {StorageKey} for photo {PhotoId}: {ExceptionType}",
                    failure.StorageKey,
                    photo.Id,
                    failure.ExceptionType);
            }

            throw;
        }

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
