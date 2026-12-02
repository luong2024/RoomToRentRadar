using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.UseCases.Photos;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Photos;

/// <summary>
/// BR-MED-03 / ADR-008: the reconciliation sweep deletes old unreferenced <c>rooms/...</c> files,
/// keeps recent/referenced files, ignores everything outside <c>rooms/</c>, logs missing referenced
/// files without deleting rows, and survives per-file delete failures. Result counts must be exact.
/// </summary>
[TestFixture]
public class MediaReconciliationUseCaseTests
{
    private IRoomPhotoRepository _photoRepository = null!;
    private IPhotoStoragePort _storage = null!;
    private CapturingLogger<MediaReconciliationUseCase> _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _photoRepository = Substitute.For<IRoomPhotoRepository>();
        _storage = Substitute.For<IPhotoStoragePort>();
        _logger = new CapturingLogger<MediaReconciliationUseCase>();
    }

    [Test]
    public async Task ExecuteAsync_OldOrphan_IsDeleted()
    {
        var file = File("rooms/2026/01/orphan/original.jpg", DateTime.UtcNow.AddHours(-2));
        var useCase = NewUseCase([file], referencedKeys: []);

        var result = await useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.ScannedFiles, Is.EqualTo(1));
            Assert.That(result.ReferencedKeys, Is.Zero);
            Assert.That(result.OrphanCandidates, Is.EqualTo(1));
            Assert.That(result.DeletedFiles, Is.EqualTo(1));
            Assert.That(result.DeleteFailures, Is.Zero);
            Assert.That(result.MissingFiles, Is.Zero);
        });
        await _storage.Received(1).DeleteAsync(file.StorageKey, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_RecentOrphan_IsKept()
    {
        var file = File("rooms/2026/01/in-flight/original.jpg", DateTime.UtcNow.AddMinutes(-10));
        var useCase = NewUseCase([file], referencedKeys: []);

        var result = await useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.OrphanCandidates, Is.EqualTo(1));
            Assert.That(result.DeletedFiles, Is.Zero, "File trong grace period chưa được xoá.");
        });
        await _storage.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ReferencedFile_IsKept()
    {
        var file = File("rooms/2026/01/ref/original.jpg", DateTime.UtcNow.AddHours(-2));
        var useCase = NewUseCase([file], referencedKeys: [file.StorageKey]);

        var result = await useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.ReferencedKeys, Is.EqualTo(1));
            Assert.That(result.ScannedFiles, Is.EqualTo(1));
            Assert.That(result.OrphanCandidates, Is.Zero);
            Assert.That(result.DeletedFiles, Is.Zero);
            Assert.That(result.MissingFiles, Is.Zero);
        });
        await _storage.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_NonRoomsFile_IsIgnored()
    {
        var file = File("seed/rooms/2026/01/demo/original.jpg", DateTime.UtcNow.AddHours(-2));
        var useCase = NewUseCase([file], referencedKeys: []);

        var result = await useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.ScannedFiles, Is.EqualTo(1));
            Assert.That(result.OrphanCandidates, Is.Zero, "Chỉ file dưới rooms/ mới được quản lý.");
            Assert.That(result.DeletedFiles, Is.Zero);
        });
        await _storage.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingReferencedFile_IsCountedAndLoggedWithoutDeletingRows()
    {
        const string missingKey = "rooms/2026/01/missing/original.jpg";
        var useCase = NewUseCase([], referencedKeys: [missingKey]);

        var result = await useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.ReferencedKeys, Is.EqualTo(1));
            Assert.That(result.MissingFiles, Is.EqualTo(1));
            Assert.That(result.DeletedFiles, Is.Zero);
            Assert.That(_logger.Entries.Any(entry =>
                    entry.Message.Contains(missingKey, StringComparison.Ordinal)),
                Is.True);
        });
        await _photoRepository.DidNotReceiveWithAnyArgs().DeleteUnattachedAsync(default!, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_DeleteFailure_IsCountedAndLoopContinues()
    {
        const string failingKey = "rooms/2026/01/bad/original.jpg";
        const string healthyKey = "rooms/2026/01/good/original.jpg";
        var failing = File(failingKey, DateTime.UtcNow.AddHours(-2));
        var healthy = File(healthyKey, DateTime.UtcNow.AddHours(-2));

        _storage.DeleteAsync(failingKey, Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new IOException("disk full"));
        _storage.DeleteAsync(healthyKey, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var useCase = NewUseCase([failing, healthy], referencedKeys: []);

        var result = await useCase.ExecuteAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.ScannedFiles, Is.EqualTo(2));
            Assert.That(result.OrphanCandidates, Is.EqualTo(2));
            Assert.That(result.DeletedFiles, Is.EqualTo(1));
            Assert.That(result.DeleteFailures, Is.EqualTo(1));
            Assert.That(_logger.Entries.Any(entry =>
                    entry.Level == LogLevel.Warning
                    && entry.Message.Contains(failingKey, StringComparison.Ordinal)
                    && entry.Message.Contains("IOException", StringComparison.Ordinal)),
                Is.True);
        });
        await _storage.Received(1).DeleteAsync(failingKey, Arg.Any<CancellationToken>());
        await _storage.Received(1).DeleteAsync(healthyKey, Arg.Any<CancellationToken>());
    }

    private MediaReconciliationUseCase NewUseCase(
        IReadOnlyList<MediaFileInfo> files,
        IReadOnlyList<string> referencedKeys)
    {
        _photoRepository
            .ListReferencedStorageKeysAsync(Arg.Any<CancellationToken>())
            .Returns(referencedKeys);
        return new MediaReconciliationUseCase(
            _photoRepository,
            new FakeMediaInventory(files),
            _storage,
            _logger);
    }

    private static MediaFileInfo File(string storageKey, DateTime lastWriteTimeUtc) =>
        new(storageKey, LengthBytes: 1_024, lastWriteTimeUtc);

    private sealed class FakeMediaInventory(IReadOnlyList<MediaFileInfo> files) : IMediaInventoryPort
    {
        public async IAsyncEnumerable<MediaFileInfo> ListAsync(
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return file;
            }
        }
    }
}

/// <summary>One structured log entry captured by <see cref="CapturingLogger{T}"/>.</summary>
internal sealed record CapturingLogEntry(LogLevel Level, string Message, Exception? Exception);

/// <summary>
/// Minimal in-memory <see cref="ILogger{T}"/> for assertions; no extra package or test framework hook.
/// </summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public List<CapturingLogEntry> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Entries.Add(new CapturingLogEntry(logLevel, formatter(state, exception), exception));
}
