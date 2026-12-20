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

    public List<Entry> Entries { get; } = [];

    public IReadOnlyList<Entry> Warnings => Entries.Where(e => e.Level == LogLevel.Warning).ToList();

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NoopScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Entries.Add(new Entry(logLevel, exception, formatter(state, exception)));
    }
}
