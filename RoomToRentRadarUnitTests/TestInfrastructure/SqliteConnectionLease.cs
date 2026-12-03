using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Leases a <see cref="SqliteConnection"/> from <see cref="SqliteDbContext"/> and only disposes it
/// when the connection is not the shared in-memory keep-alive connection.
/// </summary>
public sealed class SqliteConnectionLease : IDisposable
{
    private readonly bool _ownsConnection;
    private bool _disposed;

    public SqliteConnectionLease(SqliteConnection connection, bool ownsConnection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Connection = connection;
        _ownsConnection = ownsConnection;
    }

    public SqliteConnection Connection { get; }

    public static SqliteConnectionLease Acquire(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        var connection = dbContext.CreateOpenConnection();
        return new SqliteConnectionLease(connection, ownsConnection: !dbContext.OwnsSharedConnection);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsConnection)
        {
            Connection.Dispose();
        }
    }
}
