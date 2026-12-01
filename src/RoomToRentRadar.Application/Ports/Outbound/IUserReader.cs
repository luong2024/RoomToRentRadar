using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Narrow outbound read-only port for loading a <see cref="User"/> aggregate by identifier.
/// </summary>
public interface IUserReader
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
}
