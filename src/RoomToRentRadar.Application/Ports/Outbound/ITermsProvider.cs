using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record LegalDocumentSnapshot(
    LegalDocumentType DocumentType,
    string Version,
    DateTimeOffset EffectiveAtUtc,
    string Title,
    string Summary,
    string Content,
    string? Url,
    string DocumentHash);

public sealed record LegalDocumentsSnapshot(
    LegalDocumentSnapshot Terms,
    LegalDocumentSnapshot Privacy);

public interface ITermsProvider
{
    LegalDocumentsSnapshot GetCurrentTerms();
}
