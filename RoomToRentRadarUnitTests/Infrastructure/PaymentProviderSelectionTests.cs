using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class PaymentProviderSelectionTests
{
    private const string PaymentOrderId = "0123456789abcdef0123456789abcdef";
    private const string ProviderOrderRef = "RTR-0123456789ab-A1";
    private const string CheckoutInitUrl = "https://pay-sandbox.sepay.vn/v1/checkout/init";

    [Test]
    public void AddInfrastructure_ConfiguredSettings_ResolvesSepayGatewayAdapter()
    {
        var settings = CreateConfiguredSettings();
        var services = BuildServices(settings);
        using var provider = services.BuildServiceProvider();

        var paymentProvider = provider.GetRequiredService<IPaymentProviderPort>();
        var form = paymentProvider.BuildSignedCheckoutForm(new PaymentCheckoutFormBuildRequest(
            PaymentOrderId: PaymentOrderId,
            AttemptNumber: 1,
            ProviderOrderRef: ProviderOrderRef,
            AmountVnd: 2_000_000,
            Currency: PaymentCurrency.VND,
            ReturnUrl: new Uri($"https://example.test/api/payments/return?orderId={PaymentOrderId}")));

        Assert.Multiple(() =>
        {
            Assert.That(paymentProvider, Is.TypeOf<SepayPaymentGatewayAdapter>());
            Assert.That(paymentProvider.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(provider.GetRequiredService<PaymentSettings>(), Is.SameAs(settings));
            Assert.That(form.FormActionUrl.AbsoluteUri, Is.EqualTo(CheckoutInitUrl));
            Assert.That(form.FormActionOrigin, Is.EqualTo("https://pay-sandbox.sepay.vn"));
            Assert.That(form.FormFields["order_invoice_number"], Is.EqualTo(ProviderOrderRef));
            Assert.That(form.FormFields["merchant"], Is.EqualTo(settings.MerchantId));
            Assert.That(form.FormFields.ContainsKey("signature"), Is.True);
        });
    }

    [Test]
    public async Task AddInfrastructure_IncompleteDevelopmentSettings_ResolvesUnconfiguredProviderFailClosed()
    {
        var settings = new PaymentSettings
        {
            CheckoutInitUrl = CheckoutInitUrl,
            PublicBaseUrl = "https://example.test"
        };
        var services = BuildServices(settings);
        using var provider = services.BuildServiceProvider();

        var paymentProvider = provider.GetRequiredService<IPaymentProviderPort>();
        var exception = Assert.ThrowsAsync<PaymentProviderUnavailableException>(
            async () => await paymentProvider.LookupOrderAsync("RTR-x-A1"));
        var webhookResult = paymentProvider.AuthenticateAndNormalizeWebhook(
            ReadOnlySpan<byte>.Empty,
            "wrong-secret");

        Assert.Multiple(() =>
        {
            Assert.That(paymentProvider, Is.TypeOf<UnconfiguredPaymentProviderAdapter>());
            Assert.That(paymentProvider, Is.Not.InstanceOf<MockPaymentProviderAdapter>());
            Assert.That(exception, Is.InstanceOf<PaymentProviderUnavailableException>());
            Assert.That(webhookResult.IsAuthenticated, Is.False);
            Assert.That(provider.GetRequiredService<PaymentSettings>(), Is.SameAs(settings));
        });
    }

    [Test]
    public async Task AddInfrastructure_MockProviderEnabled_ResolvesMockAdapterAndSharedScenarioStore()
    {
        var settings = new PaymentSettings { UseMockProvider = true };
        var services = BuildServices(settings);
        using var provider = services.BuildServiceProvider();

        var paymentProvider = provider.GetRequiredService<IPaymentProviderPort>();
        var firstStore = provider.GetRequiredService<MockPaymentScenarioStore>();
        var secondStore = provider.GetRequiredService<MockPaymentScenarioStore>();
        firstStore.SetCaptured(ProviderOrderRef, 2_000_000);
        var firstLookup = await paymentProvider.LookupOrderAsync(ProviderOrderRef);
        var secondLookup = await paymentProvider.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(paymentProvider, Is.TypeOf<MockPaymentProviderAdapter>());
            Assert.That(paymentProvider.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(provider.GetRequiredService<PaymentSettings>(), Is.SameAs(settings));
            Assert.That(firstStore, Is.SameAs(secondStore));
            Assert.That(firstLookup.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(firstLookup.ProviderTransactionRef, Is.EqualTo($"MOCK-TX-{ProviderOrderRef}"));
            Assert.That(firstLookup.ReportedAmountRaw, Is.EqualTo("2000000"));
            Assert.That(secondLookup, Is.EqualTo(firstLookup));
        });
    }

    [Test]
    public void AddInfrastructure_ConfiguredIncompleteAndMockModes_RegisterPaymentProviderExactlyOnce()
    {
        var configuredServices = BuildServices(CreateConfiguredSettings());
        var incompleteServices = BuildServices(new PaymentSettings());
        var mockServices = BuildServices(new PaymentSettings { UseMockProvider = true });

        Assert.Multiple(() =>
        {
            Assert.That(
                configuredServices.Count(descriptor => descriptor.ServiceType == typeof(IPaymentProviderPort)),
                Is.EqualTo(1));
            Assert.That(
                incompleteServices.Count(descriptor => descriptor.ServiceType == typeof(IPaymentProviderPort)),
                Is.EqualTo(1));
            Assert.That(
                mockServices.Count(descriptor => descriptor.ServiceType == typeof(IPaymentProviderPort)),
                Is.EqualTo(1));
        });
    }

    [Test]
    public void AddInfrastructure_WithPreRegisteredPaymentProvider_KeepsFakeInstance()
    {
        var settings = CreateConfiguredSettings();
        var services = new ServiceCollection();
        var fakeProvider = Substitute.For<IPaymentProviderPort>();
        services.AddSingleton(fakeProvider);
        services.AddInfrastructure(paymentSettings: settings);
        using var provider = services.BuildServiceProvider();

        Assert.That(provider.GetRequiredService<IPaymentProviderPort>(), Is.SameAs(fakeProvider));
    }

    [Test]
    public void ValidateForEnvironment_NonDevelopmentWithMockProvider_ThrowsMockProhibition()
    {
        var settings = new PaymentSettings { UseMockProvider = true };

        var exception = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: false));

        Assert.That(exception!.Message, Is.EqualTo(
            "CRITICAL: Mock payment provider is strictly prohibited outside the Development environment."));
    }

    private static PaymentSettings CreateConfiguredSettings() => new()
    {
        MerchantId = "merchant-test",
        CheckoutSecretKey = "checkout-secret-test",
        IpnSecretKey = "ipn-secret-test",
        CheckoutInitUrl = CheckoutInitUrl,
        OrderApiBaseUrl = "https://pgapi-sandbox.sepay.vn",
        PublicBaseUrl = "https://example.test"
    };

    private static ServiceCollection BuildServices(PaymentSettings settings)
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(paymentSettings: settings);
        return services;
    }
}
