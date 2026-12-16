using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Ai;

public sealed class UnconfiguredAiAssistantProviderAdapter : IAiAssistantProviderPort
{
    private readonly string _providerName;

    public UnconfiguredAiAssistantProviderAdapter(string providerName)
    {
        _providerName = string.IsNullOrWhiteSpace(providerName) ? "Unknown" : providerName.Trim();
    }

    public Task<AiProviderResponse> GenerateTurnAsync(
        AiProviderRequest request,
        CancellationToken ct = default) =>
        throw new AiProviderUnavailableException(
            $"AI assistant provider '{_providerName}' is not configured or unavailable.");
}
