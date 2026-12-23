using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace RoomToRentRadar.Views.Deposits;

public sealed class DepositQrView : GraphicsView, IDrawable
{
    public static readonly BindableProperty PayloadProperty = BindableProperty.Create(
        nameof(Payload), typeof(string), typeof(DepositQrView),
        propertyChanged: (view, _, value) => ((DepositQrView)view).SetPayload((string?)value));

    private BitMatrix? _modules;

    public DepositQrView()
    {
        Drawable = this;
        IsVisible = false;
        InputTransparent = true;
    }

    public string? Payload
    {
        get => (string?)GetValue(PayloadProperty);
        set => SetValue(PayloadProperty, value);
    }

    private void SetPayload(string? payload)
    {
        _modules = null;
        if (!string.IsNullOrWhiteSpace(payload))
        {
            try
            {
                _modules = new QRCodeWriter().encode(payload, BarcodeFormat.QR_CODE, 0, 0);
            }
            catch (WriterException)
            {
                // Keep the browser payment option available if the provider payload cannot be encoded.
            }
        }

        IsVisible = _modules is not null;
        Invalidate();
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (_modules is not { } modules)
        {
            return;
        }

        var scale = MathF.Floor(MathF.Min(dirtyRect.Width, dirtyRect.Height) / modules.Width);
        if (scale < 1)
        {
            return;
        }

        var size = scale * modules.Width;
        var left = MathF.Floor((dirtyRect.Width - size) / 2);
        var top = MathF.Floor((dirtyRect.Height - size) / 2);
        canvas.FillColor = Colors.White;
        canvas.FillRectangle(0, 0, dirtyRect.Width, dirtyRect.Height);
        canvas.FillColor = Colors.Black;
        for (var row = 0; row < modules.Height; row++)
        {
            for (var column = 0; column < modules.Width; column++)
            {
                if (modules[column, row])
                {
                    canvas.FillRectangle(left + column * scale, top + row * scale, scale, scale);
                }
            }
        }
    }
}
