namespace RoomToRentRadar.Services.RentalConfirmations;

internal static class RentalContractPreview
{
    internal sealed record Page(byte[] Image, int PageCount);
    private const int MaximumSide = 1600;

    public static Task<Page> RenderAsync(string mediaType, byte[] content, int page, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return mediaType switch
        {
            "image/jpeg" or "image/png" when page == 0 => Task.FromResult(new Page(content, 1)),
            "application/pdf" => RenderPdfAsync(content, page, token),
            _ => throw new NotSupportedException("Unsupported rental contract format.")
        };
    }

    private static (int Width, int Height) PreviewSize(double width, double height)
    {
        if (width <= 0 || height <= 0 || !double.IsFinite(width) || !double.IsFinite(height))
            throw new InvalidDataException("Invalid PDF page size.");
        var scale = MaximumSide / Math.Max(width, height);
        return (Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
    }

#if ANDROID
    private static Task<Page> RenderPdfAsync(byte[] content, int page, CancellationToken token) =>
        Task.Run(() =>
        {
            // PdfRenderer requires a seekable descriptor. Unlink the private cache file before rendering.
            var fileName = Path.Combine(FileSystem.CacheDirectory, $"rental-preview-{Guid.NewGuid():N}.pdf");
            try
            {
                File.WriteAllBytes(fileName, content);
                using var file = new Java.IO.File(fileName);
                using var descriptor = global::Android.OS.ParcelFileDescriptor.Open(file, global::Android.OS.ParcelFileMode.ReadOnly);
                File.Delete(fileName);
                using var renderer = new global::Android.Graphics.Pdf.PdfRenderer(descriptor!);
                using var documentPage = renderer.OpenPage(page);
                var size = PreviewSize(documentPage.Width, documentPage.Height);
                using var bitmap = global::Android.Graphics.Bitmap.CreateBitmap(size.Width, size.Height,
                    global::Android.Graphics.Bitmap.Config.Argb8888!);
                bitmap.EraseColor(global::Android.Graphics.Color.White);
                documentPage.Render(bitmap, null, null, global::Android.Graphics.Pdf.PdfRenderMode.ForDisplay);
                using var output = new MemoryStream();
                bitmap.Compress(global::Android.Graphics.Bitmap.CompressFormat.Png!, 100, output);
                token.ThrowIfCancellationRequested();
                return new Page(output.ToArray(), renderer.PageCount);
            }
            finally
            {
                File.Delete(fileName);
            }
        }, token);
#elif WINDOWS
    private static async Task<Page> RenderPdfAsync(byte[] content, int page, CancellationToken token)
    {
        using var input = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var writer = new global::Windows.Storage.Streams.DataWriter(input))
        {
            writer.WriteBytes(content);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        input.Seek(0);
        var document = await global::Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(input);
        using var documentPage = document.GetPage((uint)page);
        var size = PreviewSize(documentPage.Size.Width, documentPage.Size.Height);
        using var output = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        await documentPage.RenderToStreamAsync(output, new global::Windows.Data.Pdf.PdfPageRenderOptions
        {
            DestinationWidth = (uint)size.Width,
            DestinationHeight = (uint)size.Height,
            BitmapEncoderId = global::Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId
        });
        using var reader = new global::Windows.Storage.Streams.DataReader(output.GetInputStreamAt(0));
        var length = await reader.LoadAsync((uint)output.Size);
        var bytes = new byte[length];
        reader.ReadBytes(bytes);
        token.ThrowIfCancellationRequested();
        return new(bytes, (int)document.PageCount);
    }
#elif IOS || MACCATALYST
    private static Task<Page> RenderPdfAsync(byte[] content, int page, CancellationToken token)
    {
        using var data = Foundation.NSData.FromArray(content);
        using var provider = new CoreGraphics.CGDataProvider(data);
        using var document = new CoreGraphics.CGPDFDocument(provider);
        using var documentPage = document.GetPage(page + 1)
            ?? throw new InvalidDataException("The PDF page was unavailable.");
        var box = documentPage.GetBoxRect(CoreGraphics.CGPDFBox.Crop);
        var rotated = documentPage.RotationAngle % 180 != 0;
        var size = PreviewSize((double)(rotated ? box.Height : box.Width), (double)(rotated ? box.Width : box.Height));
        var bounds = new CoreGraphics.CGRect(0, 0, size.Width, size.Height);
        using var format = new UIKit.UIGraphicsImageRendererFormat { Scale = 1, Opaque = true };
        using var renderer = new UIKit.UIGraphicsImageRenderer(bounds, format);
        using var image = renderer.CreateImage(context =>
        {
            var graphics = context.CGContext;
            graphics.SetFillColor(1, 1, 1, 1);
            graphics.FillRect(bounds);
            graphics.TranslateCTM(0, size.Height);
            graphics.ScaleCTM(1, -1);
            graphics.ConcatCTM(documentPage.GetDrawingTransform(CoreGraphics.CGPDFBox.Crop, bounds, 0, true));
            graphics.DrawPDFPage(documentPage);
        });
        using var png = image.AsPNG() ?? throw new InvalidDataException("Unable to render the PDF page.");
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new Page(png.ToArray(), (int)document.Pages));
    }
#else
    private static Task<Page> RenderPdfAsync(byte[] content, int page, CancellationToken token) =>
        throw new NotSupportedException("PDF preview requires a device renderer.");
#endif
}
