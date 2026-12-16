using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace RoomToRentRadar.Api.Services.Ai;

/// <summary>
/// Gọi Claude qua SDK chính thức (Messages API). Bật server-side fallback để khi model chính từ chối
/// một yêu cầu, API tự chuyển sang model dự phòng trong cùng lượt gọi. Mọi lỗi đều trả null để service fallback.
/// </summary>
public sealed class ClaudeAiTextGenerator(
    AnthropicClient client,
    IOptions<AiOptions> options,
    ILogger<ClaudeAiTextGenerator> logger) : IAiTextGenerator
{
    private const string ServerSideFallbackBeta = "server-side-fallback-2026-07-01";

    private readonly AiOptions _options = options.Value;

    public bool IsEnabled => true;

    public async Task<string?> GenerateAsync(
        string systemPrompt,
        IReadOnlyList<AiChatTurn> turns,
        CancellationToken cancellationToken = default)
    {
        if (turns.Count == 0 || !turns[^1].IsUser)
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));

        try
        {
            var response = await client.Beta.Messages.Create(
                new MessageCreateParams
                {
                    Model = _options.Model,
                    MaxTokens = _options.MaxOutputTokens,
                    System = systemPrompt,
                    Messages = turns.Select(ToMessageParam).ToList(),
                    // Câu trả lời ngắn, cần nhanh: effort thấp (Claude Opus 5.5 luôn bật adaptive thinking).
                    OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                    Betas = [ServerSideFallbackBeta],
                    Fallbacks = new Default(),
                },
                timeout.Token);

            if (response.StopReason == "refusal")
            {
                logger.LogWarning("Claude declined the request; using rule-based answer instead.");
                return null;
            }

            var text = string.Join(
                "\n",
                response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text)).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Claude call timed out after {Seconds}s; using rule-based answer.", _options.TimeoutSeconds);
            return null;
        }
        catch (AnthropicException ex)
        {
            logger.LogWarning(ex, "Claude call failed; using rule-based answer.");
            return null;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Claude is unreachable; using rule-based answer.");
            return null;
        }
    }

    private static BetaMessageParam ToMessageParam(AiChatTurn turn) => turn.IsUser
        ? new BetaUserMessageParam { Content = turn.Text }
        : new BetaAssistantMessageParam { Content = turn.Text };
}
