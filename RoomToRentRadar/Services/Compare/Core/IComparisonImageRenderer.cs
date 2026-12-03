namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>Renders a <see cref="ComparisonExportDocument"/> offscreen to PNG bytes (US10 AC3, BR-CPR-03).</summary>
public interface IComparisonImageRenderer
{
    Task<byte[]> RenderPngAsync(ComparisonExportDocument document, CancellationToken ct = default);
}
