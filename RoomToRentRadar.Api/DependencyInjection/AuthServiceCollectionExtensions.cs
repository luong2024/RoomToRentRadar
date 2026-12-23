using Microsoft.AspNetCore.Authentication;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Auth;

namespace RoomToRentRadar.Api.DependencyInjection;

public static class AuthServiceCollectionExtensions
{
    public static IServiceCollection AddRadarAuth(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var jwtOptions = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey))
        {
            jwtOptions.SigningKey = JwtOptions.DefaultDevSigningKey;
        }

        services.AddSingleton(jwtOptions);
        services.AddSingleton<IUserAccountRepository>(_ => new InMemoryUserAccountRepository());
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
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
