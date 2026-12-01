namespace RoomToRentRadar.Adapters.Outbound.Storage;

internal sealed record KycBlobReadResult(string ContentType, long ContentLength, byte[]? Content);

internal interface IKycBlobBackend
{
    Task<KycBlobReadResult> ReadAsync(string name, long maximumLength, CancellationToken cancellationToken);
    Task PromoteAsync(string source, string destination, CancellationToken cancellationToken);
    Task DeleteAsync(string name, CancellationToken cancellationToken);
    Task DeletePrefixAsync(string prefix, CancellationToken cancellationToken);
}
