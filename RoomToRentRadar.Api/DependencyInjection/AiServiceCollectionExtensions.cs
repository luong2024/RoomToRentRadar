using Anthropic;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Services.Ai;

namespace RoomToRentRadar.Api.DependencyInjection;

/// <summary>Đăng ký cổng LLM: chỉ tạo client Claude khi <c>Ai:Enabled = true</c>, còn lại dùng bản tắt.</summary>
public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddRadarAi(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AiOptions.SectionName);
        services.Configure<AiOptions>(section);

        if (!section.GetValue<bool>(nameof(AiOptions.Enabled)))
        {
            services.AddSingleton<IAiTextGenerator, DisabledAiTextGenerator>();
            return services;
        }

        var provider = section.GetValue<string>(nameof(AiOptions.Provider));
        var model = section.GetValue<string>(nameof(AiOptions.Model));
        if (string.Equals(provider, "Gemini", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(model) && model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)))
        {
            services.AddHttpClient<GeminiAiTextGenerator>();
            services.AddTransient<IAiTextGenerator>(sp => sp.GetRequiredService<GeminiAiTextGenerator>());
            return services;
        }

        services.AddSingleton(sp =>
        {
            var apiKey = sp.GetRequiredService<IOptions<AiOptions>>().Value.ApiKey;
            // Không có key trong cấu hình => SDK tự lấy ANTHROPIC_API_KEY / hồ sơ đăng nhập `ant auth login`.
            return string.IsNullOrWhiteSpace(apiKey) ? new AnthropicClient() : new AnthropicClient { ApiKey = apiKey };
        });
        services.AddSingleton<IAiTextGenerator, ClaudeAiTextGenerator>();
        return services;
    }
}
