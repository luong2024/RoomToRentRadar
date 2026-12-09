using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Map
{
    /// <summary>
    /// T06.1 (Lâm Minh Hiếu — US06):
    /// Builds the Leaflet.js + OpenStreetMap HTML document injected into the MAUI WebView.
    ///
    /// Lives in the frontend (Features/Map) because only the app's WebView uses it; the backend never does.
    /// It has no MAUI dependency, so RoomToRentRadarUnitTests compiles this file through a linked
    /// &lt;Compile Include&gt; and unit-tests it directly.
    ///
    /// Strategy:
    ///   • Center: Constants.IctuLatitude / Constants.IctuLongitude (cổng chính ICTU).
    ///   • One campus marker for ICTU.
    ///   • One house marker per RoomListing (rooms with Lat=0 &amp; Lng=0 are skipped).
    ///   • Clicking a room pin triggers the custom scheme rtr://pin?roomId=X
    ///     so T06.2 (RoomMapPageModel) can intercept WebView.Navigating and show MapPinPreviewCard.
    ///   • Text typed by landlords (title, address) is HTML-encoded, then JavaScript-encoded, so it can
    ///     neither break the script block nor inject HTML/script into the pin popup.
    /// </summary>
    public sealed class CampusMapService
    {
        public const int DefaultZoom = 16;
        public const string PinScheme = "rtr://pin?roomId=";

        private const string LeafletCss = "https://unpkg.com/leaflet@1.9.4/dist/leaflet.css";
        private const string LeafletJs = "https://unpkg.com/leaflet@1.9.4/dist/leaflet.js";

        // UnicodeRanges.All keeps Vietnamese letters readable; markup characters (< > & ' ") are still encoded.
        private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);
        private static readonly JavaScriptEncoder Js = JavaScriptEncoder.Create(UnicodeRanges.All);

        /// <summary>
        /// JavaScript snippet that resets the Leaflet camera back to ICTU campus center (US06 AC4).
        /// </summary>
        public static string BuildCenterMapScript()
        {
            var lat = Constants.IctuLatitude.ToString(CultureInfo.InvariantCulture);
            var lng = Constants.IctuLongitude.ToString(CultureInfo.InvariantCulture);
            return $"if (typeof map !== 'undefined') {{ map.setView([{lat}, {lng}], {DefaultZoom}, {{ animate: true }}); }}";
        }

        /// <summary>
        /// Generates a self-contained HTML page that hosts a Leaflet/OSM map
        /// centred on the ICTU campus gate with one marker per verified room.
        /// </summary>
        public string BuildMapHtml(IReadOnlyList<RoomListing> rooms)
        {
            var lat = Constants.IctuLatitude.ToString(CultureInfo.InvariantCulture);
            var lng = Constants.IctuLongitude.ToString(CultureInfo.InvariantCulture);
            var campusName = HtmlInJsString(Constants.IctuCampusName);
            var pinsJs = BuildPinsJavaScript(rooms);

            return $$"""
<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8"/>
  <meta name="viewport" content="width=device-width, initial-scale=1.0, user-scalable=no"/>
  <title>Bản đồ phòng trọ ICTU</title>
  <link rel="stylesheet" href="{{LeafletCss}}" crossorigin=""/>
  <style>
    * { margin:0; padding:0; box-sizing:border-box; }
    html, body, #map { width:100%; height:100%; }
  </style>
</head>
<body>
  <div id="map"></div>
  <script src="{{LeafletJs}}" crossorigin=""></script>
  <script>
    var map = L.map('map').setView([{{lat}}, {{lng}}], {{DefaultZoom}});

    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      attribution: '© OpenStreetMap contributors',
      maxZoom: 19
    }).addTo(map);

    var ictuIcon = L.divIcon({
      html: '<div style="font-size:28px;line-height:1;">🏫</div>',
      className: '',
      iconAnchor: [14, 28],
      popupAnchor: [0, -30]
    });
    L.marker([{{lat}}, {{lng}}], { icon: ictuIcon })
      .addTo(map)
      .bindPopup('<b>{{campusName}}</b>')
      .openPopup();

    var roomIcon = L.divIcon({
      html: '<div style="font-size:22px;line-height:1;">🏠</div>',
      className: '',
      iconAnchor: [11, 22],
      popupAnchor: [0, -24]
    });

{{pinsJs}}
  </script>
</body>
</html>
""";
        }

        private static string BuildPinsJavaScript(IReadOnlyList<RoomListing> rooms)
        {
            if (rooms.Count == 0)
                return "    // No rooms to display";

            var sb = new StringBuilder();
            foreach (var r in rooms)
            {
                if (r.Latitude == 0 && r.Longitude == 0)
                    continue;

                var lat = r.Latitude.ToString(CultureInfo.InvariantCulture);
                var lng = r.Longitude.ToString(CultureInfo.InvariantCulture);
                var title = HtmlInJsString(r.Title);
                var address = HtmlInJsString(r.Address);
                var rent = r.MonthlyRent.ToString("N0", CultureInfo.InvariantCulture);
                var dist = r.DistanceToCampusKm.ToString("F1", CultureInfo.InvariantCulture);
                var scheme = PinScheme + r.Id;

                sb.AppendLine($$"""
    (function() {
      var marker = L.marker([{{lat}}, {{lng}}], { icon: roomIcon }).addTo(map);
      marker.bindPopup(
        '<b>{{title}}</b><br/>' +
        '📍 {{address}}<br/>' +
        '💰 {{rent}} đ/tháng &nbsp;|&nbsp; 🏫 {{dist}} km<br/>' +
        '<a href="{{scheme}}" style="color:#1565C0;font-weight:bold;">📋 Xem chi tiết</a>'
      );
      marker.on('click', function() {
        window.location.href = '{{scheme}}';
      });
    })();
""");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Text placed inside a single-quoted JS string whose value is then rendered as HTML by Leaflet:
        /// HTML-encode first (so "&lt;img onerror&gt;" shows as text), then JS-encode (so quotes, line breaks
        /// and "&lt;/script&gt;" cannot end the string or the script block).
        /// </summary>
        internal static string HtmlInJsString(string? value) =>
            Js.Encode(Html.Encode(value ?? string.Empty));
    }
}
