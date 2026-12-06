using System.Net;
using System.Text;

namespace RoomToRentRadar.Services.Payments;

public static class SePayCheckoutHtmlBuilder
{
    public static string BuildAutoSubmitPage(
        Uri checkoutUrl,
        IReadOnlyDictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(checkoutUrl);
        ArgumentNullException.ThrowIfNull(fields);

        if (!checkoutUrl.IsAbsoluteUri
            || !string.Equals(checkoutUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("SePay checkout URL must be an absolute HTTPS URI.", nameof(checkoutUrl));
        }

        if (fields.Count == 0)
        {
            throw new ArgumentException("SePay checkout fields must not be empty.", nameof(fields));
        }

        var encodedAction = WebUtility.HtmlEncode(checkoutUrl.AbsoluteUri);
        var inputs = new StringBuilder();
        foreach (var (key, value) in fields)
        {
            var encodedKey = WebUtility.HtmlEncode(key);
            var encodedValue = WebUtility.HtmlEncode(value ?? string.Empty);
            inputs.Append("        <input type=\"hidden\" name=\"")
                  .Append(encodedKey)
                  .Append("\" value=\"")
                  .Append(encodedValue)
                  .AppendLine("\" />");
        }

        return $$"""
            <!DOCTYPE html>
            <html lang="vi">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <title>Thanh toán đặt cọc</title>
                <style>
                    * { box-sizing: border-box; }
                    body {
                        margin: 0;
                        min-height: 100vh;
                        display: flex;
                        align-items: center;
                        justify-content: center;
                        padding: 24px;
                        font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
                        background: #F4F7FB;
                        color: #0B1526;
                    }
                    .card {
                        max-width: 420px;
                        width: 100%;
                        background: #FFFFFF;
                        border: 1px solid #E2E8F0;
                        border-radius: 20px;
                        padding: 28px 24px;
                        text-align: center;
                        box-shadow: 0 12px 32px rgba(11, 21, 38, 0.08);
                    }
                    .title {
                        margin: 0 0 10px;
                        font-size: 17px;
                        font-weight: 600;
                    }
                    .subtitle {
                        margin: 0 0 20px;
                        font-size: 13.5px;
                        line-height: 1.45;
                        color: #526077;
                    }
                    .submit-btn {
                        appearance: none;
                        border: 0;
                        border-radius: 12px;
                        background: #1A56DB;
                        color: #FFFFFF;
                        font-size: 14px;
                        font-weight: 600;
                        padding: 12px 20px;
                        width: 100%;
                        cursor: pointer;
                    }
                </style>
            </head>
            <body>
                <div class="card">
                    <p class="title">Đang chuyển đến cổng thanh toán…</p>
                    <p class="subtitle">Vui lòng đợi trong giây lát. Nếu trang không tự động chuyển, hãy bấm nút bên dưới.</p>
                    <form id="sepay-checkout-form" method="POST" action="{{encodedAction}}">
            {{inputs}}            <button type="submit" class="submit-btn">Tiếp tục thanh toán</button>
                    </form>
                </div>
                <script>document.getElementById('sepay-checkout-form').submit();</script>
            </body>
            </html>
            """;
    }
}
