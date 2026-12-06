using System.Globalization;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Api.Features.Payments;

namespace RoomToRentRadar.Api.Tests.Infrastructure;

/// <summary>Builds SePay IPN webhook payloads and requests authenticated with the test merchant secret.</summary>
public static class PaymentTestHelpers
{
    public const string IpnPath = "/api/v1/payments/sepay/ipn";

    public const string ReturnPath = "/api/v1/payments/sepay/return";

    public static string CreateIpnJson(
        string txnRef,
        long amount,
        string notificationType = "ORDER_PAID",
        string orderStatus = "CAPTURED",
        string transactionStatus = "APPROVED",
        string transactionId = "14523176",
        bool numericAmount = false)
    {
        object orderAmount = numericAmount
            ? amount
            : $"{amount.ToString(CultureInfo.InvariantCulture)}.00";

        var payload = new
        {
            timestamp = 1757058220L,
            notification_type = notificationType,
            order = new
            {
                id = "ord-uuid-001",
                order_id = "SP-ORD-001",
                order_status = orderStatus,
                order_currency = "VND",
                order_amount = orderAmount,
                order_invoice_number = txnRef,
                order_description = "Thanh toan dat coc"
            },
            transaction = new
            {
                id = transactionId,
                payment_method = "BANK_TRANSFER",
                transaction_status = transactionStatus
            }
        };

        return JsonSerializer.Serialize(payload);
    }

    public static HttpRequestMessage CreateIpnRequest(
        string rawJsonBody,
        string? secretKey = ListingsApiFactory.TestSePayIpnSecretKey,
        string requestUri = IpnPath)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(rawJsonBody, Encoding.UTF8, "application/json")
        };

        if (secretKey is not null)
        {
            request.Headers.TryAddWithoutValidation(SePayCallbacksController.SecretKeyHeaderName, secretKey);
        }

        return request;
    }
}
