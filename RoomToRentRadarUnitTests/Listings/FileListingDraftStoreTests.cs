using System.Text;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class FileListingDraftStoreTests
{
    private string _root = null!;
    private FileListingDraftStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rtrr-listing-drafts", Guid.NewGuid().ToString("N"));
        _store = new FileListingDraftStore(_root);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A locked temp file must not fail the suite.
        }
    }

    [Test]
    public async Task SaveAndLoad_RoundTripsDraft()
    {
        var draft = CreateDraft();

        await _store.SaveAsync("landlord-a", draft);
        var restored = await _store.LoadAsync("landlord-a");

        Assert.That(restored, Is.Not.Null);
        Assert.That(restored!.Step, Is.EqualTo(ListingEditorStep.Amenities));
        Assert.That(restored.SavedAtUtc, Is.GreaterThan(DateTime.UtcNow.AddMinutes(-1)));
        Assert.That(restored.Form.TitleText, Is.EqualTo("Phòng sạch gần ICTU"));
        Assert.That(restored.Form.MonthlyRentVnd, Is.EqualTo(2_500_000));
        Assert.That(restored.Form.RoomType, Is.EqualTo(RoomType.BoardingRoom));
        Assert.That(restored.Form.Amenities, Is.EqualTo(new[] { Amenity.Wifi, Amenity.Bed }));
        Assert.That(restored.Form.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerCubicMeter));
        Assert.That(restored.Photos, Has.Count.EqualTo(1));
        Assert.That(restored.Photos[0].LocalId, Is.EqualTo("local-1"));
        Assert.That(restored.Photos[0].Kind, Is.EqualTo(PhotoKind.Standard));
        Assert.That(restored.Photos[0].IsCover, Is.True);
        Assert.That(restored.Photos[0].DisplayOrder, Is.EqualTo(0));
        Assert.That(restored.Photos[0].UploadedPhotoId, Is.EqualTo("server-photo-1"));
    }

    [Test]
    public async Task Load_MissingUser_ReturnsNull()
    {
        Assert.That(await _store.LoadAsync("unknown-user"), Is.Null);
    }

    [Test]
    public async Task Load_CorruptedDraftJson_ReturnsNull()
    {
        await _store.SaveAsync("landlord-a", CreateDraft());
        var draftPath = Path.Combine(_root, "listing-drafts", "landlord-a", "draft.json");
        await File.WriteAllTextAsync(draftPath, "this is not json {");

        Assert.That(await _store.LoadAsync("landlord-a"), Is.Null);
    }

    [Test]
    public async Task Save_DifferentUsers_AreIsolated()
    {
        var draftA = CreateDraft();
        draftA.Form.TitleText = "Phòng của chủ trọ A";
        var draftB = CreateDraft();
        draftB.Form.TitleText = "Phòng của chủ trọ B";

        await _store.SaveAsync("landlord-a", draftA);
        await _store.SaveAsync("landlord-b", draftB);

        var restoredA = await _store.LoadAsync("landlord-a");
        var restoredB = await _store.LoadAsync("landlord-b");

        Assert.That(restoredA!.Form.TitleText, Is.EqualTo("Phòng của chủ trọ A"));
        Assert.That(restoredB!.Form.TitleText, Is.EqualTo("Phòng của chủ trọ B"));
    }

    [Test]
    public async Task Delete_RemovesDraftAndPhotos()
    {
        await _store.SaveAsync("landlord-a", CreateDraft());
        var sourcePath = CreateSourcePhoto();
        var storedPath = await _store.ImportPhotoAsync("landlord-a", sourcePath);

        await _store.DeleteAsync("landlord-a");

        Assert.That(await _store.LoadAsync("landlord-a"), Is.Null);
        Assert.That(File.Exists(storedPath), Is.False);
        Assert.That(Directory.Exists(Path.Combine(_root, "listing-drafts", "landlord-a")), Is.False);
    }

    [Test]
    public async Task Delete_WithoutDraft_DoesNotThrow()
    {
        await _store.DeleteAsync("landlord-a");
        await _store.DeleteAsync("landlord-a");

        Assert.Pass();
    }

    [Test]
    public async Task ImportPhoto_CopiesFileIntoPhotoDirectory()
    {
        var sourcePath = CreateSourcePhoto();
        var expectedBytes = await File.ReadAllBytesAsync(sourcePath);

        var storedPath = await _store.ImportPhotoAsync("landlord-a", sourcePath);

        Assert.That(File.Exists(storedPath), Is.True);
        Assert.That(storedPath, Does.StartWith(_store.GetPhotoDirectory("landlord-a")));
        Assert.That(await File.ReadAllBytesAsync(storedPath), Is.EqualTo(expectedBytes));
    }

    [Test]
    public async Task ImportPhoto_SameSourceTwice_UsesUniqueNames()
    {
        var sourcePath = CreateSourcePhoto();

        var first = await _store.ImportPhotoAsync("landlord-a", sourcePath);
        var second = await _store.ImportPhotoAsync("landlord-a", sourcePath);

        Assert.That(first, Is.Not.EqualTo(second));
        Assert.That(File.Exists(first), Is.True);
        Assert.That(File.Exists(second), Is.True);
    }

    [Test]
    public void ImportPhoto_MissingSource_Throws()
    {
        var missingPath = Path.Combine(_root, "missing.jpg");

        Assert.ThrowsAsync<FileNotFoundException>(async () =>
            await _store.ImportPhotoAsync("landlord-a", missingPath));
    }

    [Test]
    public async Task DeletePhotoFile_RemovesImportedPhotoFile()
    {
        var sourcePath = CreateSourcePhoto();
        var storedPath = await _store.ImportPhotoAsync("landlord-a", sourcePath);
        Assert.That(File.Exists(storedPath), Is.True);

        await _store.DeletePhotoFileAsync(storedPath);

        Assert.That(File.Exists(storedPath), Is.False);
    }

    [Test]
    public async Task DeletePhotoFile_OutsideDraftsRoot_IsNotDeleted()
    {
        Directory.CreateDirectory(_root);
        var outsidePath = Path.Combine(_root, $"outside-{Guid.NewGuid():N}.jpg");
        await File.WriteAllTextAsync(outsidePath, "not a draft photo");

        await _store.DeletePhotoFileAsync(outsidePath);

        Assert.That(File.Exists(outsidePath), Is.True);
    }

    [Test]
    public void DeletePhotoFile_InvalidPathString_DoesNotThrow()
    {
        Assert.DoesNotThrowAsync(async () => await _store.DeletePhotoFileAsync("bad\0path.jpg"));
    }

    [Test]
    public void GetPhotoDirectory_CreatesPerUserDirectory()
    {
        var directory = _store.GetPhotoDirectory("landlord-a");

        Assert.That(Directory.Exists(directory), Is.True);
        Assert.That(directory, Does.Contain(Path.Combine("listing-drafts", "landlord-a", "photos")));
    }

    [Test]
    public void IsUploadExpired_UnderThreshold_IsFalse()
    {
        var utcNow = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(FileListingDraftStore.IsUploadExpired(utcNow.AddHours(-1), utcNow), Is.False);
        Assert.That(FileListingDraftStore.IsUploadExpired(utcNow.AddHours(-23), utcNow), Is.False);
        Assert.That(FileListingDraftStore.IsUploadExpired(utcNow.AddHours(-23.5).AddSeconds(1), utcNow), Is.False);
    }

    [TestCase(23.5)]
    [TestCase(24.0)]
    public void IsUploadExpired_AtOrOverThreshold_IsTrue(double hoursOld)
    {
        var utcNow = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(FileListingDraftStore.IsUploadExpired(utcNow.AddHours(-hoursOld), utcNow), Is.True);
    }

    private string CreateSourcePhoto()
    {
        Directory.CreateDirectory(_root);
        var sourcePath = Path.Combine(_root, $"source-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(sourcePath, Encoding.ASCII.GetBytes("fake-jpeg-bytes-for-copy"));
        return sourcePath;
    }

    private static ListingDraftModel CreateDraft() => new()
    {
        Step = ListingEditorStep.Amenities,
        Form = new ListingEditorFormState
        {
            TitleText = "Phòng sạch gần ICTU",
            RoomType = RoomType.BoardingRoom,
            MonthlyRentVnd = 2_500_000,
            WaterPriceUnit = WaterPriceUnit.PerCubicMeter,
            Amenities = [Amenity.Wifi, Amenity.Bed]
        },
        Photos =
        [
            new ListingDraftPhotoEntry
            {
                LocalId = "local-1",
                StoredFilePath = "/drafts/photo-1.jpg",
                FileName = "photo-1.jpg",
                ContentType = "image/jpeg",
                SizeBytes = 1024,
                Width = 1200,
                Height = 800,
                Kind = PhotoKind.Standard,
                UploadedPhotoId = "server-photo-1",
                UploadedAtUtc = new DateTime(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc),
                IsCover = true,
                DisplayOrder = 0
            }
        ]
    };
}
