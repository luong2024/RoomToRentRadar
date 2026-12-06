using System.Buffers.Binary;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RoomToRentRadar;
using RoomToRentRadar.Data;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Services;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// T04.1 (US04: photo upload pipeline and gallery API), against a real temporary SQLite file with the ICTU seed:
    /// room 1 has 8 seed photos + a 360° URL and belongs to landlord user 2; user 3 is Admin, user 1 is Student.
    /// Images are built in memory (minimal JPEG/PNG headers), so no test asset files are needed.
    /// </summary>
    [TestFixture]
    [CancelAfter(10000)]
    public class PhotoGalleryServiceTests
    {
        private static readonly PhotoCaller Owner = new(2, Constants.UserRoles.Landlord);
        private static readonly PhotoCaller OtherLandlord = new(99, Constants.UserRoles.Landlord);
        private static readonly PhotoCaller Admin = new(3, Constants.UserRoles.Admin);
        private static readonly PhotoCaller Student = new(1, Constants.UserRoles.Student);

        private ServiceProvider _provider = null!;
        private string _tempDbPath = null!;
        private string _photoRoot = null!;
        private PhotoGalleryService _service = null!;

        [SetUp]
        public void SetUp()
        {
            string id = Guid.NewGuid().ToString("N");
            _tempDbPath = Path.Combine(Path.GetTempPath(), $"rtr_t041_{id}.db3");
            _photoRoot = Path.Combine(Path.GetTempPath(), $"rtr_t041_photos_{id}");

            var services = new ServiceCollection();
            services.AddRentalInfrastructure($"Data Source={_tempDbPath}");
            _provider = services.BuildServiceProvider();
            _service = new PhotoGalleryService(
                _provider.GetRequiredService<RentalDatabaseService>(),
                new PhotoStorageOptions(_photoRoot),
                NullLogger<PhotoGalleryService>.Instance);
        }

        [TearDown]
        public void TearDown()
        {
            _provider?.Dispose();
            try
            {
                if (File.Exists(_tempDbPath)) File.Delete(_tempDbPath);
                if (Directory.Exists(_photoRoot)) Directory.Delete(_photoRoot, recursive: true);
            }
            catch (IOException) { /* SQLite may still hold the file */ }
        }

        // ------------------------------------------------------------ gallery (AC1, AC2, AC4)

        [Test]
        public async Task GetGallery_AC1_AC2_SeedRoomHasEightPhotosAndPanorama()
        {
            var gallery = await _service.GetGalleryAsync(1);

            Assert.That(gallery, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(gallery!.Photos, Has.Count.EqualTo(8));
                Assert.That(gallery.MeetsMinimumPhotoCount, Is.True, "AC1");
                Assert.That(gallery.HasPhotos, Is.True);
                Assert.That(gallery.Photos.Select(p => p.SortOrder), Is.EqualTo(Enumerable.Range(0, 8)));
                Assert.That(gallery.Photos.All(p => !p.IsUploaded && !p.IsPanorama), Is.True);
                Assert.That(gallery.Panorama, Is.Not.Null, "AC2");
                Assert.That(gallery.Panorama!.IsPanorama, Is.True);
                Assert.That(gallery.Panorama.Source, Does.StartWith("https://"));
            });
        }

        [Test]
        public async Task GetGallery_UnknownRoom_ReturnsNull()
        {
            Assert.That(await _service.GetGalleryAsync(9999), Is.Null);
            Assert.That(await _service.GetGalleryAsync(0), Is.Null);
        }

        [Test]
        public async Task GetGallery_AC4_RoomWithoutPhotos_HasPhotosIsFalse()
        {
            await ExecuteAsync("UPDATE RoomListing SET PhotosJson = '[]', Panorama360Url = '' WHERE Id = 1;");

            var gallery = await _service.GetGalleryAsync(1);

            Assert.Multiple(() =>
            {
                Assert.That(gallery!.HasPhotos, Is.False);
                Assert.That(gallery.Photos, Is.Empty);
                Assert.That(gallery.Panorama, Is.Null);
            });
        }

        [Test]
        public async Task GetGallery_InvalidPhotosJson_IsTreatedAsEmpty()
        {
            await ExecuteAsync("UPDATE RoomListing SET PhotosJson = 'not json' WHERE Id = 1;");

            var gallery = await _service.GetGalleryAsync(1);

            Assert.That(gallery!.Photos, Is.Empty);
        }

        // ------------------------------------------------------------ upload

        [Test]
        public async Task AddPhoto_OwnerUploadsJpeg_StoresFileWithoutExifAndAppendsToGallery()
        {
            var result = await UploadAsync(Owner, Jpeg(800, 600, withExif: true));

            Assert.That(result.Succeeded, Is.True, result.Message);
            var photo = result.Photo!;
            Assert.Multiple(() =>
            {
                Assert.That(photo.Key, Does.Match(@"^u/[0-9a-f]{32}\.jpg$"));
                Assert.That(photo.IsUploaded, Is.True);
                Assert.That(photo.SortOrder, Is.EqualTo(8));
            });

            string file = Path.Combine(_photoRoot, "1", photo.Key[2..]);
            Assert.That(File.Exists(file), Is.True);
            byte[] stored = await File.ReadAllBytesAsync(file);
            Assert.Multiple(() =>
            {
                Assert.That(Encoding.ASCII.GetString(stored), Does.Not.Contain("Exif"), "EXIF/GPS must be stripped");
                Assert.That(stored[..2], Is.EqualTo(new byte[] { 0xFF, 0xD8 }));
            });

            var gallery = await _service.GetGalleryAsync(1);
            Assert.That(gallery!.Photos.Last().Key, Is.EqualTo(photo.Key));
        }

        [Test]
        public async Task AddPhoto_AdminMayUploadPng()
        {
            var result = await UploadAsync(Admin, Png(400, 300));

            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Photo!.Key, Does.EndWith(".png"));
        }

        [Test]
        public async Task AddPhoto_StudentOrOtherLandlord_IsForbidden()
        {
            var asStudent = await UploadAsync(Student, Jpeg(800, 600));
            var asOther = await UploadAsync(OtherLandlord, Jpeg(800, 600));

            Assert.Multiple(() =>
            {
                Assert.That(asStudent.ErrorCode, Is.EqualTo(PhotoErrorCode.Forbidden));
                Assert.That(asOther.ErrorCode, Is.EqualTo(PhotoErrorCode.Forbidden));
                Assert.That(Directory.Exists(_photoRoot), Is.False, "nothing written");
            });
        }

        [Test]
        public async Task AddPhoto_UnknownRoom_IsNotFound()
        {
            var result = await _service.AddPhotoAsync(9999, Admin, new MemoryStream(Jpeg(800, 600)), "a.jpg", false);

            Assert.That(result.ErrorCode, Is.EqualTo(PhotoErrorCode.NotFound));
        }

        [Test]
        public async Task AddPhoto_RejectsBadFiles()
        {
            var notImage = await UploadAsync(Owner, Encoding.UTF8.GetBytes("<html>hello</html>"));
            var empty = await UploadAsync(Owner, []);
            var tooSmall = await UploadAsync(Owner, Jpeg(100, 100));
            var tooLarge = await UploadAsync(Owner, new byte[PhotoGalleryLimits.MaxFileSizeBytes + 1]);

            Assert.Multiple(() =>
            {
                Assert.That(notImage.ErrorCode, Is.EqualTo(PhotoErrorCode.UnsupportedType));
                Assert.That(empty.ErrorCode, Is.EqualTo(PhotoErrorCode.InvalidInput));
                Assert.That(tooSmall.ErrorCode, Is.EqualTo(PhotoErrorCode.InvalidInput));
                Assert.That(tooLarge.ErrorCode, Is.EqualTo(PhotoErrorCode.FileTooLarge));
            });
        }

        [Test]
        public async Task AddPhoto_AC1_StopsAtMaxPhotosPerRoom()
        {
            for (int i = 8; i < PhotoGalleryLimits.MaxPhotosPerRoom; i++)
            {
                Assert.That((await UploadAsync(Owner, Jpeg(400, 300))).Succeeded, Is.True);
            }

            var overLimit = await UploadAsync(Owner, Jpeg(400, 300));

            Assert.That(overLimit.ErrorCode, Is.EqualTo(PhotoErrorCode.LimitReached));
            Assert.That((await _service.GetGalleryAsync(1))!.Photos, Has.Count.EqualTo(PhotoGalleryLimits.MaxPhotosPerRoom));
        }

        // ------------------------------------------------------------ 360° (AC2)

        [Test]
        public async Task AddPanorama_AC2_MustBeTwoToOne()
        {
            var result = await UploadAsync(Owner, Jpeg(1600, 1000), isPanorama: true);

            Assert.That(result.ErrorCode, Is.EqualTo(PhotoErrorCode.InvalidInput));
        }

        [Test]
        public async Task AddPanorama_AC2_ReplacesPreviousAndDeletesOldFile()
        {
            var first = await UploadAsync(Owner, Jpeg(2000, 1000), isPanorama: true);
            var second = await UploadAsync(Owner, Jpeg(4000, 2000), isPanorama: true);

            Assert.That(first.Succeeded && second.Succeeded, Is.True);
            var gallery = await _service.GetGalleryAsync(1);
            Assert.Multiple(() =>
            {
                Assert.That(gallery!.Panorama!.Key, Is.EqualTo(second.Photo!.Key));
                Assert.That(gallery.Panorama.IsPanorama, Is.True);
                Assert.That(gallery.Photos, Has.Count.EqualTo(8), "a panorama is not a 2D photo");
                Assert.That(File.Exists(Path.Combine(_photoRoot, "1", first.Photo!.Key[2..])), Is.False);
            });
        }

        // ------------------------------------------------------------ remove & reorder

        [Test]
        public async Task RemovePhoto_UploadedPhoto_DeletesFile()
        {
            var uploaded = (await UploadAsync(Owner, Jpeg(800, 600))).Photo!;

            var result = await _service.RemovePhotoAsync(1, Owner, uploaded.Key);

            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(File.Exists(Path.Combine(_photoRoot, "1", uploaded.Key[2..])), Is.False);
            Assert.That((await _service.GetGalleryAsync(1))!.Photos, Has.Count.EqualTo(8));
        }

        [Test]
        public async Task RemovePhoto_SeedDuplicate_RemovesOneOccurrence()
        {
            var result = await _service.RemovePhotoAsync(1, Owner, "dotnet_bot.png");

            Assert.That(result.Succeeded, Is.True);
            Assert.That((await _service.GetGalleryAsync(1))!.Photos, Has.Count.EqualTo(7));
        }

        [Test]
        public async Task RemovePhoto_UnknownKeyOrForbidden()
        {
            var unknown = await _service.RemovePhotoAsync(1, Owner, "u/00000000000000000000000000000000.jpg");
            var forbidden = await _service.RemovePhotoAsync(1, Student, "dotnet_bot.png");

            Assert.Multiple(() =>
            {
                Assert.That(unknown.ErrorCode, Is.EqualTo(PhotoErrorCode.NotFound));
                Assert.That(forbidden.ErrorCode, Is.EqualTo(PhotoErrorCode.Forbidden));
            });
        }

        [Test]
        public async Task ReorderPhotos_SameKeysNewOrder_IsSaved()
        {
            var uploaded = (await UploadAsync(Owner, Jpeg(800, 600))).Photo!;
            var keys = (await _service.GetGalleryAsync(1))!.Photos.Select(p => p.Key).Reverse().ToList();

            var result = await _service.ReorderPhotosAsync(1, Owner, keys);

            Assert.That(result.Succeeded, Is.True, result.Message);
            var gallery = await _service.GetGalleryAsync(1);
            Assert.That(gallery!.Photos[0].Key, Is.EqualTo(uploaded.Key));
        }

        [Test]
        public async Task ReorderPhotos_DifferentKeys_IsRejected()
        {
            var keys = (await _service.GetGalleryAsync(1))!.Photos.Select(p => p.Key).Skip(1).Append("other.png").ToList();

            var result = await _service.ReorderPhotosAsync(1, Owner, keys);

            Assert.That(result.ErrorCode, Is.EqualTo(PhotoErrorCode.InvalidInput));
        }

        // ------------------------------------------------------------ download

        [Test]
        public async Task OpenPhoto_ReturnsReferencedFileOnly()
        {
            var uploaded = (await UploadAsync(Owner, Jpeg(800, 600))).Photo!;

            var file = await _service.OpenPhotoAsync(1, uploaded.Key);
            Assert.That(file, Is.Not.Null);
            await using (file!.Content)
            {
                Assert.That(file.ContentType, Is.EqualTo("image/jpeg"));
            }

            Assert.Multiple(async () =>
            {
                Assert.That(await _service.OpenPhotoAsync(2, uploaded.Key), Is.Null, "belongs to another room");
                Assert.That(await _service.OpenPhotoAsync(1, "u/../../AppSQLite.db3"), Is.Null, "path traversal");
                Assert.That(await _service.OpenPhotoAsync(1, "dotnet_bot.png"), Is.Null, "seed values are not files");
            });
        }

        // ------------------------------------------------------------ helpers

        private Task<PhotoOperationResult> UploadAsync(PhotoCaller caller, byte[] bytes, bool isPanorama = false) =>
            _service.AddPhotoAsync(1, caller, new MemoryStream(bytes), "test.jpg", isPanorama);

        private async Task ExecuteAsync(string sql)
        {
            await using var connection = await _provider.GetRequiredService<RentalDatabaseService>().GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        /// <summary>Minimal JPEG: SOI, APP0, optional APP1 "Exif", SOF0 with the size, SOS, a few data bytes, EOI.</summary>
        private static byte[] Jpeg(int width, int height, bool withExif = false)
        {
            var bytes = new List<byte> { 0xFF, 0xD8 };
            bytes.AddRange([0xFF, 0xE0, 0x00, 0x10, .. "JFIF\0"u8.ToArray(), 1, 1, 0, 0, 1, 0, 1, 0, 0]);
            if (withExif)
            {
                byte[] exif = [.. "Exif\0\0"u8.ToArray(), .. "GPS 21.58 105.80"u8.ToArray()];
                bytes.AddRange([0xFF, 0xE1, 0x00, (byte)(exif.Length + 2), .. exif]);
            }

            var sof = new byte[17];
            sof[0] = 0xFF; sof[1] = 0xC0; sof[3] = 15; sof[4] = 8;
            BinaryPrimitives.WriteUInt16BigEndian(sof.AsSpan(5), (ushort)height);
            BinaryPrimitives.WriteUInt16BigEndian(sof.AsSpan(7), (ushort)width);
            bytes.AddRange(sof);
            bytes.AddRange([0xFF, 0xDA, 0x00, 0x02, 0x12, 0x34, 0x56, 0xFF, 0xD9]);
            return [.. bytes];
        }

        /// <summary>Minimal PNG: signature + IHDR with the size.</summary>
        private static byte[] Png(int width, int height)
        {
            var bytes = new byte[33];
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), 13);
            "IHDR"u8.CopyTo(bytes.AsSpan(12));
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
            return bytes;
        }
    }
}
