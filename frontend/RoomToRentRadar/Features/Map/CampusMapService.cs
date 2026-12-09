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
    ///   • T06.2 (US06 AC2): tapping a room pin highlights it (bigger icon on top of the others) and triggers
    ///     the custom scheme rtr://pin?roomId=X, which RoomMapPage intercepts in WebView.Navigating to show
    ///     MapPinPreviewCard. Rooms have no Leaflet popup: the MAUI preview card replaces it.
    ///     <see cref="BuildClearHighlightScript"/> removes the highlight when the card is closed.
    ///   • Text typed by landlords never reaches the page as markup: the room title is JavaScript-encoded
    ///     (it is only set as the pin's tooltip text), the campus popup is HTML-encoded then JavaScript-encoded.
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
        /// JavaScript snippet that puts the highlighted room pin back to normal (US06 AC2),
        /// called when the preview card is closed.
        /// </summary>
        public static string BuildClearHighlightScript() =>
            "if (typeof rtrClearHighlight === 'function') { rtrClearHighlight(); }";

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

    // iconSize must be given: without it Leaflet squeezes a divIcon into a 12x12 box.
    var roomIcon = L.divIcon({
      html: '<div style="width:24px;height:24px;display:flex;align-items:center;justify-content:center;font-size:22px;line-height:1;">🏠</div>',
      className: '',
      iconSize: [24, 24],
      iconAnchor: [12, 24]
    });

    // US06 AC2: the tapped pin is drawn bigger, ringed and above the other pins.
    var roomIconSelected = L.divIcon({
      html: '<div style="box-sizing:border-box;width:46px;height:46px;display:flex;align-items:center;justify-content:center;font-size:26px;line-height:1;border:3px solid #1565C0;border-radius:50%;background:#FFF59D;box-shadow:0 2px 6px rgba(0,0,0,.35);">🏠</div>',
      className: '',
      iconSize: [46, 46],
      iconAnchor: [23, 46]
    });

    var roomMarkers = {};
    var selectedRoomId = null;

    function rtrClearHighlight() {
      if (selectedRoomId !== null && roomMarkers[selectedRoomId]) {
        roomMarkers[selectedRoomId].setIcon(roomIcon).setZIndexOffset(0);
      }
      selectedRoomId = null;
    }

    function rtrSelectPin(roomId) {
      rtrClearHighlight();
      var marker = roomMarkers[roomId];
      if (marker) {
        marker.setIcon(roomIconSelected).setZIndexOffset(1000);
        selectedRoomId = roomId;
      }
    }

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
                var id = r.Id.ToString(CultureInfo.InvariantCulture);
                var title = JsString(r.Title);
                var scheme = PinScheme + id;

                sb.AppendLine($$"""
    (function() {
      var marker = L.marker([{{lat}}, {{lng}}], { icon: roomIcon, title: '{{title}}' }).addTo(map);
      roomMarkers[{{id}}] = marker;
      marker.on('click', function() {
        rtrSelectPin({{id}});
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

        /// <summary>
        /// Text placed inside a single-quoted JS string that is used as plain text only (Leaflet sets the
        /// marker title as a DOM attribute, never as HTML): JS-encode only, so it shows exactly as typed.
        /// Markup characters are still escaped, so the value cannot end the string or the script block.
        /// </summary>
        internal static string JsString(string? value) =>
            Js.Encode(value ?? string.Empty);
    }
}
