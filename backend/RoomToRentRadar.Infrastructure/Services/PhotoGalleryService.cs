using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Data;

namespace RoomToRentRadar.Services
{
    /// <summary>Where uploaded photo files are written (next to the SQLite file, so Docker keeps them on the volume).</summary>
    public sealed record PhotoStorageOptions(string RootPath);

    /// <summary>
    /// TASK OWNER: T04.1 (Nguyễn Đăng Quang — US04). SQLite + file-system implementation of IPhotoGalleryService.
    ///   AC1: up to MaxPhotosPerRoom (20) photos, so at least 8 are always possible.
    ///   AC2: one 360° photo (2:1) in Panorama360Url, flagged IsPanorama for the Pannellum viewer.
    ///   AC3: files are immutable (new key per upload), so the API can cache them for a long time.
    ///   AC4: RoomGallery.HasPhotos tells the client to show a placeholder.
    /// Uploaded keys look like "u/&lt;32 hex&gt;.jpg"; files live at RootPath/&lt;roomId&gt;/&lt;32 hex&gt;.jpg.
    /// Seed values (bundled image names or URLs) are kept as they are and are never touched on disk.
    /// </summary>
    public sealed partial class PhotoGalleryService : IPhotoGalleryService
    {
        private const string UploadPrefix = "u/";

        // One writer at a time: PhotosJson is read-modify-write.
        private static readonly SemaphoreSlim WriteLock = new(1, 1);

        private readonly RentalDatabaseService _database;
        private readonly string _rootPath;
        private readonly ILogger<PhotoGalleryService> _logger;

        public PhotoGalleryService(RentalDatabaseService database, PhotoStorageOptions options, ILogger<PhotoGalleryService> logger)
        {
            _database = database;
            _rootPath = Path.GetFullPath(options.RootPath);
            _logger = logger;
        }

        [GeneratedRegex(@"^u/[0-9a-f]{32}\.(jpg|png|webp)$")]
        private static partial Regex UploadedKeyPattern();

        public async Task<RoomGallery?> GetGalleryAsync(int roomId, CancellationToken cancellationToken = default)
        {
            if (roomId <= 0)
            {
                return null;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            var row = await ReadRoomAsync(connection, null, roomId, cancellationToken);
            return row is null ? null : BuildGallery(roomId, row.Value.Photos, row.Value.Panorama);
        }

        public async Task<PhotoOperationResult> AddPhotoAsync(
            int roomId, PhotoCaller caller, Stream content, string fileName, bool isPanorama,
            CancellationToken cancellationToken = default)
        {
            var bytes = await ReadLimitedAsync(content, cancellationToken);
            if (bytes is null)
            {
                return PhotoOperationResult.Failure(PhotoErrorCode.FileTooLarge, "Ảnh vượt quá 10 MB.");
            }

            if (bytes.Length == 0)
            {
                return PhotoOperationResult.Failure(PhotoErrorCode.InvalidInput, "Chưa chọn ảnh để tải lên.");
            }

            var image = ImageInspector.Inspect(bytes);
            if (image is null)
            {
                return PhotoOperationResult.Failure(PhotoErrorCode.UnsupportedType, "Chỉ nhận ảnh JPEG, PNG hoặc WebP.");
            }

            if (image.Width < PhotoGalleryLimits.MinImageSide || image.Height < PhotoGalleryLimits.MinImageSide)
            {
                return PhotoOperationResult.Failure(PhotoErrorCode.InvalidInput, "Ảnh quá nhỏ (tối thiểu 200×200 điểm ảnh).");
            }

            if (isPanorama && Math.Abs((double)image.Width / image.Height - PhotoGalleryLimits.PanoramaAspectRatio)
                > PhotoGalleryLimits.PanoramaAspectTolerance)
            {
                return PhotoOperationResult.Failure(PhotoErrorCode.InvalidInput, "Ảnh 360° phải có tỉ lệ 2:1.");
            }

            string id = Guid.NewGuid().ToString("N");
            string key = $"{UploadPrefix}{id}.{image.Extension}";
            string filePath = GetFilePath(roomId, key);
            string? oldPanorama = null;
            bool fileWritten = false;

            await WriteLock.WaitAsync(cancellationToken);
            try
            {
                await using var connection = await _database.GetOpenConnectionAsync();
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

                var check = await CheckWriteAccessAsync(connection, transaction, roomId, caller, cancellationToken);
                if (check.Failure is not null)
                {
                    return check.Failure;
                }

                var photos = check.Photos;
                if (!isPanorama && photos.Count >= PhotoGalleryLimits.MaxPhotosPerRoom)
                {
                    return PhotoOperationResult.Failure(PhotoErrorCode.LimitReached,
                        $"Mỗi phòng tối đa {PhotoGalleryLimits.MaxPhotosPerRoom} ảnh.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                await File.WriteAllBytesAsync(filePath, image.CleanBytes, cancellationToken);
                fileWritten = true;

                string panorama = check.Panorama;
                if (isPanorama)
                {
                    oldPanorama = panorama;
                    panorama = key;
                }
                else
                {
                    photos.Add(key);
                }

                await SaveAsync(connection, transaction, roomId, photos, panorama, cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation("Room {RoomId}: user {UserId} uploaded {Key} ({Width}x{Height}) from {FileName}.",
                    roomId, caller.UserId, key, image.Width, image.Height, Path.GetFileName(fileName));

                var photo = new RoomPhoto(key, key, true, isPanorama, isPanorama ? -1 : photos.Count - 1);
                DeleteUploadedFile(roomId, oldPanorama);
                return PhotoOperationResult.Success(isPanorama ? "Đã cập nhật ảnh 360°." : "Đã thêm ảnh.", photo);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
            {
                _logger.LogError(ex, "Room {RoomId}: failed to store photo {Key}.", roomId, key);
                if (fileWritten)
                {
                    DeleteUploadedFile(roomId, key);
                }

                return PhotoOperationResult.Failure(PhotoErrorCode.StorageFailed, "Không lưu được ảnh, vui lòng thử lại.");
            }
            finally
            {
                WriteLock.Release();
            }
        }

        public async Task<PhotoOperationResult> RemovePhotoAsync(
            int roomId, PhotoCaller caller, string photoKey, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(photoKey))
            {
                return PhotoOperationResult.Failure(PhotoErrorCode.InvalidInput, "Thiếu mã ảnh.");
            }

            await WriteLock.WaitAsync(cancellationToken);
            try
            {
                await using var connection = await _database.GetOpenConnectionAsync();
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

                var check = await CheckWriteAccessAsync(connection, transaction, roomId, caller, cancellationToken);
                if (check.Failure is not null)
                {
                    return check.Failure;
                }

                var photos = check.Photos;
                string panorama = check.Panorama;
                if (panorama == photoKey)
                {
                    panorama = string.Empty;
                }
                else if (!photos.Remove(photoKey)) // seed rooms may repeat a value; remove one occurrence
                {
                    return PhotoOperationResult.Failure(PhotoErrorCode.NotFound, "Không tìm thấy ảnh.");
                }

                await SaveAsync(connection, transaction, roomId, photos, panorama, cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                if (!photos.Contains(photoKey))
                {
                    DeleteUploadedFile(roomId, photoKey);
                }

                _logger.LogInformation("Room {RoomId}: user {UserId} removed {Key}.", roomId, caller.UserId, photoKey);
                return PhotoOperationResult.Success("Đã xoá ảnh.");
            }
            catch (SqliteException ex)
            {
                _logger.LogError(ex, "Room {RoomId}: failed to remove photo {Key}.", roomId, photoKey);
                return PhotoOperationResult.Failure(PhotoErrorCode.StorageFailed, "Không xoá được ảnh, vui lòng thử lại.");
            }
            finally
            {
                WriteLock.Release();
            }
        }

        public async Task<PhotoOperationResult> ReorderPhotosAsync(
            int roomId, PhotoCaller caller, IReadOnlyList<string> orderedKeys, CancellationToken cancellationToken = default)
        {
            if (orderedKeys is null || orderedKeys.Count == 0)
            {
                return PhotoOperationResult.Failure(PhotoErrorCode.InvalidInput, "Danh sách ảnh trống.");
            }

            await WriteLock.WaitAsync(cancellationToken);
            try
            {
                await using var connection = await _database.GetOpenConnectionAsync();
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

                var check = await CheckWriteAccessAsync(connection, transaction, roomId, caller, cancellationToken);
                if (check.Failure is not null)
                {
                    return check.Failure;
                }

                // Same keys with the same counts, only the order may change.
                var current = check.Photos.Order(StringComparer.Ordinal);
                var requested = orderedKeys.Order(StringComparer.Ordinal);
                if (!current.SequenceEqual(requested, StringComparer.Ordinal))
                {
                    return PhotoOperationResult.Failure(PhotoErrorCode.InvalidInput,
                        "Danh sách sắp xếp phải gồm đúng các ảnh hiện có.");
                }

                await SaveAsync(connection, transaction, roomId, orderedKeys.ToList(), check.Panorama, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return PhotoOperationResult.Success("Đã sắp xếp lại ảnh.");
            }
            catch (SqliteException ex)
            {
                _logger.LogError(ex, "Room {RoomId}: failed to reorder photos.", roomId);
                return PhotoOperationResult.Failure(PhotoErrorCode.StorageFailed, "Không sắp xếp được ảnh, vui lòng thử lại.");
            }
            finally
            {
                WriteLock.Release();
            }
        }

        public async Task<StoredPhotoFile?> OpenPhotoAsync(int roomId, string photoKey, CancellationToken cancellationToken = default)
        {
            if (roomId <= 0 || photoKey is null || !UploadedKeyPattern().IsMatch(photoKey))
            {
                return null;
            }

            // Only serve files the room still references.
            var gallery = await GetGalleryAsync(roomId, cancellationToken);
            if (gallery is null || !(gallery.Photos.Any(p => p.Key == photoKey) || gallery.Panorama?.Key == photoKey))
            {
                return null;
            }

            string path = GetFilePath(roomId, photoKey);
            if (!File.Exists(path))
            {
                _logger.LogWarning("Room {RoomId}: photo {Key} is referenced but the file is missing.", roomId, photoKey);
                return null;
            }

            string contentType = Path.GetExtension(path) switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => "image/jpeg",
            };

            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            return new StoredPhotoFile(stream, contentType, File.GetLastWriteTimeUtc(path));
        }

        // ---------------------------------------------------------------- helpers

        private RoomGallery BuildGallery(int roomId, List<string> photos, string panorama)
        {
            var items = photos
                .Select((key, index) => new RoomPhoto(key, key, IsUploadedKey(key), false, index))
                .ToList();

            RoomPhoto? pano = string.IsNullOrWhiteSpace(panorama)
                ? null
                : new RoomPhoto(panorama, panorama, IsUploadedKey(panorama), true, -1);

            return new RoomGallery(roomId, items, pano);
        }

        private static bool IsUploadedKey(string key) => UploadedKeyPattern().IsMatch(key);

        private async Task<(List<string> Photos, string Panorama, PhotoOperationResult? Failure)> CheckWriteAccessAsync(
            SqliteConnection connection, SqliteTransaction transaction, int roomId, PhotoCaller caller,
            CancellationToken cancellationToken)
        {
            if (roomId <= 0)
            {
                return ([], string.Empty, PhotoOperationResult.Failure(PhotoErrorCode.NotFound, "Không tìm thấy phòng trọ."));
            }

            var row = await ReadRoomAsync(connection, transaction, roomId, cancellationToken);
            if (row is null)
            {
                return ([], string.Empty, PhotoOperationResult.Failure(PhotoErrorCode.NotFound, "Không tìm thấy phòng trọ."));
            }

            bool isAdmin = string.Equals(caller.Role, Constants.UserRoles.Admin, StringComparison.OrdinalIgnoreCase);
            bool isOwner = string.Equals(caller.Role, Constants.UserRoles.Landlord, StringComparison.OrdinalIgnoreCase)
                && row.Value.LandlordId == caller.UserId;
            if (!isAdmin && !isOwner)
            {
                return ([], string.Empty, PhotoOperationResult.Failure(PhotoErrorCode.Forbidden,
                    "Chỉ chủ trọ của phòng này hoặc quản trị viên được sửa ảnh."));
            }

            return (row.Value.Photos, row.Value.Panorama, null);
        }

        private async Task<(List<string> Photos, string Panorama, int LandlordId)?> ReadRoomAsync(
            SqliteConnection connection, SqliteTransaction? transaction, int roomId, CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT PhotosJson, Panorama360Url, LandlordId FROM RoomListing WHERE Id = @Id LIMIT 1;";
            command.Parameters.AddWithValue("@Id", roomId);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            string json = reader.IsDBNull(0) ? "[]" : reader.GetString(0);
            string panorama = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            int landlordId = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
            return (ParsePhotos(roomId, json), panorama.Trim(), landlordId);
        }

        private List<string> ParsePhotos(int roomId, string json)
        {
            try
            {
                return (JsonSerializer.Deserialize<List<string>>(json) ?? [])
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .ToList();
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Room {RoomId}: PhotosJson is not a JSON string array; treating it as empty.", roomId);
                return [];
            }
        }

        private static async Task SaveAsync(
            SqliteConnection connection, SqliteTransaction transaction, int roomId, List<string> photos, string panorama,
            CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = @"
                UPDATE RoomListing
                SET PhotosJson = @Photos, Panorama360Url = @Panorama, UpdatedAt = @UpdatedAt
                WHERE Id = @Id;";
            command.Parameters.AddWithValue("@Photos", JsonSerializer.Serialize(photos));
            command.Parameters.AddWithValue("@Panorama", panorama);
            command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"));
            command.Parameters.AddWithValue("@Id", roomId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private string GetFilePath(int roomId, string key)
        {
            // Key is validated by UploadedKeyPattern, so it can never contain ".." or separators.
            string path = Path.GetFullPath(Path.Combine(_rootPath, roomId.ToString(), key[UploadPrefix.Length..]));
            if (!path.StartsWith(_rootPath, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Photo path escaped the storage folder.");
            }

            return path;
        }

        private void DeleteUploadedFile(int roomId, string? key)
        {
            if (string.IsNullOrEmpty(key) || !IsUploadedKey(key))
            {
                return;
            }

            try
            {
                File.Delete(GetFilePath(roomId, key));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Room {RoomId}: could not delete file for {Key}.", roomId, key);
            }
        }

        /// <summary>Reads at most MaxFileSizeBytes; returns null if the stream is larger.</summary>
        private static async Task<byte[]?> ReadLimitedAsync(Stream content, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > PhotoGalleryLimits.MaxFileSizeBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }

        // ---------------------------------------------------------------- image inspection (no external library)

        private sealed record InspectedImage(int Width, int Height, string Extension, byte[] CleanBytes);

        /// <summary>
        /// Checks the file signature and reads the pixel size from the header. JPEG APPn metadata segments
        /// (EXIF/GPS/XMP; APP1..APP13, APP15) and comments are removed; APP0 (JFIF) and APP14 (Adobe colour) are kept.
        /// </summary>
        private static class ImageInspector
        {
            public static InspectedImage? Inspect(byte[] data)
            {
                try
                {
                    if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
                    {
                        return InspectJpeg(data);
                    }

                    if (data.Length > 24 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
                    {
                        int width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16));
                        int height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
                        return Valid(width, height) ? new InspectedImage(width, height, "png", data) : null;
                    }

                    if (data.Length > 30 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8))
                    {
                        return InspectWebP(data);
                    }
                }
                catch (ArgumentOutOfRangeException)
                {
                    // Truncated header.
                }

                return null;
            }

            private static InspectedImage? InspectJpeg(byte[] data)
            {
                using var output = new MemoryStream(data.Length);
                output.Write(data, 0, 2); // SOI
                int pos = 2;
                int width = 0, height = 0;

                while (pos + 4 <= data.Length)
                {
                    if (data[pos] != 0xFF)
                    {
                        return null;
                    }

                    byte marker = data[pos + 1];
                    if (marker == 0xFF)
                    {
                        pos++; // fill byte
                        continue;
                    }

                    if (marker == 0xDA) // start of scan: the rest is image data
                    {
                        output.Write(data, pos, data.Length - pos);
                        return Valid(width, height) ? new InspectedImage(width, height, "jpg", output.ToArray()) : null;
                    }

                    int length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(pos + 2));
                    if (length < 2 || pos + 2 + length > data.Length)
                    {
                        return null;
                    }

                    bool isSof = marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;
                    if (isSof && length >= 7)
                    {
                        height = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(pos + 5));
                        width = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(pos + 7));
                    }

                    bool isMetadata = (marker is >= 0xE1 and <= 0xEF and not 0xEE) || marker == 0xFE;
                    if (!isMetadata)
                    {
                        output.Write(data, pos, 2 + length);
                    }

                    pos += 2 + length;
                }

                return null; // no image data
            }

            private static InspectedImage? InspectWebP(byte[] data)
            {
                var chunk = data.AsSpan(12, 4);
                int width, height;
                if (chunk.SequenceEqual("VP8X"u8))
                {
                    width = 1 + (data[24] | data[25] << 8 | data[26] << 16);
                    height = 1 + (data[27] | data[28] << 8 | data[29] << 16);
                }
                else if (chunk.SequenceEqual("VP8 "u8))
                {
                    width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(26)) & 0x3FFF;
                    height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(28)) & 0x3FFF;
                }
                else if (chunk.SequenceEqual("VP8L"u8))
                {
                    uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(21));
                    width = (int)(bits & 0x3FFF) + 1;
                    height = (int)((bits >> 14) & 0x3FFF) + 1;
                }
                else
                {
                    return null;
                }

                return Valid(width, height) ? new InspectedImage(width, height, "webp", data) : null;
            }

            private static bool Valid(int width, int height) => width is > 0 and <= 30000 && height is > 0 and <= 30000;
        }
    }
}
