using Microsoft.AspNetCore.Authentication;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Auth;

namespace RoomToRentRadar.Api.DependencyInjection;

public static class AuthServiceCollectionExtensions
{
    public static IServiceCollection AddRadarAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var isDevelopment = environment.IsDevelopment();
        var jwtOptions = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey)
            || string.Equals(jwtOptions.SigningKey, JwtOptions.DefaultDevSigningKey, StringComparison.Ordinal))
        {
            if (!isDevelopment)
            {
                // Khoá dev nằm công khai trong source: dùng ở Staging/Production sẽ cho phép ai cũng ký được JWT.
                throw new InvalidOperationException(
                    "Thiếu Jwt:SigningKey. Đặt biến môi trường Jwt__SigningKey (>= 32 byte) khi chạy ngoài Development.");
            }

            jwtOptions.SigningKey = JwtOptions.DefaultDevSigningKey;
        }

        services.AddSingleton(jwtOptions);
        // Tài khoản demo (mật khẩu 123456, gồm cả Moderator) chỉ tồn tại ở Development.
        services.AddSingleton<IUserAccountRepository>(_ => new InMemoryUserAccountRepository(seedDemoAccounts: isDevelopment));
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        // Singleton: AuthService là Scoped, bộ đếm sai mật khẩu phải sống xuyên request.
        services.AddSingleton<ILoginAttemptTracker>(_ => new InMemoryLoginAttemptTracker());
        services.AddScoped<IAuthService, AuthService>();

        services
            .AddAuthentication(RadarJwtAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, RadarJwtAuthenticationHandler>(
                RadarJwtAuthenticationHandler.SchemeName,
                _ => { });
        services.AddAuthorization();

        return services;
    }
}
