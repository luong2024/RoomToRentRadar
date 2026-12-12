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
    ///   • One house marker with its monthly rent per RoomListing (rooms with Lat=0 &amp; Lng=0 are skipped).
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

        internal const string LeafletCss = "https://cdn.jsdelivr.net/npm/leaflet@1.9.4/dist/leaflet.css";
        internal const string BackupLeafletCss = "https://unpkg.com/leaflet@1.9.4/dist/leaflet.css";
        internal const string LeafletCssIntegrity = "sha256-p4NxAoJBhIIN+hmNHrzRCf9tD/miZyoHS5obTRR9BMY=";
        internal const string LeafletJs = "https://cdn.jsdelivr.net/npm/leaflet@1.9.4/dist/leaflet.js";
        private const string BackupLeafletJs = "https://unpkg.com/leaflet@1.9.4/dist/leaflet.js";
        internal const string LeafletJsIntegrity = "sha256-20nQCchB9co0qIjJZRGuk2/Z9VM+kNiyxNV1lvTlZBo=";
        internal const string TileUrl = "https://tile.openstreetmap.de/{z}/{x}/{y}.png";
        internal const string TileAttribution = """© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors · <a href="https://openstreetmap.de/germanstyle/">OSM Deutschland</a>""";
        private const string ClusterAssets = "https://cdn.jsdelivr.net/npm/leaflet.markercluster@1.5.3/dist";
        private const string BackupClusterScript = "https://unpkg.com/leaflet.markercluster@1.5.3/dist/leaflet.markercluster.js";
        private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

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

        public static string BuildNearbySearchScript(double latitude, double longitude) =>
            string.Create(CultureInfo.InvariantCulture,
                $"if (typeof rtrSearchNearby === 'function') {{ rtrSearchNearby({latitude}, {longitude}); }} else {{ window.rtrPendingNearby = [{latitude}, {longitude}]; }}");

        public static string BuildDirectionsScript(int roomId) =>
            string.Create(CultureInfo.InvariantCulture,
                $"if (typeof rtrDirectionsFromRoom === 'function') {{ rtrDirectionsFromRoom({roomId}); }}");

        public static string BuildLocationStatusScript(string message) =>
            $"if (typeof rtrSetLocationStatus === 'function') {{ rtrSetLocationStatus('{JsString(message)}'); }}";

        public static string BuildRatingUpdateScript(int roomId, double average, int count) =>
            string.Create(CultureInfo.InvariantCulture,
                $"if (typeof rtrUpdateRating === 'function') {{ rtrUpdateRating({roomId}, {average}, {count}); }}");

        public static string FormatRating(double average, int count) =>
            string.Create(Vietnamese, $"★ {average:0.0} ({count})");

        /// <summary>
        /// Generates a self-contained HTML page that hosts a Leaflet/OSM map
        /// centred on the ICTU campus gate with one marker per verified room.
        /// </summary>
        public string BuildMapHtml(
            IReadOnlyList<RoomListing> rooms,
            IReadOnlyDictionary<int, (double Average, int Count)>? ratings = null,
            string directionsScript = "",
            IReadOnlyDictionary<int, string[]>? labels = null,
            string nearbyPlacesScript = "",
            string areaSearchScript = "",
            string vietnamSearchScript = "",
            bool showCampusMarker = true)
        {
            var lat = Constants.IctuLatitude.ToString(CultureInfo.InvariantCulture);
            var lng = Constants.IctuLongitude.ToString(CultureInfo.InvariantCulture);
            var mappableRooms = rooms.Where(IsMappable).ToArray();
            var pinsJs = BuildPinsJavaScript(mappableRooms, ratings, labels);
            var fallbackRooms = BuildFallbackRooms(mappableRooms);
            var campusPin = showCampusMarker ? $$"""
    var ictuIcon = L.divIcon({
      html: '<div style="font-size:28px;line-height:1;">🏫</div>',
      className: '',
      iconAnchor: [14, 28],
      popupAnchor: [0, -30]
    });
    L.marker([{{lat}}, {{lng}}], { icon: ictuIcon })
      .addTo(map)
      .bindPopup('<b>{{HtmlInJsString(Constants.IctuCampusName)}}</b>');
""" : string.Empty;

            return $$"""
<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8"/>
  <meta name="viewport" content="width=device-width, initial-scale=1.0, user-scalable=no"/>
  <title>Bản đồ phòng trọ</title>
  <link rel="stylesheet" href="{{LeafletCss}}" integrity="{{LeafletCssIntegrity}}" crossorigin="anonymous"
        onerror="this.onerror=null;this.href='{{BackupLeafletCss}}';"/>
  <style>
    * { margin:0; padding:0; box-sizing:border-box; }
    html, body { width:100%; height:100%; }
    body { display:flex; flex-direction:column; font:14px system-ui,sans-serif; background:#f3fbf7; color:#173950; }
    [hidden] { display:none !important; }
    #map-content { position:relative; display:grid; grid-template-columns:minmax(0,1fr); flex:1; min-height:0; }
    #map { min-width:0; min-height:0; grid-area:1 / 1; background:#e6f5ed; }
    #map-status { position:absolute; z-index:1002; left:12px; bottom:18px; max-width:calc(100% - 24px); padding:8px 12px;
      border:1px solid #bfd9d2; border-radius:10px; background:#fff; display:flex; align-items:center; gap:8px; }
    #retry-map { border:1px solid #a3c8dc; border-radius:8px; padding:5px 8px; color:#154e78; background:#eff7ff; cursor:pointer; }
    #startup-rooms { position:absolute; inset:12px 12px 68px; z-index:1001; overflow:auto; padding:12px; background:#fff; border-radius:12px; }
    #startup-rooms a { color:#154e78; display:block; padding:8px 0; }
    .map-unavailable .map-quick-filters { display:none; }
    #map-content.has-list #map { visibility:hidden; }
    #map-content.has-list #map-status { display:none; }
    #room-list {
      z-index:1001; position:absolute; inset:0; overflow:auto;
      padding:52px max(12px,calc((100% - 760px) / 2)) 12px; background:#f4fbf8;
    }
    .room-result {
      display:grid; gap:7px; width:100%; margin-bottom:9px; padding:12px;
      text-align:left; border:1px solid #dce5ef; border-radius:12px;
      background:#fff; color:inherit; cursor:pointer; font:inherit;
    }
    .room-result:hover { border-color:#769dcb; }
    .room-result-heading, .room-result-footer { display:flex; align-items:center; justify-content:space-between; gap:8px; }
    .room-result-title { display:block; font-size:14px; line-height:1.35; overflow-wrap:anywhere; }
    .room-result-facts, .room-result-id, .empty-results { color:#53657a; font-size:12px; }
    .room-result-price { color:#993300; font-weight:750; }
    .room-result-rating { border-radius:20px; padding:3px 7px; background:#fff3d7; color:#6d4a06; font-size:12px; }
    .room-labels { display:flex; flex-wrap:wrap; gap:5px; }
    .room-label { border-radius:16px; padding:3px 7px; background:#fff1e8; color:#803006; font-size:11px; }
    .room-label-rented { background:#eee9e6; color:#65554c; }
    .empty-results { padding:16px 8px; }
    .explorer { position:relative; z-index:1010; background:linear-gradient(110deg,#f2f9ff,#fff 60%,#f0faf3); border-bottom:1px solid #d9e5e5; }
    .search-row { display:grid; grid-template-columns:auto minmax(0,660px) auto; justify-content:space-between; align-items:center; gap:10px; padding:6px 14px; }
    .filter-row { display:flex; gap:8px; align-items:center; padding:8px 12px; }
    .filter-row { padding-top:0; flex-wrap:wrap; }
    .map-search-tray { display:flex; background:#effaf4; }
    .visible-count { margin-inline-start:auto; color:#53657a; font-size:12px; }
    #room-query-form { display:flex; min-width:0; gap:6px; align-items:center; }
    .search-options { display:flex; gap:5px; }
    .map-identity, .map-actions { display:flex; gap:9px; align-items:center; }
    .map-identity { min-width:0; }
    .map-brand { font-size:16px; font-weight:780; letter-spacing:-.35px; white-space:nowrap; }
    .map-brand span { color:#176351; }
    .map-actions { justify-self:end; }
    .header-menu {
      position:absolute; top:calc(100% + 5px); right:12px; z-index:2; max-height:70vh; overflow:auto;
      display:grid; gap:4px; width:min(235px,calc(100% - 24px)); padding:6px;
      background:#fff; border:1px solid #d8e5e3; border-radius:14px; box-shadow:0 6px 16px #183b4416;
    }
    #area-menu { right:auto; left:clamp(12px,20vw,30%); }
    .map-panels { position:absolute; top:calc(100% + 5px); right:0; width:min(520px,100%); max-height:70vh; overflow:auto; pointer-events:none; }
    .map-panels > * { pointer-events:auto; box-shadow:0 3px 12px #17395020; }
    .map-panels > :last-child { margin-bottom:12px; }
    #vietnam-search { display:grid; gap:7px; }
    .vietnam-actions { display:flex; align-items:center; flex-wrap:wrap; gap:6px; }
    #vietnam-query { flex:1; min-width:145px; }
    .header-menu > button { text-align:left; }
    .header-menu > button:hover { background:#edf7f2; color:#175a4c; }
    .map-quick-filters { position:absolute; top:10px; right:12px; display:flex; gap:5px; z-index:1001; max-width:calc(100% - 52px); flex-wrap:wrap; justify-content:end; }
    .map-quick-filters button {
      padding:6px 10px; min-height:34px; border:1px solid #cbdad8; border-radius:20px;
      color:#173950; background:#fff; font:650 12px system-ui,sans-serif; cursor:pointer;
      box-shadow:0 2px 6px #183b4420;
    }
    .map-quick-filters button[aria-pressed="true"], .map-quick-filters button[aria-expanded="true"] { background:#173950; color:#fff; border-color:#173950; }
    #map.drawing-area { cursor:crosshair; }
    #map.drawing-area .leaflet-interactive { pointer-events:none !important; }
    .search-field { display:flex; flex:1; min-width:0; align-items:center; gap:8px; border:1px solid #cbd8e6; border-radius:24px; padding-inline:13px 6px; background:#f7fbfc; }
    .search-icon { position:relative; width:12px; height:12px; border:1.5px solid #526d79; border-radius:50%; flex:none; }
    .search-icon::after { content:""; position:absolute; width:5px; height:1.5px; background:#526d79; transform:rotate(45deg); right:-4px; bottom:-2px; }
    .search-field:focus-within { outline:2px solid #6e9bd2; outline-offset:1px; }
    .explorer .search-field input { flex:1; min-width:0; border:0; border-radius:0; outline:none; padding-inline:0; background:transparent; }
    .search-field input::-webkit-search-cancel-button { appearance:none; }
    .explorer .search-field button { border:0; padding:4px 8px; }
    .explorer button, .explorer select, .explorer input {
      min-height:34px; border:1px solid #cbd8e6; border-radius:9px; padding:4px 9px;
      color:inherit; background:#fff; font:inherit;
    }
    .explorer button { cursor:pointer; }
    .explorer button:disabled { cursor:default; opacity:.6; }
    .explorer .pill { border-radius:20px; padding-inline:11px; white-space:nowrap; }
    .search-row .pill { min-height:34px; }
    .explorer .primary-action, .explorer [aria-expanded="true"].pill {
      background:#993300; border-color:#993300; color:#fff; font-weight:650;
    }
    .explorer-panel {
      margin:0 12px 8px; padding:10px; background:#fcfffd;
      border:1px solid #d6e9df; border-radius:12px;
    }
    .explorer .header-menu > button { border:0; }
    .explorer-panel.area-drawing, .explorer-panel.area-active { border-color:#cb9b80; background:#fffaf6; }
    .explorer-fields { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:6px; margin:4px 0; }
    .explorer-fields label { display:grid; gap:3px; }
    .explorer-fields input, .explorer select { min-width:0; width:100%; }
    .explorer-actions { display:flex; gap:6px; flex-wrap:wrap; margin:6px 0; }
    .explorer-message { margin:4px 0; }
    .route-point { display:flex; align-items:end; gap:6px; margin:5px 0; }
    .route-point label { display:grid; flex:1; min-width:0; gap:3px; }
    .route-point button { flex:none; }
    #route-summary { color:#176247; }
    .marker-cluster {
      display:grid; place-items:center; border-radius:50%; background:#bfe4dfdd; color:#fff;
      font:700 13px system-ui,sans-serif;
    }
    .marker-cluster > div {
      display:grid; place-items:center; width:32px; height:32px; border-radius:50%; background:#176994;
    }
    .room-pin::after {
      content:attr(data-marker-text);
      position:absolute; bottom:0; left:50%; transform:translateX(-50%);
      padding:4px 8px; border:1px solid #b8cce3; border-radius:20px; background:#fff;
      color:#162e47; font:750 12px/18px system-ui,sans-serif;
      white-space:nowrap; box-shadow:0 2px 6px #172c4433;
    }
    .room-pin[data-tags]::before {
      content:attr(data-tags); position:absolute; bottom:27px; left:50%; transform:translateX(-50%);
      width:max-content; max-width:156px; padding:2px 6px; border-radius:8px; text-align:center;
      background:#e4f4e8; color:#1a5946; font:650 10px/1.3 system-ui,sans-serif;
    }
    .room-pin[data-unavailable]::after { background:#f1e8e3; border-color:#c9a99a; color:#654a3d; }
    .room-pin-selected::after, .room-pin-selected[data-unavailable]::after { background:#993300; border-color:#993300; color:#fff; }
    @media (min-width:740px) {

      .explorer-fields { grid-template-columns:repeat(4,minmax(0,1fr)); }
      .explorer-panel { max-width:750px; }
    }
    @media (max-width:420px) {
      .search-row, .filter-row { padding-inline:8px; gap:5px; }
      .visible-count { margin-inline-start:0; }
      .map-brand { font-size:14px; }
      .map-identity, .map-actions { gap:4px; }
      .search-row .pill { padding-inline:8px; }
    }
    @media (max-width:900px) {
      .search-row { grid-template-columns:minmax(0,1fr) auto; row-gap:7px; }
      #room-query-form { grid-row:2; grid-column:1 / -1; }
      #area-menu { left:8px; }
    }
    @media (max-width:485px) {
      #room-query-form { flex-wrap:wrap; }
      .search-field { flex-basis:calc(100% - 60px); }
      .search-options { width:100%; }
    }

    @media (max-width:375px) {
      #map-content.has-list #room-list { padding-top:86px; }
    }
    @media (max-width:350px) {
      .map-brand { display:none; }
    }
  </style>
</head>
<body>
  <section class="explorer" aria-label="Tìm phòng trên bản đồ">
    <div class="search-row">
      <div class="map-identity">
        <strong class="map-brand">RoomToRent<span>Radar</span></strong>
      </div>
      <form id="room-query-form" role="search">
        <div class="search-field">
          <span class="search-icon" aria-hidden="true"></span>
          <input type="search" id="room-query" aria-label="Tìm phòng theo địa chỉ, khu vực hoặc mã phòng"
                 placeholder="Địa chỉ hoặc mã phòng" autocomplete="off"/>
          <button type="button" id="clear-query" aria-label="Xóa từ khóa" hidden>✕</button>
        </div>
        <button type="submit" class="pill primary-action">Tìm</button>
        <div class="search-options">
          <button type="button" class="pill" id="toggle-filters" aria-controls="room-filter" aria-expanded="false">Bộ lọc</button>
          <button type="button" class="pill" id="toggle-area-menu" aria-controls="area-menu" aria-expanded="false">Khu vực ▾</button>
          <button type="button" class="pill" id="locate-user" aria-controls="search-tools">Vị trí của tôi</button>
        </div>
      </form>
      <div class="map-actions">
        <button type="button" class="pill primary-action" id="publish-room">Đăng phòng</button>
        <button type="button" class="pill" id="toggle-map-account" aria-controls="map-account-menu" aria-expanded="false">Tài khoản</button>
        <button type="button" class="pill" id="toggle-map-menu" aria-label="Thao tác bản đồ" aria-controls="map-actions-menu" aria-expanded="false">☰</button>
      </div>
    </div>
    <nav id="area-menu" class="header-menu" aria-label="Tìm theo khu vực" hidden>
      <button type="button" id="search-vietnam" aria-controls="vietnam-search">Tìm theo khu vực</button>
      <button type="button" id="start-draw-area" aria-controls="draw-area">Vẽ vùng tìm phòng</button>
      <button type="button" id="choose-university" aria-controls="place-search">Chọn trường đại học</button>
      <button type="button" id="choose-nearby-places" aria-controls="place-search">Gần địa điểm</button>
    </nav>
    <nav id="map-actions-menu" class="header-menu" aria-label="Thao tác bản đồ" hidden>
      <button type="button" id="toggle-search-tools" aria-controls="search-tools" aria-expanded="false">Công cụ tìm phòng</button>
      <button type="button" id="open-rental-guide">Cẩm nang thuê nhà</button>
      <button type="button" id="open-google-area">Mở Google Maps</button>
      <button type="button" id="manage-listings">Quản lý tin</button>
    </nav>
    <nav id="map-account-menu" class="header-menu" aria-label="Tài khoản" hidden>
      <button type="button" id="map-login">Đăng nhập</button>
      <button type="button" id="map-register">Đăng ký</button>
      <button type="button" id="map-report" hidden>Báo vấn đề về phòng</button>
      <button type="button" id="map-notifications" hidden>Thông báo thuê nhà</button>
    </nav>
    <div class="map-panels">
      <form id="vietnam-search" class="explorer-panel" hidden>
        <label for="vietnam-query">Khu vực tại Việt Nam</label>
        <div class="vietnam-actions">
          <input id="vietnam-query" type="search" minlength="2" maxlength="100" required placeholder="Tên tỉnh, thành phố, phường hoặc xã"/>
          <button type="submit" id="find-vietnam-place" class="primary-action">Tìm khu vực</button>
        </div>
        <div class="vietnam-actions" role="group" aria-label="Chọn nhanh khu vực">
          <button type="button" class="pill" id="region-hanoi">Hà Nội</button>
          <button type="button" class="pill" id="region-thai-nguyen">Thái Nguyên</button>
          <button type="button" class="pill" id="region-ho-chi-minh">Thành phố Hồ Chí Minh</button>
        </div>
        <select id="vietnam-results" aria-label="Chọn khu vực" hidden></select>
        <p id="vietnam-message" role="status" hidden></p>
        <div class="vietnam-actions">
          <button type="button" id="view-vietnam">Toàn Việt Nam</button>
          <button type="button" id="close-vietnam-search">Đóng</button>
        </div>
      </form>
    <section id="draw-area" class="explorer-panel area-drawing" aria-labelledby="draw-area-status" hidden>
      <p id="draw-area-status" role="status"></p>
      <div class="explorer-actions">
        <button type="button" id="apply-draw-area" class="primary-action" disabled>Áp dụng vùng</button>
        <button type="button" id="undo-draw-area" disabled>Lùi một điểm</button>
        <button type="button" id="cancel-draw-area">Hủy</button>
      </div>
    </section>
    <section id="active-drawn-area" class="explorer-panel area-active" hidden>
      <span id="draw-area-count" class="visible-count" role="status"></span>
      <button type="button" id="clear-draw-area" class="pill">Xóa vùng đã vẽ</button>
    </section>
    <div id="search-tools" class="filter-row explorer-panel map-search-tray" hidden>
      <button type="button" class="pill" id="toggle-directions" aria-controls="route-form" aria-expanded="false">Chỉ đường</button>
      <label>Bán kính
        <select id="search-radius">
          <option value="1">1 km</option><option value="2" selected>2 km</option>
          <option value="5">5 km</option><option value="10">10 km</option>
        </select>
      </label>
      <span class="visible-count" id="nearby-results" role="status"></span>
      <button type="button" id="close-search-tools" aria-label="Đóng công cụ tìm phòng">✕</button>
    </div>
    <p id="location-status" class="explorer-panel" role="status" hidden></p>
      <form id="room-filter" class="explorer-panel" hidden>
        <div class="explorer-fields">
          <label>Giá từ (triệu đ)<input name="minPrice" type="number" step="any" min="0"/></label>
          <label>Giá đến (triệu đ)<input name="maxPrice" type="number" step="any" min="0"/></label>
          <label>Diện tích từ (m²)<input name="minArea" type="number" step="any" min="0"/></label>
          <label>Diện tích đến (m²)<input name="maxArea" type="number" step="any" min="0"/></label>
          <label>Tiện ích <select name="amenity"><option value="">Tất cả</option></select></label>
          <label>Nhãn phòng
            <select name="listingLabel">
              <option value="">Tất cả</option>
              <option>Chung chủ</option>
              <option>Ở ghép</option>
              <option>Pass lại</option>
              <option>Qua trung gian</option>
              <option>Đã cho thuê</option>
              <option>Được nuôi thú cưng</option>
              <option>Tạm ngưng</option>
            </select>
          </label>
          <label>Đánh giá
            <select name="rating">
              <option value="">Tất cả</option>
              <option value="rated">Đã có đánh giá</option>
              <option value="4">Từ 4 sao</option>
            </select>
          </label>
        </div>
        <div class="explorer-actions">
          <button type="submit" class="primary-action">Áp dụng</button><button type="reset">Xóa bộ lọc</button>
        </div>
        <p class="explorer-message" id="filter-message" role="status" hidden></p>
      </form>
      <form id="place-search" class="explorer-panel" hidden>
        <p id="place-panel-heading" class="explorer-message"></p>
        <label id="place-category">Loại địa điểm
          <select name="category">
            <option value="university">Trường đại học</option>
            <option value="school">Trường học khác</option>
            <option value="hospital">Bệnh viện</option>
            <option value="company">Công ty</option>
            <option value="government">Ủy ban / cơ quan hành chính</option>
            <option value="market">Chợ</option>
            <option value="atm">ATM</option>
            <option value="bank">Ngân hàng</option>
            <option value="bus">Bến xe / điểm dừng xe buýt</option>
            <option value="pharmacy">Nhà thuốc</option>
            <option value="supermarket">Siêu thị</option>
          </select>
        </label>
        <label>Tên địa điểm <input name="placeName" maxlength="100" placeholder="Ví dụ Bệnh viện Trung ương" /></label>
        <div class="explorer-actions">
          <button type="submit" class="primary-action">Tìm địa điểm trong vùng</button>
          <button type="button" id="clear-place" hidden>Bỏ vùng tìm kiếm</button>
        </div>
        <select id="place-results" aria-label="Địa điểm để tìm phòng xung quanh" hidden></select>
        <p class="explorer-message" id="place-message" role="status" hidden></p>
      </form>
    <form id="route-form" class="explorer-panel" hidden>
      <div class="route-point">
        <label>Điểm đi <select id="route-origin">
          <option value="room">Phòng đang chọn</option><option value="user">Vị trí của tôi</option>
          <option value="place">Địa điểm đã chọn</option><option value="point">Điểm trên bản đồ</option>
        </select></label>
        <button type="button" id="pick-origin">Chọn trên bản đồ</button>
      </div>
      <div class="route-point">
        <label>Điểm đến <select id="route-destination">
          <option value="place">Địa điểm đã chọn</option><option value="room">Phòng đang chọn</option>
          <option value="user">Vị trí của tôi</option><option value="point">Điểm trên bản đồ</option>
        </select></label>
        <button type="button" id="pick-destination">Chọn trên bản đồ</button>
      </div>
      <div class="explorer-actions" role="group" aria-label="Chọn điểm đến">
        <button type="button" id="route-to-school">Trường học</button>
        <button type="button" id="route-to-work">Nơi làm việc</button>
      </div>
      <label>Phương tiện <select id="route-mode">
        <option value="driving">Ô tô</option><option value="bicycling">Xe đạp</option><option value="walking">Đi bộ</option>
      </select></label>
      <div class="explorer-actions">
        <button type="submit" class="primary-action">Tìm đường</button>
        <button type="button" id="measure-route">Đo đường thẳng</button>
        <button type="button" id="open-google-route">Mở tuyến trong Google Maps</button>
      </div>
      <select id="route-alternatives" aria-label="Các tuyến đường" hidden></select>
      <p id="route-summary" class="explorer-message" role="status" hidden></p>
    </form>
    </div>
  </section>
  <div id="map-content">
    <aside id="room-list" aria-label="Danh sách phòng trong vùng" hidden></aside>
    <div id="map"></div>
    <div id="map-status"><span id="map-message" role="status">Đang tải bản đồ…</span>
      <button type="button" id="retry-map" hidden>Thử tải lại</button></div>
    <aside id="startup-rooms" aria-label="Danh sách phòng" hidden>{{fallbackRooms}}</aside>
    <div class="map-quick-filters" role="group" aria-label="Hiển thị phòng">
      <button type="button" id="quick-all" aria-pressed="true">Tất cả</button>
      <button type="button" id="quick-reviews" aria-pressed="false">Có đánh giá</button>
      <button type="button" id="quick-available" aria-pressed="false">Phòng trống</button>
      <button type="button" id="toggle-room-list" aria-controls="room-list" aria-expanded="false">Danh sách</button>
    </div>
  </div>
  <script id="leaflet-primary" src="{{LeafletJs}}" integrity="{{LeafletJsIntegrity}}" crossorigin="anonymous" async></script>
  <script>
    var map;
    var tiles;
    var loadingLeaflet = false;
    var mapStatus = document.getElementById('map-status');
    var mapMessage = document.getElementById('map-message');
    var retryMap = document.getElementById('retry-map');
    var startupRooms = document.getElementById('startup-rooms');
    document.getElementById('publish-room').addEventListener('click', function() {
      var center = map ? map.getCenter().wrap() : { lat: {{lat}}, lng: {{lng}} };
      window.location.href = 'rtr://publish?latitude=' + center.lat.toFixed(6) +
        '&longitude=' + center.lng.toFixed(6);
    });

    function showMapStatus(message, canRetry) {
      mapMessage.textContent = message;
      mapStatus.hidden = !message;
      retryMap.hidden = !canRetry;
    }

    function useRoomList() {
      showMapStatus('Chưa tải được bản đồ. Bạn vẫn có thể mở phòng từ danh sách.', true);
      document.body.classList.add('map-unavailable');
      startupRooms.hidden = false;
    }

    function startMap() {
      if (map || loadingLeaflet) return;
      if (typeof L !== 'undefined') { initializeMap(); return; }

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
        if (typeof L === 'undefined') useRoomList();
        else initializeMap();
      }
      script.onerror = fail;
      script.onload = function() {
        clearTimeout(timeout);
        loadingLeaflet = false;
        if (typeof L === 'undefined') useRoomList();
        else initializeMap();
      };
      document.head.append(script);
    }

    retryMap.addEventListener('click', function() {
      if (tiles) {
        showMapStatus('Đang tải nền bản đồ…', false);
        tiles.redraw();
      } else startMap();
    });

    function initializeMap() {
    if (map) return;
    startupRooms.hidden = true;
    document.body.classList.remove('map-unavailable');
    showMapStatus('', false);
    map = L.map('map').setView([{{lat}}, {{lng}}], {{DefaultZoom}});
    var tileFailed = false;
    tiles = L.tileLayer('{{TileUrl}}', {
      attribution: '{{TileAttribution}}', maxNativeZoom: 18, maxZoom: 19
    });
    tiles.on('loading', function() { tileFailed = false; });
    tiles.on('tileerror', function(event) {
      tileFailed = true;
      event.tile.style.visibility = 'hidden';
      showMapStatus('Nền bản đồ chưa tải được. Bạn vẫn có thể chọn ghim phòng.', true);
    });
    tiles.on('load', function() { if (!tileFailed) showMapStatus('', false); });
    tiles.addTo(map);

{{campusPin}}

    // iconSize must be given: without it Leaflet squeezes a divIcon into a 12x12 box.
    var roomIcon = L.divIcon({
      className: 'room-pin',
      iconSize: [24, 24],
      iconAnchor: [12, 24]
    });

    // The selected price pill uses the active theme and stays above other rooms.
    var roomIconSelected = L.divIcon({
      className: 'room-pin room-pin-selected',
      iconSize: [24, 24],
      iconAnchor: [12, 24]
    });

    var roomMarkers = {};
    var rooms = [];
    var roomLayer = L.layerGroup().addTo(map);
    var selectedRoomId = null;
    var userMarker;
    var placeMarker;
    var searchCircle;
    var radiusKm = 2;
    var nearbyResults = document.getElementById('nearby-results');
    var roomList = document.getElementById('room-list');
    var filterForm = document.getElementById('room-filter');
    var filterMessage = document.getElementById('filter-message');
    var filterToggle = document.getElementById('toggle-filters');
    var queryInput = document.getElementById('room-query');
    var clearQuery = document.getElementById('clear-query');
    var queryTerms = [];
    var queriedId = null;
    var filters;
    var quickFilter = 'quick-all';
    var starScore = new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 1, maximumFractionDigits: 1 });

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
        if (typeof rtrRememberDirectionsRoom === 'function') rtrRememberDirectionsRoom(roomId);
      }
    }

    function matchesFilters(room) {
      return !filters || (
        (filters.minPrice === null || room.price >= filters.minPrice) &&
        (filters.maxPrice === null || room.price <= filters.maxPrice) &&
        (filters.minArea === null || room.area >= filters.minArea) &&
        (filters.maxArea === null || room.area <= filters.maxArea) &&
        (!filters.amenity || room.amenities.includes(filters.amenity)) &&
        (!filters.listingLabel || room.labels.includes(filters.listingLabel)) &&
        (!filters.rating || (room.reviewCount > 0 &&
          (filters.rating === 'rated' || room.ratingAverage >= Number(filters.rating)))));
    }

    function matchesSearch(room) {
      var match = queriedId === null
        ? queryTerms.every(function(term) { return room.searchText.includes(term); })
        : queriedId === room.id;
      return match && matchesFilters(room) &&
        (quickFilter !== 'quick-reviews' || room.reviewCount > 0) &&
        (quickFilter !== 'quick-available' || !room.unavailable) &&
        (typeof rtrAreaContains !== 'function' || rtrAreaContains(room.position)) && (!searchCircle ||
        map.distance(searchCircle.getLatLng(), room.position) <= searchCircle.getRadius());
    }

    function rtrUpdateResults() {
      var bounds = map.getBounds();
      var visible = [];
      var additions = [];
      var removals = [];
      rooms.forEach(function(room) {
        var matches = matchesSearch(room);
        var onMap = roomLayer.hasLayer(room.marker);
        if (matches) {
          if (!onMap) additions.push(room.marker);
          if (bounds.contains(room.position)) visible.push(room);
        } else if (onMap) {
          removals.push(room.marker);
        }
      });

      if (roomLayer.addLayers) {
        if (removals.length) roomLayer.removeLayers(removals);
        if (additions.length) roomLayer.addLayers(additions);
      } else {
        removals.forEach(function(marker) { roomLayer.removeLayer(marker); });
        additions.forEach(function(marker) { roomLayer.addLayer(marker); });
      }
      nearbyResults.textContent = visible.length + ' phòng trong vùng bản đồ' +
        (searchCircle ? ' · ' + radiusKm + ' km' : '');
      document.getElementById('draw-area-count').textContent = visible.length + ' phòng đang hiển thị trong vùng đã vẽ';
      if (!roomList.hidden) renderRoomList(visible);
    }

    function renderRoomList(visible) {
      var entries = document.createDocumentFragment();
      if (!visible.length) {
        var empty = document.createElement('p');
        empty.className = 'empty-results';
        empty.textContent = 'Không có phòng phù hợp trong vùng bản đồ.';
        entries.append(empty);
      }
      visible.forEach(function(room) {
        var button = document.createElement('button');
        button.type = 'button';
        button.className = 'room-result';
        var heading = document.createElement('span');
        heading.className = 'room-result-heading';
        var price = document.createElement('span');
        price.className = 'room-result-price';
        price.textContent = room.compactRent + '/tháng';
        price.setAttribute('aria-label', room.rent);
        var id = document.createElement('span');
        id.className = 'room-result-id';
        id.textContent = '#' + room.id;
        heading.append(price, id);
        var title = document.createElement('strong');
        title.className = 'room-result-title';
        title.textContent = room.marker.options.title;
        var footer = document.createElement('span');
        footer.className = 'room-result-footer';
        var facts = document.createElement('span');
        facts.className = 'room-result-facts';
        facts.textContent = [room.area.toLocaleString('vi-VN') + ' m²', room.ward].filter(Boolean).join(' · ');
        var rating = document.createElement('span');
        rating.className = room.reviewCount > 0 ? 'room-result-rating' : 'room-result-facts';
        rating.textContent = room.reviewCount > 0
          ? '★ ' + starScore.format(room.ratingAverage) + ' (' + room.reviewCount + ')'
          : 'Chưa có đánh giá';
        footer.append(facts, rating);
        button.append(heading, title, footer);
        if (room.labels.length) {
          var tags = document.createElement('span');
          tags.className = 'room-labels';
          room.labels.forEach(function(label) {
            var tag = document.createElement('span');
            tag.className = room.unavailable ? 'room-label room-label-rented' : 'room-label';
            tag.textContent = label;
            tags.append(tag);
          });
          button.append(tags);
        }
        button.addEventListener('click', function() { room.marker.fire('click'); });
        entries.append(button);
      });
      roomList.replaceChildren(entries);
    }

    function setMarkerLabel(room) {
      var element = room.marker.getElement();
      if (!element) return;
      element.dataset.rent = room.compactRent;
      var rating = 'Chưa có đánh giá';
      if (room.reviewCount > 0) {
        element.dataset.rating = '★ ' + starScore.format(room.ratingAverage);
        rating = element.dataset.rating + ' (' + room.reviewCount + ' lượt)';
      } else {
        delete element.dataset.rating;
      }
      var tagText = room.labels.join(' · ');
      if (tagText) element.dataset.tags = tagText;
      else delete element.dataset.tags;
      if (room.unavailable) element.dataset.unavailable = '';
      element.dataset.markerText = [element.dataset.rent, element.dataset.rating].filter(Boolean).join(' · ');
      element.setAttribute('aria-label', [room.marker.options.title, room.rent, rating, ...room.labels].join(', '));
    }

    function rtrUpdateRating(roomId, average, count) {
      var room = rooms.find(function(entry) { return entry.marker === roomMarkers[roomId]; });
      if (!room) return;
      room.ratingAverage = average;
      room.reviewCount = count;
      setMarkerLabel(room);
      rtrUpdateResults();
    }

    function rtrFocusSearch(center) {
      if (typeof rtrClearDrawnArea === 'function') rtrClearDrawnArea();
      var radius = radiusKm * 1000;
      if (!searchCircle) {
        searchCircle = L.circle(center, {
          radius: radius, color: '#1976D2', weight: 2, fillOpacity: 0.08, interactive: false
        }).addTo(map);
      } else {
        searchCircle.setLatLng(center).setRadius(radius);
      }
      map.closePopup();
      map.fitBounds(searchCircle.getBounds(), { padding: [20, 20], maxZoom: {{DefaultZoom}}, animate: false });
      rtrUpdateResults();
    }

    function rtrSetSearchRadius(value) {
      radiusKm = value;
      if (searchCircle) rtrFocusSearch(searchCircle.getLatLng());
    }

    function rtrSearchNearby(latitude, longitude, value) {
      var center = L.latLng(latitude, longitude);
      if (value) radiusKm = value;
      if (!userMarker) {
        userMarker = L.circleMarker(center, {
          radius: 8, color: '#fff', weight: 3, fillColor: '#1976D2', fillOpacity: 1
        }).addTo(map).bindTooltip('Vị trí của bạn');
      } else {
        userMarker.setLatLng(center);
      }
      clearPlace.hidden = false;
      rtrFocusSearch(center);
      if (typeof rtrDirectionsContextChanged === 'function') rtrDirectionsContextChanged();
    }

    function readOptionalNumber(name, multiplier) {
      var input = filterForm.elements.namedItem(name);
      return input.value === '' ? null : input.valueAsNumber * multiplier;
    }

    function normalizeQuery(value) {
      return value.toLowerCase().normalize('NFD').replace(/\p{M}/gu, '').replace(/đ/g, 'd').trim();
    }

    function clearRoomQuery() {
      queryInput.value = '';
      clearQuery.hidden = true;
      queryTerms = [];
      queriedId = null;
      rtrUpdateResults();
    }

    queryInput.addEventListener('input', function() {
      clearQuery.hidden = !queryInput.value;
      if (!queryInput.value) clearRoomQuery();
    });
    clearQuery.addEventListener('click', function() {
      clearRoomQuery();
      queryInput.focus();
    });
    document.getElementById('room-query-form').addEventListener('submit', function(event) {
      event.preventDefault();
      var query = normalizeQuery(queryInput.value);
      queriedId = /^#?\d+$/.test(query) ? Number(query.replace('#', '')) : null;
      queryTerms = query ? query.split(/\s+/) : [];
      showSearchPanel(null);
      var matches = query ? rooms.filter(matchesSearch) : [];
      if (matches.length) {
        map.fitBounds(L.latLngBounds(matches.map(function(room) { return room.position; })), {
          padding: [24, 24], maxZoom: {{DefaultZoom}}, animate: false
        });
      }
      rtrUpdateResults();
    });

    function setPanelState(toggle, panel, isOpen) {
      panel.hidden = !isOpen;
      toggle.setAttribute('aria-expanded', String(isOpen));
    }

    var quickButtons = ['quick-all', 'quick-reviews', 'quick-available'].map(function(id) {
      return document.getElementById(id);
    });
    quickButtons.forEach(function(button) {
      button.addEventListener('click', function() {
        quickFilter = button.id;
        quickButtons.forEach(function(option) {
          option.setAttribute('aria-pressed', String(option === button));
        });
        rtrUpdateResults();
      });
    });

    function updateFilterButton() {
      var count = filters ? Number(filters.minPrice !== null || filters.maxPrice !== null) +
        Number(filters.minArea !== null || filters.maxArea !== null) +
        Number(Boolean(filters.amenity)) + Number(Boolean(filters.listingLabel)) + Number(Boolean(filters.rating)) : 0;
      filterToggle.textContent = count ? 'Bộ lọc · ' + count : 'Bộ lọc';
    }

    filterForm.addEventListener('submit', function(event) {
      event.preventDefault();
      var next = {
        minPrice: readOptionalNumber('minPrice', 1000000),
        maxPrice: readOptionalNumber('maxPrice', 1000000),
        minArea: readOptionalNumber('minArea', 1),
        maxArea: readOptionalNumber('maxArea', 1),
        amenity: filterForm.elements.namedItem('amenity').value,
        listingLabel: filterForm.elements.namedItem('listingLabel').value,
        rating: filterForm.elements.namedItem('rating').value
      };
      if ((next.minPrice !== null && next.maxPrice !== null && next.minPrice > next.maxPrice) ||
          (next.minArea !== null && next.maxArea !== null && next.minArea > next.maxArea)) {
        filterMessage.textContent = 'Mức tối thiểu phải nhỏ hơn hoặc bằng mức tối đa.';
        filterMessage.hidden = false;
        return;
      }
      filterMessage.hidden = true;
      filters = next;
      updateFilterButton();
      setPanelState(filterToggle, filterForm, false);
      rtrUpdateResults();
    });

    filterForm.addEventListener('reset', function() {
      filters = null;
      filterMessage.hidden = true;
      updateFilterButton();
      rtrUpdateResults();
    });

    var toggleList = document.getElementById('toggle-room-list');
    function setRoomListMode(showList) {
      if (roomList.hidden !== showList) return;
      if (showList && typeof rtrCancelAreaDrawing === 'function') rtrCancelAreaDrawing();
      roomList.hidden = !showList;
      document.getElementById('map-content').classList.toggle('has-list', showList);
      toggleList.textContent = showList ? 'Bản đồ' : 'Danh sách';
      toggleList.setAttribute('aria-expanded', String(showList));
      rtrUpdateResults();
    }
    toggleList.addEventListener('click', function() { setRoomListMode(roomList.hidden); });

    var placeForm = document.getElementById('place-search');
    var clearPlace = document.getElementById('clear-place');
    var routeForm = document.getElementById('route-form');
    var routeToggle = document.getElementById('toggle-directions');
    var toolsPanel = document.getElementById('search-tools');
    var toolsToggle = document.getElementById('toggle-search-tools');
    var vietnamPanel = document.getElementById('vietnam-search');
    var headerMenus = [
      [document.getElementById('toggle-map-menu'), document.getElementById('map-actions-menu')],
      [document.getElementById('toggle-map-account'), document.getElementById('map-account-menu')]
    ];

    function closeHeaderMenus() {
      headerMenus.forEach(function(entry) { setPanelState(entry[0], entry[1], false); });
    }

    headerMenus.forEach(function(entry) {
      var toggle = entry[0], menu = entry[1];
      toggle.addEventListener('click', function() {
        var opening = menu.hidden;
        closeHeaderMenus();
        if (typeof rtrCloseAreaMenu === 'function') rtrCloseAreaMenu();
        setPanelState(toggle, menu, opening);
      });
      menu.addEventListener('click', function(event) {
        if (!event.target.closest('button')) return;
        setPanelState(toggle, menu, false);
        toggle.focus();
      });
      document.addEventListener('click', function(event) {
        if (!menu.contains(event.target) && !toggle.contains(event.target)) setPanelState(toggle, menu, false);
      });
      document.addEventListener('keydown', function(event) {
        if (event.key === 'Escape' && !menu.hidden) {
          setPanelState(toggle, menu, false);
          toggle.focus();
        }
      });
    });

    function showSearchPanel(panel) {
      setPanelState(filterToggle, filterForm, panel === filterForm);
      placeForm.hidden = panel !== placeForm;
      setPanelState(routeToggle, routeForm, panel === routeForm);
      if (typeof rtrCancelAreaDrawing === 'function') rtrCancelAreaDrawing();
      if (typeof rtrCloseAreaMenu === 'function') rtrCloseAreaMenu();
      vietnamPanel.hidden = panel !== vietnamPanel;
      closeHeaderMenus();
      if (panel) setPanelState(toolsToggle, toolsPanel, panel !== vietnamPanel && panel !== filterForm);
    }

    toolsToggle.addEventListener('click', function() {
      var opening = toolsPanel.hidden;
      if (!opening) showSearchPanel(null);
      setPanelState(toolsToggle, toolsPanel, opening);
    });
    document.getElementById('close-search-tools').addEventListener('click', function() {
      showSearchPanel(null);
      setPanelState(toolsToggle, toolsPanel, false);
    });
    filterToggle.addEventListener('click', function() {
      showSearchPanel(filterForm.hidden ? filterForm : null);
    });
    routeToggle.addEventListener('click', function() {
      showSearchPanel(routeForm.hidden ? routeForm : null);
    });

    var locateButton = document.getElementById('locate-user');
    var locationStatus = document.getElementById('location-status');
    locateButton.addEventListener('click', function() {
      if (toolsPanel.hidden) {
        showSearchPanel(null);
        setPanelState(toolsToggle, toolsPanel, true);
      }
      window.location.href = 'rtr://locate';
    });
    document.getElementById('manage-listings').addEventListener('click', function() {
      window.location.href = 'rtr://manage-listings';
    });
    document.getElementById('open-rental-guide').addEventListener('click', function() {
      window.location.href = 'rtr://rental-guide';
    });
    function rtrSetAccountMenu(signedIn) {
      document.getElementById('map-login').hidden = signedIn;
      document.getElementById('map-register').hidden = signedIn;
      document.getElementById('map-report').hidden = !signedIn;
      document.getElementById('map-notifications').hidden = !signedIn;
    }
    ['login', 'register', 'report', 'notifications'].forEach(function(action) {
      document.getElementById('map-' + action).addEventListener('click', function() {
        window.location.href = 'rtr://account/' + action;
      });
    });
    document.getElementById('search-radius').addEventListener('change', function(event) {
      rtrSetSearchRadius(Number(event.target.value));
    });
    function rtrSetLocationStatus(message) {
      locationStatus.textContent = message;
      locationStatus.hidden = !message;
      locateButton.disabled = message === 'Đang xác định vị trí…';
    }
    map.on('moveend', rtrUpdateResults);
    new ResizeObserver(function() { map.invalidateSize({ pan: false }); }).observe(map.getContainer());

{{pinsJs}}
    var amenities = [...new Set(rooms.flatMap(function(room) { return room.amenities; }))];
    amenities.sort(function(a, b) { return a.localeCompare(b, 'vi'); });
    amenities.forEach(function(amenity) {
      filterForm.elements.namedItem('amenity').add(new Option(amenity, amenity));
    });
    rtrUpdateResults();

    var clusterScript = document.createElement('script');
    clusterScript.src = '{{ClusterAssets}}/leaflet.markercluster.js';
    clusterScript.crossOrigin = 'anonymous';
    clusterScript.addEventListener('error', function() {

      var backup = document.createElement('script');
      backup.src = '{{BackupClusterScript}}';
      backup.crossOrigin = 'anonymous';
      backup.addEventListener('load', enableClustering);
      document.head.append(backup);
    });
    clusterScript.addEventListener('load', enableClustering);
    function enableClustering() {
      if (typeof L.markerClusterGroup !== 'function') return;
      roomLayer.clearLayers();
      roomLayer.remove();
      roomLayer = L.markerClusterGroup({ maxClusterRadius: 60, showCoverageOnHover: false }).addTo(map);
      rtrUpdateResults();
    }
    document.head.append(clusterScript);

    var universityReference = { name: '{{JsString(Constants.IctuCampusName)}}', lat: {{lat}}, lng: {{lng}} };
{{directionsScript}}
{{nearbyPlacesScript}}
{{areaSearchScript}}
{{vietnamSearchScript}}
    Object.assign(window, { rtrClearHighlight, rtrSearchNearby, rtrSetLocationStatus, rtrUpdateRating, rtrSetAccountMenu });
    if (typeof rtrDirectionsFromRoom === 'function') window.rtrDirectionsFromRoom = rtrDirectionsFromRoom;
    if (typeof window.rtrPendingAccountState === 'boolean') rtrSetAccountMenu(window.rtrPendingAccountState);
    if (window.rtrPendingNearby) {
      rtrSearchNearby(...window.rtrPendingNearby);
      delete window.rtrPendingNearby;
    }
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

        private static string BuildPinsJavaScript(
            IReadOnlyList<RoomListing> rooms,
            IReadOnlyDictionary<int, (double Average, int Count)>? ratings,
            IReadOnlyDictionary<int, string[]>? roomLabels)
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
                var rent = JsString($"{r.MonthlyRent.ToString("N0", Vietnamese)} đ/tháng");
                var price = r.MonthlyRent.ToString(CultureInfo.InvariantCulture);
                var compactRent = JsString(FormatCompactRent(r.MonthlyRent));
                var area = (double.IsFinite(r.Area) ? r.Area : 0).ToString(CultureInfo.InvariantCulture);
                var rating = ratings?.GetValueOrDefault(r.Id) ?? default;
                var average = rating.Average.ToString(CultureInfo.InvariantCulture);
                var count = rating.Count.ToString(CultureInfo.InvariantCulture);
                var ward = JsString(r.Ward);
                var searchText = JsString(BuildSearchText(r));
                var amenities = string.Join(", ", r.AmenitiesCsv
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(amenity => $"'{JsString(amenity)}'"));
                var labels = string.Join(", ", (roomLabels?.GetValueOrDefault(r.Id) ?? [])
                    .Select(label => $"'{JsString(label)}'"));
                var unavailable = r.Status == Constants.ListingStatuses.Available ? "false" : "true";
                var scheme = PinScheme + id;

                sb.AppendLine($$"""
    (function() {
      var marker = L.marker([{{lat}}, {{lng}}], { icon: roomIcon, title: '{{title}}' });
      var room = {
        id: {{id}}, marker: marker, position: marker.getLatLng(), rent: '{{rent}}', compactRent: '{{compactRent}}', price: {{price}},
        area: {{area}}, ward: '{{ward}}', searchText: '{{searchText}}',
        ratingAverage: {{average}}, reviewCount: {{count}}, amenities: [{{amenities}}],
        labels: [{{labels}}], unavailable: {{unavailable}}
      };
      marker.on('add', function() { setMarkerLabel(room); });
      roomMarkers[{{id}}] = marker;
      rooms.push(room);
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

        private static string BuildFallbackRooms(IReadOnlyList<RoomListing> rooms)
        {
            if (rooms.Count == 0) return "<p>Chưa có phòng trên bản đồ.</p>";
            var links = new StringBuilder();
            foreach (var room in rooms)
            {
                links.Append("<a href=\"").Append(PinScheme)
                    .Append(room.Id.ToString(CultureInfo.InvariantCulture)).Append("\">")
                    .Append(Html.Encode(room.Title ?? string.Empty)).Append(" · ")
                    .Append(Html.Encode(FormatCompactRent(room.MonthlyRent))).Append("/tháng</a>");
            }
            return links.ToString();
        }

        public static string FormatCompactRent(decimal rent)
        {
            if (rent >= 1_000_000_000) return (rent / 1_000_000_000).ToString("0.##", Vietnamese) + "tỷ";
            if (rent >= 1_000_000) return (rent / 1_000_000).ToString("0.##", Vietnamese) + "tr";
            if (rent >= 1_000) return (rent / 1_000).ToString("0.##", Vietnamese) + "k";
            return rent.ToString("N0", Vietnamese) + " đ";
        }

        private static string BuildSearchText(RoomListing room)
        {
            var text = $"{room.Title} {room.Address} {room.Ward}".ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var normalized = new StringBuilder(text.Length);
            foreach (var character in text)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                    normalized.Append(character == 'đ' ? 'd' : character);
            }
            return normalized.ToString();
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
