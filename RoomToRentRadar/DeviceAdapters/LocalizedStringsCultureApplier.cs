using System.Globalization;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>Applies the normalized app language code to <see cref="LocalizedStrings"/> (US15).</summary>
public sealed class LocalizedStringsCultureApplier : ICultureApplier
{
    public void Apply(string languageCode) =>
        LocalizedStrings.Instance.SetCulture(new CultureInfo(LanguageCodes.ToCultureName(languageCode)));
}
