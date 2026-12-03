using System.Runtime.CompilerServices;

namespace RoomToRentRadar.Datastore.Sqlite.Context;

/// <summary>
/// Serializes SQLite operations across concurrent scopes when sharing an in-memory connection
/// (<see cref="SqliteDbContext.OwnsSharedConnection"/>) or executing atomic multi-step reservations.
/// </summary>
internal static class SqliteSharedConnectionGate
{
    private static readonly ConditionalWeakTable<SqliteDbContext, SemaphoreSlim> Gates = new();

    public static async ValueTask<Releaser> AcquireAsync(
        SqliteDbContext dbContext,
        bool alwaysSerialize = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        // Ambient UnitOfWork already executes within a single scoped connection/transaction.
        if (SqliteAmbientTransaction.Current is not null)
        {
            return default;
        }

        if (!alwaysSerialize && !dbContext.OwnsSharedConnection)
        {
            return default;
        }

        var gate = Gates.GetValue(dbContext, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        return new Releaser(gate);
    }

    internal readonly struct Releaser(SemaphoreSlim? gate) : IDisposable
    {
        public void Dispose() => gate?.Release();
    }
}
