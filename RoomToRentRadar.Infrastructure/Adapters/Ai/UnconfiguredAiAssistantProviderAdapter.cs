using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Ai;

/// <summary>
/// Fail-safe placeholder adapter used when a remote LLM provider is selected without a configured adapter/API key
/// (T17.1; replaced by <c>GeminiAiAssistantProviderAdapter</c> in T17.2). Throws <see cref="AiProviderUnavailableException"/>
/// so the API returns 503 AI_PROVIDER_UNAVAILABLE and the client shows a graceful fallback (BR-AI-04).
/// </summary>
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
