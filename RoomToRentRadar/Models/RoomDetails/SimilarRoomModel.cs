using System.ComponentModel;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.Models.RoomDetails;

public class SimilarRoomModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public SimilarRoomModel()
    {
        var weakModel = new WeakReference<SimilarRoomModel>(this);
        PropertyChangedEventHandler? handler = null;
        handler = (_, args) =>
        {
            if (weakModel.TryGetTarget(out var model))
            {
                if (args.PropertyName == nameof(LocalizationResourceManager.CurrentCulture))
                    model.PropertyChanged?.Invoke(model, new PropertyChangedEventArgs(nameof(FormattedPrice)));
            }
            else
            {
                LocalizationResourceManager.Instance.PropertyChanged -= handler;
            }
        };
        LocalizationResourceManager.Instance.PropertyChanged += handler;
    }
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public double AreaSquareMeters { get; set; }
    public string? ThumbnailUrl { get; set; }
    public string Address { get; set; } = string.Empty;
    public string RoomType { get; set; } = "Private room";
    public bool IsVerified { get; set; } = true;

    public string FormattedPrice => string.Format(LocalizationResourceManager.Instance["Room_PriceFormat"], Price);
    public string FormattedArea => $"{AreaSquareMeters:0.#} m²";
}
