using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface ITermsAcceptanceRepository
{
    Task<TermsAcceptanceRecord?> GetByUserDocumentAndVersionAsync(
        Guid userId,
        LegalDocumentType documentType,
        string version,
        CancellationToken cancellationToken = default);

    Task AddAsync(TermsAcceptanceRecord record, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TermsAcceptanceRecord>> GetByUserIdAsync(
        Guid userId,
        int limit = 50,
        CancellationToken cancellationToken = default);
}
