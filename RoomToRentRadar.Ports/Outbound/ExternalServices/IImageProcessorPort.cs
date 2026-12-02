namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// Strips privacy-sensitive metadata (EXIF/GPS, XMP, IPTC, comments, PNG text/time) from a JPEG/PNG
/// upload without resizing it (zero-NuGet decision, BR-MED-04 / ADR-008). Returns the read-only,
/// stripped bytes: structurally valid, metadata-free and with the same dimensions as the input; an
/// empty result means failure. The format is detected from magic bytes, not the <c>extension</c>
/// argument. Fail-closed: any malformed, truncated or unsupported input throws
/// <c>UnsupportedMediaTypeException</c>; the original bytes are never returned as a successful strip.
/// </summary>
public interface IImageProcessorPort
{
    Task<ReadOnlyMemory<byte>> ProcessAndStripExifAsync(Stream input, string extension, CancellationToken ct = default);
}
