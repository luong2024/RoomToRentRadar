namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// One stored rendition of an uploaded photo (T03.3 / NFR-03). <see cref="Bytes"/> is the complete
/// encoded file, <see cref="Extension"/> (<c>".jpg"</c> / <c>".png"</c>) and
/// <see cref="ContentType"/> describe its format, and <see cref="Width"/>/<see cref="Height"/> are
/// the dimensions of the encoded pixels as displayed (EXIF orientation already applied).
/// </summary>
public sealed record ProcessedPhotoVariant(
    ReadOnlyMemory<byte> Bytes,
    string ContentType,
    string Extension,
    int Width,
    int Height);

/// <summary>
/// The three physical files stored per uploaded photo (ADR-008): the metadata-free
/// <see cref="Original"/> plus the JPEG <see cref="Medium"/> (≤ 1280 px long edge / 300,000 B) and
/// <see cref="Thumb"/> (≤ 400 px long edge / 60,000 B) renditions used by lists and the gallery
/// (US03 AC3, NFR-03).
/// </summary>
public sealed record ProcessedPhotoSet(
    ProcessedPhotoVariant Original,
    ProcessedPhotoVariant Medium,
    ProcessedPhotoVariant Thumb);

/// <summary>
/// Turns a JPEG/PNG upload into the stored rendition set (T03.3, BR-MED-02/04, ADR-008).
/// <para>
/// Fail-closed: the real pixels must decode (<c>UnsupportedMediaTypeException</c> otherwise, even when
/// the container structure parsed), and every returned file is re-validated as structurally complete,
/// metadata-free and within its byte/long-edge budget. EXIF Orientation is normalized into the pixels
/// of all three variants so no rotated photo survives, and renditions never upscale a smaller source.
/// A rendition that cannot meet its byte budget even after adaptive compression fails with a
/// validation error instead of returning an oversized file.
/// </para>
/// </summary>
public interface IImageProcessorPort
{
    Task<ProcessedPhotoSet> ProcessAsync(ReadOnlyMemory<byte> input, CancellationToken ct = default);
}
