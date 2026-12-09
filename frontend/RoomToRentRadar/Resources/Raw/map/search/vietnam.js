var vietnamForm = document.getElementById('vietnam-search');
var vietnamQuery = document.getElementById('vietnam-query');
var vietnamSubmit = document.getElementById('find-vietnam-place');
var vietnamResults = document.getElementById('vietnam-results');
var vietnamMessage = document.getElementById('vietnam-message');
var vietnamCache = new Map();
var vietnamPlaces = [];
var regionCenters = {
  'region-hanoi': [21.0292, 105.8525],
  'region-thai-nguyen': [21.592778, 105.844167],
  'region-ho-chi-minh': [10.7827, 106.6949]
};

function showVietnamMessage(message) {
  vietnamMessage.hidden = !message;
  vietnamMessage.textContent = message;
}

function resetGeographicSearch() {
  clearRoomQuery();
  rtrClearDrawnArea();
  if (searchCircle) searchCircle.remove();
  if (placeMarker) placeMarker.remove();
  searchCircle = placeMarker = null;
  placeSelect.value = '';
  clearPlace.hidden = true;
  showSearchPanel(null);
  setPanelState(toolsToggle, toolsPanel, false);
  if (typeof rtrDirectionsContextChanged === 'function') rtrDirectionsContextChanged();
}

document.getElementById('search-vietnam').addEventListener('click', function() {
  showSearchPanel(vietnamForm);
  vietnamQuery.focus();
});
document.getElementById('close-vietnam-search').addEventListener('click', function() {
  vietnamForm.hidden = true;
  document.getElementById('toggle-area-menu').focus();
});
document.getElementById('view-vietnam').addEventListener('click', function() {
  resetGeographicSearch();
  map.fitBounds([[8.2, 101.9], [23.5, 110.0]], { padding: [18, 18], animate: false });
  rtrUpdateResults();
});

Object.entries(regionCenters).forEach(function(entry) {
  var id = entry[0], center = entry[1];
  document.getElementById(id).addEventListener('click', function() {
    resetGeographicSearch();
    map.setView(center, 12, { animate: false });
    rtrUpdateResults();
  });
});

vietnamForm.addEventListener('submit', async function(event) {
  event.preventDefault();
  if (vietnamSubmit.disabled) return;
  var query = vietnamQuery.value.trim();
  if (query.length < 2) return;
  var key = query.toLowerCase();
  vietnamSubmit.disabled = true;
  vietnamResults.hidden = true;
  showVietnamMessage('Đang tìm khu vực…');
  var controller = new AbortController();
  var timer = setTimeout(function() { controller.abort(); }, 7000);
  try {
    if (!vietnamCache.has(key)) {
      var params = new URLSearchParams({ q: query, countrycode: 'VN', limit: '8' });
      ['state', 'county', 'city', 'district', 'locality'].forEach(function(layer) { params.append('layer', layer); });
      var response = await fetch('https://photon.komoot.io/api/?' + params, {
        credentials: 'omit', signal: controller.signal
      });
      if (!response.ok) throw new Error('Place search unavailable.');
      var data = await response.json();
      if (!Array.isArray(data.features)) throw new Error('Invalid place response.');
      if (vietnamCache.size >= 32) vietnamCache.delete(vietnamCache.keys().next().value);
      vietnamCache.set(key, data.features.filter(function(feature) {
        var point = feature.geometry?.coordinates;
        return feature.properties?.countrycode === 'VN' && feature.geometry?.type === 'Point' &&
          Number.isFinite(point?.[0]) && Math.abs(point[0]) <= 180 &&
          Number.isFinite(point[1]) && Math.abs(point[1]) <= 90;
      }));
    }
    vietnamPlaces = vietnamCache.get(key);
    vietnamResults.replaceChildren(new Option('Chọn khu vực trên bản đồ', ''));
    vietnamPlaces.forEach(function(place, index) {
      var details = place.properties;
      var name = [...new Set([details.name || details.street, details.district, details.city, details.state].filter(Boolean))];
      vietnamResults.add(new Option(name.join(', ') || query, String(index)));
    });
    vietnamResults.hidden = !vietnamPlaces.length;
    showVietnamMessage(vietnamPlaces.length ? '' : 'Không tìm thấy khu vực. Hãy thử thêm tên tỉnh hoặc thành phố.');
  } catch {
    showVietnamMessage('Chưa tải được khu vực. Bạn vẫn có thể chọn nhanh một thành phố hoặc mở bản đồ toàn Việt Nam.');
  } finally {
    clearTimeout(timer);
    vietnamSubmit.disabled = false;
  }
});

vietnamResults.addEventListener('change', function() {
  if (vietnamResults.value === '') return;
  var place = vietnamPlaces[Number(vietnamResults.value)];
  if (!place) return;
  resetGeographicSearch();
  var bounds = place.properties.extent;
  if (Array.isArray(bounds) && bounds.length === 4 && bounds.every(Number.isFinite)) {
    var west = bounds[0], east = bounds[2];
    var south = Math.min(bounds[1], bounds[3]), north = Math.max(bounds[1], bounds[3]);
    map.fitBounds([[south, west], [north, east]], { maxZoom: 16, padding: [18, 18], animate: false });
  } else {
    map.setView([place.geometry.coordinates[1], place.geometry.coordinates[0]], 15, { animate: false });
  }
  vietnamResults.value = '';
  rtrUpdateResults();
});
