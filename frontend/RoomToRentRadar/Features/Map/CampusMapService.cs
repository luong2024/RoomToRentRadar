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

        private const string LeafletCss = "https://cdn.jsdelivr.net/npm/leaflet@1.9.4/dist/leaflet.css";
        private const string BackupLeafletCss = "https://unpkg.com/leaflet@1.9.4/dist/leaflet.css";
        private const string LeafletJs = "https://cdn.jsdelivr.net/npm/leaflet@1.9.4/dist/leaflet.js";
        private const string BackupLeafletJs = "https://unpkg.com/leaflet@1.9.4/dist/leaflet.js";
        private const string LeafletCssIntegrity = "sha256-p4NxAoJBhIIN+hmNHrzRCf9tD/miZyoHS5obTRR9BMY=";
        private const string LeafletJsIntegrity = "sha256-20nQCchB9co0qIjJZRGuk2/Z9VM+kNiyxNV1lvTlZBo=";

        // UnicodeRanges.All keeps Vietnamese letters readable; markup characters (< > & ' ") are still encoded.
        private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);
        private static readonly JavaScriptEncoder Js = JavaScriptEncoder.Create(UnicodeRanges.All);
        private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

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
            var mappableRooms = rooms.Where(IsMappable).ToArray();
            var pinsJs = BuildPinsJavaScript(mappableRooms);
            var fallbackList = BuildFallbackList(mappableRooms);

            return $$"""
<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8"/>
  <meta name="viewport" content="width=device-width, initial-scale=1.0, user-scalable=no"/>
  <title>Bản đồ phòng trọ ICTU</title>
  <link rel="stylesheet" href="{{LeafletCss}}" integrity="{{LeafletCssIntegrity}}" crossorigin="anonymous"
        onerror="this.onerror=null;this.href='{{BackupLeafletCss}}';"/>
  <style>
    * { margin:0; padding:0; box-sizing:border-box; }
    html, body, #map { width:100%; height:100%; }
    body { background:#eef5f7; color:#173950; font:14px system-ui,sans-serif; }
    [hidden] { display:none !important; }
    #map { background:#e9f1f0; }
    #map-status {
      position:fixed; z-index:1001; top:12px; left:50px; right:12px; width:fit-content; max-width:calc(100% - 62px);
      padding:9px 12px; background:#fff; border:1px solid #b3c9cc; border-radius:10px;
    }
    #retry-map { margin-top:6px; color:#fff; background:#993300; border:0; border-radius:8px; padding:6px 10px; cursor:pointer; }
    #room-fallback { position:fixed; inset:115px 12px 12px; overflow:auto; padding:12px; background:#fff; border-radius:10px; }
    #room-fallback a { display:block; padding:9px 0; color:#173950; }
    .room-pin::after {
      content:attr(data-rent); position:absolute; bottom:0; left:50%; transform:translateX(-50%);
      padding:4px 8px; border:1px solid #a9c4d7; border-radius:20px; background:#fff;
      color:#173950; font:700 13px/18px system-ui,sans-serif; white-space:nowrap;
      box-shadow:0 2px 6px #17395038;
    }
    .room-pin-selected::after { background:#993300; color:#fff; border-color:#993300; }
  </style>
</head>
<body>
  <div id="map"></div>
  <section id="map-status">
    <p id="map-message" role="status">Đang tải bản đồ…</p>
    <button id="retry-map" type="button" hidden>Thử tải lại</button>
  </section>
  <section id="room-fallback" aria-label="Phòng trọ trong bản đồ" hidden>{{fallbackList}}</section>
  <script id="leaflet-primary" src="{{LeafletJs}}" integrity="{{LeafletJsIntegrity}}" crossorigin="anonymous" async></script>
  <script>
    var map;
    var tiles;
    var loadingLeaflet = false;
    var mapStatus = document.getElementById('map-status');
    var mapMessage = document.getElementById('map-message');
    var retryMap = document.getElementById('retry-map');
    var fallbackRooms = document.getElementById('room-fallback');

    function showMapStatus(message, canRetry) {
      mapMessage.textContent = message;
      mapStatus.hidden = !message;
      retryMap.hidden = !canRetry;
    }

    function showRoomFallback() {
      showMapStatus('Chưa tải được bản đồ. Bạn vẫn có thể chọn phòng trong danh sách bên dưới.', true);
      fallbackRooms.hidden = false;
    }

    function startMap() {
      if (map || loadingLeaflet) return;
      if (typeof L !== 'undefined') {
        initializeMap();
        return;
      }

      loadingLeaflet = true;
      showMapStatus('Đang tải bản đồ…', false);
      var script = document.createElement('script');
      script.src = '{{BackupLeafletJs}}';
      script.integrity = '{{LeafletJsIntegrity}}';
      script.crossOrigin = 'anonymous';
      var timeout = setTimeout(fail, 7000);
      function fail() {
        clearTimeout(timeout);
        script.remove();
        loadingLeaflet = false;
        if (typeof L === 'undefined') showRoomFallback();
        else initializeMap();
      }
      script.onerror = fail;
      script.onload = function() {
        clearTimeout(timeout);
        loadingLeaflet = false;
        if (typeof L === 'undefined') showRoomFallback();
        else initializeMap();
      };
      document.head.append(script);
    }

    retryMap.addEventListener('click', function() {
      if (tiles) {
        showMapStatus('Đang tải nền bản đồ…', false);
        tiles.redraw();
      } else {
        startMap();
      }
    });

    function initializeMap() {
      if (map) return;
      fallbackRooms.hidden = true;
      showMapStatus('', false);
      map = L.map('map').setView([{{lat}}, {{lng}}], {{DefaultZoom}});

      var ictuIcon = L.divIcon({
        html: '<div style="font-size:28px;line-height:1;">🏫</div>',
        className: '',
        iconAnchor: [14, 28],
        popupAnchor: [0, -30]
      });
      L.marker([{{lat}}, {{lng}}], { icon: ictuIcon })
        .addTo(map)
        .bindPopup('<b>{{campusName}}</b>');

      // iconSize must be given: without it Leaflet squeezes a divIcon into a 12x12 box.
      var roomIcon = L.divIcon({
        className: 'room-pin',
        iconSize: [24, 24],
        iconAnchor: [12, 24]
      });

      var roomIconSelected = L.divIcon({
        className: 'room-pin room-pin-selected',
        iconSize: [24, 24],
        iconAnchor: [12, 24]
      });

      var roomMarkers = {};
      var selectedRoomId = null;

      function labelRoomPin(marker) {
        var element = marker.getElement();
        if (!element) return;
        element.dataset.rent = marker.options.rentLabel;
        element.setAttribute('aria-label', marker.options.title + ' · ' + marker.options.rentLabel);
      }

      function rtrClearHighlight() {
        if (selectedRoomId !== null && roomMarkers[selectedRoomId]) {
          var marker = roomMarkers[selectedRoomId].setIcon(roomIcon).setZIndexOffset(0);
          labelRoomPin(marker);
        }
        selectedRoomId = null;
      }

      function rtrSelectPin(roomId) {
        rtrClearHighlight();
        var marker = roomMarkers[roomId];
        if (marker) {
          marker.setIcon(roomIconSelected).setZIndexOffset(1000);
          labelRoomPin(marker);
          selectedRoomId = roomId;
        }
      }

{{pinsJs}}

      var tileFailed = false;
      tiles = L.tileLayer('https://tile.openstreetmap.de/{z}/{x}/{y}.png', {
        attribution: '© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors · <a href="https://openstreetmap.de/germanstyle/">OSM Deutschland</a>',
        maxNativeZoom: 18,
        maxZoom: 19
      });
      tiles.on('loading', function() { tileFailed = false; });
      tiles.on('tileerror', function(event) {
        tileFailed = true;
        event.tile.style.visibility = 'hidden';
        showMapStatus('Một phần nền bản đồ chưa tải được. Bạn vẫn có thể chọn ghim phòng.', true);
      });
      tiles.on('load', function() {
        if (!tileFailed) showMapStatus('', false);
      });
      tiles.addTo(map);
      window.rtrClearHighlight = rtrClearHighlight;
    }

    if (typeof L !== 'undefined') startMap();
    else {
      var primary = document.getElementById('leaflet-primary');
      var primaryTimeout = setTimeout(startMap, 4500);
      function finishPrimary() {
        clearTimeout(primaryTimeout);
        startMap();
      }
      primary.addEventListener('load', finishPrimary);
      primary.addEventListener('error', finishPrimary);
    }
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

                var lat = r.Latitude.ToString(CultureInfo.InvariantCulture);
                var lng = r.Longitude.ToString(CultureInfo.InvariantCulture);
                var id = r.Id.ToString(CultureInfo.InvariantCulture);
                var title = JsString(r.Title);
                var rent = JsString(FormatPinRent(r.MonthlyRent));
                var scheme = PinScheme + id;

                sb.AppendLine($$"""
    (function() {
      var marker = L.marker([{{lat}}, {{lng}}], {
        icon: roomIcon, title: '{{title}}', rentLabel: '{{rent}}'
      });
      roomMarkers[{{id}}] = marker;
      marker.on('add', function() { labelRoomPin(marker); });
      marker.addTo(map);
      marker.on('click', function() {
        rtrSelectPin({{id}});
        window.location.href = '{{scheme}}';
      });
    })();
""");
            }

            return sb.ToString();
        }

        private static bool IsMappable(RoomListing room) =>
            room.Id > 0 && (room.Latitude != 0 || room.Longitude != 0) &&
            double.IsFinite(room.Latitude) && Math.Abs(room.Latitude) <= 90 &&
            double.IsFinite(room.Longitude) && Math.Abs(room.Longitude) <= 180;

        private static string BuildFallbackList(IReadOnlyList<RoomListing> rooms)
        {
            if (rooms.Count == 0) return "<p>Chưa có phòng trên bản đồ.</p>";

            var list = new StringBuilder();
            foreach (var room in rooms)
            {
                var id = room.Id.ToString(CultureInfo.InvariantCulture);
                list.Append("<a href=\"").Append(PinScheme).Append(id).Append("\">")
                    .Append(Html.Encode(room.Title ?? string.Empty)).Append(" · ")
                    .Append(Html.Encode(FormatPinRent(room.MonthlyRent))).Append("</a>");
            }
            return list.ToString();
        }

        private static string FormatPinRent(decimal rent)
        {
            if (rent >= 1_000_000) return (rent / 1_000_000).ToString("0.##", Vietnamese) + "tr";
            if (rent >= 1_000) return (rent / 1_000).ToString("0.##", Vietnamese) + "k";
            return rent.ToString("N0", Vietnamese) + " đ";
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
