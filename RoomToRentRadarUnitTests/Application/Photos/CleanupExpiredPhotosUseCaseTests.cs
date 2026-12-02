using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.UseCases.Photos;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Photos;

/// <summary>
/// BR-MED-03: the hourly sweep removes unattached uploads older than 24 h, deletes their files and
/// returns how many rows really disappeared (a photo attached concurrently is skipped). A failure on
/// one photo is logged and the sweep continues with the rest.
/// </summary>
[TestFixture]
public class CleanupExpiredPhotosUseCaseTests
{
    private IRoomPhotoRepository _photoRepository = null!;
    private FakePhotoStorage _storage = null!;
    private CapturingLogger<CleanupExpiredPhotosUseCase> _logger = null!;
    private CleanupExpiredPhotosUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _photoRepository = Substitute.For<IRoomPhotoRepository>();
        _storage = new FakePhotoStorage();
        _logger = new CapturingLogger<CleanupExpiredPhotosUseCase>();
        _useCase = new CleanupExpiredPhotosUseCase(_photoRepository, _storage, _logger);
    }

    [Test]
    public async Task ExecuteAsync_RemovesExpiredRowsAndTheirFiles()
    {
        var expired = new[]
        {
            AppTestData.Photo("photo-a", createdAtUtc: DateTime.UtcNow.AddHours(-30)),
            AppTestData.Photo("photo-b", createdAtUtc: DateTime.UtcNow.AddHours(-25))
        };
        DateTime? cutoff = null;

        _photoRepository
            .ListExpiredUnattachedAsync(Arg.Do<DateTime>(value => cutoff = value), Arg.Any<CancellationToken>())
            .Returns(expired);
        _photoRepository
            .DeleteUnattachedAsync("photo-a", "landlord-1", Arg.Any<CancellationToken>())
            .Returns(new PhotoDeleteAttempt(PhotoDeleteOutcome.Deleted, expired[0]));
        _photoRepository
            .DeleteUnattachedAsync("photo-b", "landlord-1", Arg.Any<CancellationToken>())
            .Returns(new PhotoDeleteAttempt(PhotoDeleteOutcome.Deleted, expired[1]));

        var removed = await _useCase.ExecuteAsync();

        Assert.That(removed, Is.EqualTo(2));
        Assert.That(cutoff, Is.Not.Null);
        Assert.That(
            cutoff!.Value,
            Is.EqualTo(DateTime.UtcNow - PhotoFileRules.UnattachedPhotoLifetime).Within(TimeSpan.FromMinutes(1)),
            "BR-MED-03: cutoff = now - 24h.");
        Assert.That(_storage.DeletedKeys, Has.Count.EqualTo(6), "Ba file cho mỗi ảnh.");
        Assert.That(_logger.Entries, Is.Empty);
    }

    [Test]
    public async Task ExecuteAsync_PhotoAttachedInTheMeantime_IsSkipped()
    {
        var photo = AppTestData.Photo("photo-race");
        _photoRepository
            .ListExpiredUnattachedAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(new[] { photo });
        _photoRepository
            .DeleteUnattachedAsync("photo-race", "landlord-1", Arg.Any<CancellationToken>())
            .Returns(new PhotoDeleteAttempt(PhotoDeleteOutcome.Attached, photo));

        var removed = await _useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.Zero);
            Assert.That(_storage.DeletedKeys, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_NothingExpired_ReturnsZero()
    {
        _photoRepository
            .ListExpiredUnattachedAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<RoomPhoto>());

        var removed = await _useCase.ExecuteAsync();

        Assert.That(removed, Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_RepositoryFailsForOnePhoto_LogsAndContinues()
    {
        var expired = new[]
        {
            AppTestData.Photo("photo-a"),
            AppTestData.Photo("photo-b")
        };
        _photoRepository
            .ListExpiredUnattachedAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(expired);
        _photoRepository
            .DeleteUnattachedAsync("photo-a", "landlord-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PhotoDeleteAttempt>(new InvalidOperationException("db down")));
        _photoRepository
            .DeleteUnattachedAsync("photo-b", "landlord-1", Arg.Any<CancellationToken>())
            .Returns(new PhotoDeleteAttempt(PhotoDeleteOutcome.Deleted, expired[1]));

        var removed = await _useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.EqualTo(1), "Ảnh lỗi bị bỏ qua, ảnh còn lại vẫn được dọn.");
            Assert.That(_storage.DeletedKeys, Has.Count.EqualTo(3), "Chỉ file của photo-b bị xoá.");
            Assert.That(_storage.DeletedKeys.Any(key => key.Contains("photo-a", StringComparison.Ordinal)), Is.False);
            Assert.That(_logger.Entries.Any(entry =>
                    entry.Level == LogLevel.Warning
                    && entry.Message.Contains("photo-a", StringComparison.Ordinal)
                    && entry.Message.Contains("InvalidOperationException", StringComparison.Ordinal)),
                Is.True);
        });
    }

    [Test]
    public async Task ExecuteAsync_FileCleanupFailsForOnePhoto_LogsAndContinues()
    {
        var expired = new[]
        {
            AppTestData.Photo("photo-a"),
            AppTestData.Photo("photo-b")
        };
        _photoRepository
            .ListExpiredUnattachedAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(expired);
        _photoRepository
            .DeleteUnattachedAsync("photo-a", "landlord-1", Arg.Any<CancellationToken>())
            .Returns(new PhotoDeleteAttempt(PhotoDeleteOutcome.Deleted, expired[0]));
        _photoRepository
            .DeleteUnattachedAsync("photo-b", "landlord-1", Arg.Any<CancellationToken>())
            .Returns(new PhotoDeleteAttempt(PhotoDeleteOutcome.Deleted, expired[1]));

        var storage = Substitute.For<IPhotoStoragePort>();
        storage.DeleteAsync(Arg.Is<string>(key => key.Contains("photo-a", StringComparison.Ordinal)), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new IOException("disk full"));
        storage.DeleteAsync(Arg.Is<string>(key => key.Contains("photo-b", StringComparison.Ordinal)), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var logger = new CapturingLogger<CleanupExpiredPhotosUseCase>();
        var useCase = new CleanupExpiredPhotosUseCase(_photoRepository, storage, logger);

        var removed = await useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.EqualTo(2), "DB đã xoá cả hai; lỗi file chỉ là best-effort.");
            Assert.That(logger.Entries.Any(entry =>
                    entry.Level == LogLevel.Warning
                    && entry.Message.Contains("photo-a", StringComparison.Ordinal)
                    && entry.Message.Contains("IOException", StringComparison.Ordinal)),
                Is.True);
            Assert.That(logger.Entries.Any(entry => entry.Message.Contains("photo-b", StringComparison.Ordinal)), Is.False);
        });
        await storage.Received(3).DeleteAsync(
            Arg.Is<string>(key => key.Contains("photo-b", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }
}
