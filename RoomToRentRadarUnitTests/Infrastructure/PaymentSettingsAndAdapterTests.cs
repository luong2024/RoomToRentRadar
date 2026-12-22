using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class PaymentSettingsAndAdapterTests
{
    private static readonly string[] RequiredPaymentKeys =
    [
        "Payments:MerchantId",
        "Payments:CheckoutSecretKey",
        "Payments:IpnSecretKey",
        "Payments:CheckoutInitUrl",
        "Payments:OrderApiBaseUrl",
        "Payments:PublicBaseUrl"
    ];

    [Test]
    public void PaymentSettings_Defaults_AreSecureAndUseDocumentedRateLimits()
    {
        var settings = new PaymentSettings();

        Assert.Multiple(() =>
        {
            Assert.That(settings.UseMockProvider, Is.False);
            Assert.That(settings.RateLimitPerMinute, Is.EqualTo(60));
            Assert.That(settings.WebhookRateLimitPerMinute, Is.EqualTo(60));
            Assert.That(settings.IsConfigured, Is.False);
        });
    }

    [Test]
    public void ValidateForEnvironment_Development_AllowsMissingKeys()
    {
        var settings = new PaymentSettings();

        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment: true));
    }

    [Test]
    public void ValidateForEnvironment_NonDevelopment_MissingKeys_ThrowsNamingMissingKeys()
    {
        var settings = new PaymentSettings();

        var ex = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: false));

        Assert.That(ex, Is.Not.Null);
        Assert.Multiple(() =>
        {
            foreach (var key in RequiredPaymentKeys)
            {
                Assert.That(ex!.Message, Does.Contain(key));
            }
        });
    }

    [Test]
    public void ValidateForEnvironment_NonDevelopment_UseMockProviderEnabled_ThrowsEvenWhenConfigured()
    {
        var settings = CreateConfiguredSettings();
        settings.UseMockProvider = true;

        var ex = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: false));

        Assert.That(ex!.Message, Is.EqualTo(
            "CRITICAL: Mock payment provider is strictly prohibited outside the Development environment."));
    }

    [Test]
    public void ValidateForEnvironment_NonDevelopment_AllRequiredKeysSet_Passes()
    {
        var settings = CreateConfiguredSettings();

        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment: false));
        Assert.That(settings.IsConfigured, Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ValidateForEnvironment_ConfiguredValidSandboxUrls_Passes(bool isDevelopment)
    {
        var settings = CreateConfiguredSettings();

        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ValidateForEnvironment_ConfiguredPublicBaseUrlLocalhost_Passes(bool isDevelopment)
    {
        var settings = CreateConfiguredSettings();
        settings.PublicBaseUrl = "https://localhost";

        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment));
    }

    [TestCase("http://pay-sandbox.sepay.vn/v1/checkout/init")]
    [TestCase("https://pay.sepay.vn/v1/checkout/init")]
    [TestCase("https://evil.example/v1/checkout/init")]
    [TestCase("https://pay-sandbox.sepay.vn:8443/v1/checkout/init")]
    [TestCase("https://user@pay-sandbox.sepay.vn/v1/checkout/init")]
    [TestCase("/v1/checkout/init")]
    [TestCase("not-a-url")]
    public void ValidateForEnvironment_ConfiguredInvalidCheckoutInitUrl_ThrowsNamingKeyWithoutLeakingValues(
        string invalidUrl)
    {
        var settings = CreateConfiguredSettings();
        settings.CheckoutInitUrl = invalidUrl;

        var ex = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: true));

        AssertUrlValidationFailure(
            ex!,
            "Payments:CheckoutInitUrl must be an absolute HTTPS URL on the approved SePay sandbox host.",
            invalidUrl);
    }

    [Test]
    public void ValidateForEnvironment_NonDevelopmentConfiguredInvalidCheckoutInitUrl_ThrowsNamingKey()
    {
        var settings = CreateConfiguredSettings();
        settings.CheckoutInitUrl = "https://pay.sepay.vn/v1/checkout/init";

        var ex = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: false));

        AssertUrlValidationFailure(
            ex!,
            "Payments:CheckoutInitUrl must be an absolute HTTPS URL on the approved SePay sandbox host.",
            settings.CheckoutInitUrl);
    }

    [TestCase("http://pgapi-sandbox.sepay.vn")]
    [TestCase("https://pgapi.sepay.vn")]
    [TestCase("https://evil.example")]
    [TestCase("https://pgapi-sandbox.sepay.vn:8443")]
    [TestCase("https://user@pgapi-sandbox.sepay.vn")]
    public void ValidateForEnvironment_ConfiguredInvalidOrderApiBaseUrl_ThrowsNamingKeyWithoutLeakingValues(
        string invalidUrl)
    {
        var settings = CreateConfiguredSettings();
        settings.OrderApiBaseUrl = invalidUrl;

        var ex = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: true));

        AssertUrlValidationFailure(
            ex!,
            "Payments:OrderApiBaseUrl must be an absolute HTTPS URL on the approved SePay sandbox host.",
            invalidUrl);
    }

    [TestCase("http://example.test")]
    [TestCase("/api/payments/return")]
    [TestCase("not-a-url")]
    public void ValidateForEnvironment_ConfiguredInvalidPublicBaseUrl_ThrowsNamingKeyWithoutLeakingValues(
        string invalidUrl)
    {
        var settings = CreateConfiguredSettings();
        settings.PublicBaseUrl = invalidUrl;

        var ex = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: true));

        AssertUrlValidationFailure(
            ex!,
            "Payments:PublicBaseUrl must be an absolute HTTPS URL.",
            invalidUrl);
    }

    [Test]
    public void ValidateForEnvironment_DevelopmentMockWithMissingKeysAndInvalidUrls_DoesNotThrow()
    {
        var settings = new PaymentSettings
        {
            UseMockProvider = true,
            CheckoutInitUrl = "http://evil.example/v1/checkout/init",
            OrderApiBaseUrl = "not-a-url",
            PublicBaseUrl = "http://localhost:5000"
        };

        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment: true));
    }

    [Test]
    public void ValidateForEnvironment_DevelopmentMockWithConfiguredInvalidUrls_DoesNotThrow()
    {
        var settings = CreateConfiguredSettings();
        settings.UseMockProvider = true;
        settings.CheckoutInitUrl = "http://evil.example/v1/checkout/init";
        settings.OrderApiBaseUrl = "https://evil.example";
        settings.PublicBaseUrl = "http://localhost:5000";

        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment: true));
    }

    [Test]
    public void ValidateForEnvironment_DevelopmentIncompleteConfigWithInvalidUrls_DoesNotThrow()
    {
        var settings = new PaymentSettings
        {
            MerchantId = "merchant-test",
            CheckoutInitUrl = "http://evil.example/v1/checkout/init",
            OrderApiBaseUrl = "not-a-url",
            PublicBaseUrl = "http://localhost:5000"
        };

        Assert.That(settings.IsConfigured, Is.False);
        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment: true));
    }

    private static void AssertUrlValidationFailure(
        InvalidOperationException exception,
        string expectedMessage,
        string invalidValue)
    {
        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Is.EqualTo(expectedMessage));
            Assert.That(exception.Message, Does.Not.Contain(invalidValue));
            Assert.That(exception.Message, Does.Not.Contain("checkout-secret-test"));
            Assert.That(exception.Message, Does.Not.Contain("ipn-secret-test"));
            Assert.That(exception.Message, Does.Not.Contain("merchant-test"));
        });
    }

    [TestCase(0, 60, "Payments:RateLimitPerMinute")]
    [TestCase(-1, 60, "Payments:RateLimitPerMinute")]
    [TestCase(60, 0, "Payments:WebhookRateLimitPerMinute")]
    [TestCase(60, -5, "Payments:WebhookRateLimitPerMinute")]
    public void ValidateForEnvironment_NonPositiveRateLimit_Throws(
        int rateLimitPerMinute,
        int webhookRateLimitPerMinute,
        string expectedKey)
    {
        var settings = new PaymentSettings
        {
            RateLimitPerMinute = rateLimitPerMinute,
            WebhookRateLimitPerMinute = webhookRateLimitPerMinute
        };

        var ex = Assert.Throws<InvalidOperationException>(
            () => settings.ValidateForEnvironment(isDevelopment: true));

        Assert.That(ex!.Message, Does.Contain(expectedKey));
    }

    private static PaymentSettings CreateConfiguredSettings() => new()
    {
        MerchantId = "merchant-test",
        CheckoutSecretKey = "checkout-secret-test",
        IpnSecretKey = "ipn-secret-test",
        CheckoutInitUrl = "https://pay-sandbox.sepay.vn/v1/checkout/init",
        OrderApiBaseUrl = "https://pgapi-sandbox.sepay.vn",
        PublicBaseUrl = "https://example.test"
    };

    [Test]
    public void UnconfiguredPaymentProviderAdapter_Provider_IsSepayGateway()
    {
        var adapter = new UnconfiguredPaymentProviderAdapter();

        Assert.That(adapter.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
    }

    [Test]
    public void UnconfiguredPaymentProviderAdapter_BuildSignedCheckoutForm_ThrowsPaymentProviderUnavailableException()
    {
        var adapter = new UnconfiguredPaymentProviderAdapter();
        var request = new PaymentCheckoutFormBuildRequest(
            PaymentOrderId: "0123456789abcdef0123456789abcdef",
            AttemptNumber: 1,
            ProviderOrderRef: "RTR-0123456789ab-A1",
            AmountVnd: 500_000,
            Currency: PaymentCurrency.VND,
            ReturnUrl: new Uri("https://example.test/api/payments/return"));

        Assert.Throws<PaymentProviderUnavailableException>(() => adapter.BuildSignedCheckoutForm(request));
    }

    [Test]
    public async Task UnconfiguredPaymentProviderAdapter_LookupOrderAsync_ThrowsPaymentProviderUnavailableException()
    {
        var adapter = new UnconfiguredPaymentProviderAdapter();

        var exception = Assert.ThrowsAsync<PaymentProviderUnavailableException>(
            async () => await adapter.LookupOrderAsync("RTR-x-A1"));

        Assert.That(exception, Is.InstanceOf<PaymentProviderUnavailableException>());
        await Task.CompletedTask;
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_EmptyBody_ReturnsRejectedWithSha256OfEmptyBytes()
    {
        var adapter = new UnconfiguredPaymentProviderAdapter();

        var result = adapter.AuthenticateAndNormalizeWebhook(ReadOnlySpan<byte>.Empty, "wrong-secret");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.False);
            Assert.That(result.NormalizedPayload, Is.Null);
            Assert.That(result.IsMalformedPayload, Is.False);
            Assert.That(result.PayloadSha256, Is.EqualTo(
                "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"));
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_ArbitraryBytes_ReturnsRejectedWithLowercaseSha256WithoutSecrets()
    {
        var adapter = new UnconfiguredPaymentProviderAdapter();
        var body = Encoding.UTF8.GetBytes(
            "{\"notification_type\":\"ORDER_PAID\",\"order\":{\"order_invoice_number\":\"RTR-x-A1\"}}");
        var expectedHash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();

        var missingSecret = adapter.AuthenticateAndNormalizeWebhook(body, secretKeyHeader: null);
        var wrongSecret = adapter.AuthenticateAndNormalizeWebhook(body, secretKeyHeader: "wrong-secret");

        Assert.Multiple(() =>
        {
            foreach (var result in new[] { missingSecret, wrongSecret })
            {
                Assert.That(result.IsAuthenticated, Is.False);
                Assert.That(result.NormalizedPayload, Is.Null);
                Assert.That(result.IsMalformedPayload, Is.False);
                Assert.That(result.PayloadSha256, Is.EqualTo(expectedHash));
                Assert.That(result.PayloadSha256, Does.Match("^[0-9a-f]{64}$"));
                Assert.That(result.PayloadSha256, Does.Not.Contain("wrong-secret"));
            }
        });
    }

    [Test]
    public void AddInfrastructure_WithConfiguredPaymentSettings_RegistersSepayAdapterAndSettingsSingleton()
    {
        var settings = CreateConfiguredSettings();
        var services = new ServiceCollection();

        services.AddInfrastructure(paymentSettings: settings);

        using var provider = services.BuildServiceProvider();
        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<IPaymentProviderPort>(),
                Is.TypeOf<SepayPaymentGatewayAdapter>());
            Assert.That(provider.GetRequiredService<PaymentSettings>(), Is.SameAs(settings));
        });
    }

    [Test]
    public void ConfigurePolicies_PaymentPayerPolicy_RequiresAuthenticatedUserWithoutRoleRestriction()
    {
        var options = new AuthorizationOptions();

        AuthorizationPolicies.ConfigurePolicies(options);

        var policy = options.GetPolicy(AuthorizationPolicies.PaymentPayerPolicy);
        Assert.That(policy, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(policy!.Requirements.OfType<DenyAnonymousAuthorizationRequirement>(), Is.Not.Empty);
            Assert.That(policy!.Requirements.OfType<RolesAuthorizationRequirement>(), Is.Empty);
        });
    }
}
