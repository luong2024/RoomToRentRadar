using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.ViewModels.Deposits;
using RoomToRentRadar.Views.Deposits;

namespace RoomToRentRadar.Infrastructure.DependencyInjection;

/// <summary>
/// Isolated Mobile DI registrations for US21 / T21.2 Sandbox Deposit Checkout and Payment Result.
/// Separates shared infrastructure Singletons from Transient feature Pages and ViewModels
/// to match <see cref="ServiceCollectionExtensions"/> conventions.
/// </summary>
public static class DepositPaymentMobileServiceRegistration
{
    public static IServiceCollection AddDepositPaymentInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ISandboxPaymentUrlValidator, SandboxPaymentUrlValidator>();
        services.TryAddSingleton<IPaymentBrowserLauncher, MauiPaymentBrowserLauncher>();
        services.TryAddSingleton<IDepositAttemptStore, SecureDepositAttemptStore>();
        services.TryAddSingleton<IDepositPaymentCallbackCoordinator, DepositPaymentCallbackCoordinator>();

        services.TryAddSingleton<IDepositPaymentService>(sp =>
        {
            var handler = sp.GetRequiredService<AuthenticationHeaderHandler>();
            var httpClient = new HttpClient(handler)
            {
                BaseAddress = ResolveDepositBaseAddress(),
                Timeout = Timeout.InfiniteTimeSpan
            };

            return new DepositPaymentService(httpClient);
        });

        return services;
    }

    private static Uri ResolveDepositBaseAddress()
    {
#if ANDROID || IOS || MACCATALYST || WINDOWS
        return ApiConfiguration.GetBaseAddress();
#else
        return new Uri(ApiSettings.BaseUrl);
#endif
    }

    public static IServiceCollection AddDepositPaymentFeature(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddTransient<DepositCheckoutViewModel>();
        services.TryAddTransient<DepositCheckoutPage>();
        services.TryAddTransient<DepositPaymentResultViewModel>();
        services.TryAddTransient<DepositPaymentResultPage>();
        services.TryAddTransient<DepositHistoryViewModel>();
        services.TryAddTransient<DepositHistoryPage>();
        services.TryAddTransient<DepositNotificationsViewModel>();
        services.TryAddTransient<DepositNotificationsPage>();

        return services;
    }
}
