namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>Writes rendered comparison PNG bytes to a temporary shareable cache path (UC-14, BR-CPR-03).</summary>
public interface IComparisonExportFileService
{
    Task<string> SavePngAsync(byte[] pngBytes, CancellationToken ct = default);
}
