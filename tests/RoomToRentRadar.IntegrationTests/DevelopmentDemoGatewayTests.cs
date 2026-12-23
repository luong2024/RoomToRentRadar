using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Payments;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Bootstrap.DependencyInjection;

namespace RoomToRentRadar.IntegrationTests;

public sealed class DevelopmentDemoGatewayTests
{
    [Test]
    public void DemoWithoutDevelopmentHostIsRejected()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DepositPayment:Mode"] = "Demo" }).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddDepositPaymentFeature(config));
    }

    [TestCase(15, GatewayTransactionState.Pending)]
    [TestCase(-1, GatewayTransactionState.Expired)]
    public async Task DemoQrAndStatusUseSameOrder(int minutes, GatewayTransactionState expected)
    {
        var options = new DepositPaymentOptions { Mode = "Demo", Enabled = true };
        Assert.That(new DepositPaymentOptionsValidator().Validate(null, options).Succeeded, Is.True);
        var gateway = new DevelopmentDemoGateway(Options.Create(options), TimeProvider.System);
        var id = Guid.NewGuid();
        var result = await gateway.CreatePaymentAsync(new(id, "DEP123", 3500, "VND", "preview",
            DateTimeOffset.UtcNow.AddMinutes(minutes)));
        Assert.That(result.PaymentQrPayload, Is.EqualTo($"https://demo.invalid/deposits/{id:D}"));
        var status = await gateway.QueryTransactionAsync(new("DEP123", result.ProviderOrderId, 3500, "VND"));
        Assert.That(status.State, Is.EqualTo(expected));
    }
}
