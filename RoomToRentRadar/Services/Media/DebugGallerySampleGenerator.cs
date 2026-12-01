#if DEBUG
using System.IO.Compression;
using Microsoft.Maui.Storage;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;

namespace RoomToRentRadar.Services.Media;

/// <summary>
/// Debug-only sample images for the UiCatalog gallery harness (T03.2). Generates deterministic
/// PNG files in the cache directory; nothing is packaged into Release builds.
/// </summary>
internal static class DebugGallerySampleGenerator
{
    private const int StandardWidth = 800;
    private const int StandardHeight = 600;
    private const int PanoramaWidth = 2048;
    private const int PanoramaHeight = 1024;

    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static string RootDirectory => Path.Combine(FileSystem.CacheDirectory, "debug-gallery");

    public static async Task<IReadOnlyList<PhotoDto>> CreateMixedPhotosAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(RootDirectory);
            var photos = new List<PhotoDto>(10);
            for (int i = 0; i < 7; i++)
            {
                photos.Add(await CreateStandardAsync(i, i).ConfigureAwait(false));
            }

            for (int i = 0; i < 3; i++)
            {
                photos.Add(await CreatePanoramaAsync(i, 7 + i).ConfigureAwait(false));
            }

            return photos;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<IReadOnlyList<PhotoDto>> CreateBrokenPanoramaPhotosAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(RootDirectory);
            var photos = new List<PhotoDto>(3)
            {
                await CreateStandardAsync(90, 0).ConfigureAwait(false),
                await CreateStandardAsync(91, 1).ConfigureAwait(false)
            };

            var missingPath = Path.Combine(RootDirectory, "missing-panorama.png");
            if (File.Exists(missingPath))
            {
                File.Delete(missingPath);
            }

            // The flat fallback is a real 2:1 still (2048×1024) so AspectFit in the gallery is
            // verified against the same aspect the API serves, not a 4:3 standard photo.
            var panoramaStillPath = Path.Combine(RootDirectory, "panorama-still.png");
            if (!File.Exists(panoramaStillPath))
            {
                var canvas = new RgbCanvas(PanoramaWidth, PanoramaHeight, (238, 238, 238));
                DrawPanorama(canvas, 9);
                await WriteAsync(panoramaStillPath, canvas).ConfigureAwait(false);
            }

            var stillUri = ToFileUri(panoramaStillPath);

            // Keep valid thumb/medium renditions so UC-04 A2 can show the flat fallback; only the
            // original panorama is missing, which forces the cache/viewer failure path.
            var missingUri = ToFileUri(missingPath);
            photos.Add(new PhotoDto("debug-broken-panorama", PhotoKind.Panorama, stillUri, stillUri, missingUri, PanoramaWidth, PanoramaHeight, 2));
            return photos;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<PhotoDto> CreateStandardAsync(int index, int sortOrder)
    {
        var path = Path.Combine(RootDirectory, $"standard-{index}.png");
        if (!File.Exists(path))
        {
            var canvas = new RgbCanvas(StandardWidth, StandardHeight, StandardColor(index));
            DrawStandardRoom(canvas, index);
            await WriteAsync(path, canvas).ConfigureAwait(false);
        }

        var uri = ToFileUri(path);
        return new PhotoDto($"debug-standard-{index}", PhotoKind.Standard, uri, uri, uri, StandardWidth, StandardHeight, sortOrder);
    }

    private static async Task<PhotoDto> CreatePanoramaAsync(int index, int sortOrder)
    {
        var path = Path.Combine(RootDirectory, $"panorama-{index}.png");
        if (!File.Exists(path))
        {
            var canvas = new RgbCanvas(PanoramaWidth, PanoramaHeight, (238, 238, 238));
            DrawPanorama(canvas, index);
            await WriteAsync(path, canvas).ConfigureAwait(false);
        }

        var uri = ToFileUri(path);
        return new PhotoDto($"debug-panorama-{index}", PhotoKind.Panorama, uri, uri, uri, PanoramaWidth, PanoramaHeight, sortOrder);
    }

    private static (byte R, byte G, byte B) StandardColor(int index) => (index % 6) switch
    {
        0 => (214, 232, 248),
        1 => (223, 240, 226),
        2 => (250, 236, 214),
        3 => (236, 226, 245),
        4 => (219, 240, 238),
        5 => (248, 226, 226),
        _ => (230, 230, 230)
    };

    private static void DrawStandardRoom(RgbCanvas canvas, int index)
    {
        canvas.FillRect(0, 420, StandardWidth, 180, 176, 166, 150);
        canvas.FillRect(60, 70, 260, 210, 255, 255, 255);
        canvas.FillRect(70, 80, 240, 190, 145, 197, 235);
        canvas.FillRect(380, 280, 330, 140, 244, 244, 244);
        canvas.FillRect(420, 300, 250, 90, 255, 255, 255);
        canvas.FillRect(500, 140, 140, 100, 210, 190, 160);

        for (int i = 0; i <= index; i++)
        {
            canvas.FillRect(30 + i * 26, 30, 18, 18, 255, 210, 80);
        }
    }

    private static void DrawPanorama(RgbCanvas canvas, int index)
    {
        // Ceiling and floor bands with a simple grid.
        canvas.FillRect(0, 0, PanoramaWidth, 256, 246, 246, 246);
        canvas.FillRect(0, 768, PanoramaWidth, 256, 120, 108, 96);
        for (int x = 0; x < PanoramaWidth; x += 64)
        {
            canvas.FillRect(x, 0, 2, 256, 220, 220, 220);
            canvas.FillRect(x, 768, 2, 256, 90, 80, 70);
        }

        for (int y = 0; y < 256; y += 64)
        {
            canvas.FillRect(0, y, PanoramaWidth, 2, 220, 220, 220);
            canvas.FillRect(0, 768 + y, PanoramaWidth, 2, 90, 80, 70);
        }

        // Four distinct walls (N, E, S, W) so dragging is visible.
        var wallColors = new (byte R, byte G, byte B)[]
        {
            (206, 226, 242),
            (216, 238, 220),
            (250, 236, 212),
            (232, 222, 244)
        };
        for (int wall = 0; wall < 4; wall++)
        {
            int x = wall * 512;
            var color = wallColors[(wall + index) % wallColors.Length];
            canvas.FillRect(x, 256, 512, 512, color.R, color.G, color.B);
            canvas.FillRect(x, 256, 512, 10, 80, 80, 80);
            canvas.FillRect(x, 758, 512, 10, 80, 80, 80);
        }

        // Window and door landmarks.
        canvas.FillRect(280, 420, 200, 220, 190, 225, 250);
        canvas.FillRect(280, 420, 200, 8, 255, 255, 255);
        canvas.FillRect(280, 640, 200, 8, 255, 255, 255);
        canvas.FillRect(1500, 430, 180, 338, 150, 105, 70);
        canvas.FillRect(1580, 560, 16, 16, 240, 210, 120);

        // Horizon guide.
        canvas.FillRect(0, 512, PanoramaWidth, 3, 60, 60, 60);
    }

    private static async Task WriteAsync(string path, RgbCanvas canvas)
    {
        var bytes = canvas.ToPng();
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, bytes).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }

    private static string ToFileUri(string path) =>
        new UriBuilder(Uri.UriSchemeFile, string.Empty) { Path = path }.Uri.AbsoluteUri;

    private sealed class RgbCanvas
    {
        private static readonly uint[] CrcTable = BuildCrcTable();

        private readonly int _width;
        private readonly int _height;
        private readonly byte[] _pixels;

        public RgbCanvas(int width, int height, (byte R, byte G, byte B) fill)
        {
            _width = width;
            _height = height;
            _pixels = new byte[width * height * 3];
            FillRect(0, 0, width, height, fill.R, fill.G, fill.B);
        }

        public void FillRect(int x, int y, int width, int height, byte r, byte g, byte b)
        {
            int left = Math.Max(0, x);
            int top = Math.Max(0, y);
            int right = Math.Min(_width, x + width);
            int bottom = Math.Min(_height, y + height);
            for (int row = top; row < bottom; row++)
            {
                int offset = (row * _width + left) * 3;
                for (int col = left; col < right; col++)
                {
                    _pixels[offset++] = r;
                    _pixels[offset++] = g;
                    _pixels[offset++] = b;
                }
            }
        }

        public byte[] ToPng()
        {
            using var stream = new MemoryStream();
            stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

            var header = new byte[13];
            WriteInt32BigEndian(header, 0, _width);
            WriteInt32BigEndian(header, 4, _height);
            header[8] = 8;   // bit depth
            header[9] = 2;   // truecolour RGB
            WriteChunk(stream, "IHDR", header);

            var scanlines = new byte[_height * (1 + _width * 3)];
            for (int row = 0; row < _height; row++)
            {
                int destination = row * (1 + _width * 3);
                scanlines[destination] = 0; // no filter
                Buffer.BlockCopy(_pixels, row * _width * 3, scanlines, destination + 1, _width * 3);
            }

            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(scanlines);
            }

            WriteChunk(stream, "IDAT", compressed.ToArray());
            WriteChunk(stream, "IEND", Array.Empty<byte>());
            return stream.ToArray();
        }

        private static void WriteChunk(Stream stream, string type, byte[] data)
        {
            Span<byte> length = stackalloc byte[4];
            WriteInt32BigEndian(length, 0, data.Length);
            stream.Write(length);

            var typeBytes = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                typeBytes[i] = (byte)type[i];
            }

            stream.Write(typeBytes);
            stream.Write(data);

            var crcInput = new byte[4 + data.Length];
            Buffer.BlockCopy(typeBytes, 0, crcInput, 0, 4);
            Buffer.BlockCopy(data, 0, crcInput, 4, data.Length);
            Span<byte> crc = stackalloc byte[4];
            WriteInt32BigEndian(crc, 0, unchecked((int)Crc32(crcInput)));
            stream.Write(crc);
        }

        private static uint Crc32(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (var value in data)
            {
                crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
            }

            return crc ^ 0xFFFFFFFFu;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint value = n;
                for (int k = 0; k < 8; k++)
                {
                    value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
                }

                table[n] = value;
            }

            return table;
        }

        private static void WriteInt32BigEndian(Span<byte> buffer, int offset, int value)
        {
            buffer[offset] = (byte)((value >> 24) & 0xFF);
            buffer[offset + 1] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 3] = (byte)(value & 0xFF);
        }
    }
}
#endif
