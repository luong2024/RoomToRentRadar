using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadarUnitTests.Services.Chat;

internal sealed class RecordingLogger<T> : ILogger<T>
{
    private sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();

        public void Dispose()
        {
        }
    }

    public sealed record Entry(LogLevel Level, Exception? Exception, string Message);

    private readonly TaskCompletionSource<Entry> _firstError = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConcurrentQueue<Entry> Entries { get; } = new();

    public IReadOnlyList<Entry> Warnings => Entries.Where(e => e.Level == LogLevel.Warning).ToList();

    public async Task AssertSingleSafeErrorAsync(string operation, Exception failure)
    {
        var error = await _firstError.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(Entries.Count(e => e.Level == LogLevel.Error), Is.EqualTo(1));
            Assert.That(error.Exception, Is.Null);
            Assert.That(error.Message, Does.Contain(operation));
            Assert.That(error.Message, Does.Contain(failure.GetType().Name));
            Assert.That(error.Message, Does.Not.Contain(failure.Message));
        });
    }

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NoopScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var entry = new Entry(logLevel, exception, formatter(state, exception));
        Entries.Enqueue(entry);
        if (logLevel == LogLevel.Error)
        {
            _firstError.TrySetResult(entry);
        }
    }
}
