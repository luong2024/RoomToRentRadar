var placeSelect = document.getElementById('place-results');
var placeMessage = document.getElementById('place-message');
var placeCategory = placeForm.elements.namedItem('category');
var placeName = placeForm.elements.namedItem('placeName');
var placeSubmit = placeForm.querySelector('button[type="submit"]');
var placeHeading = document.getElementById('place-panel-heading');
var placeRequest = 0;
var placeForRoute = false;
var places = [];
var placeCategories = {
  university: ['["amenity"="university"]'],
  school: ['["amenity"~"^(school|college)$"]'],
  hospital: ['["amenity"="hospital"]', '["healthcare"="hospital"]'],
  company: ['["office"="company"]', '["building"="office"]'],
  government: ['["office"="government"]', '["amenity"="townhall"]'],
  market: ['["amenity"="marketplace"]'],
  atm: ['["amenity"="atm"]', '["amenity"="bank"]["atm"="yes"]'],
  bank: ['["amenity"="bank"]'],
  bus: ['["amenity"="bus_station"]', '["highway"="bus_stop"]', '["public_transport"="station"]["bus"="yes"]'],
  pharmacy: ['["amenity"="pharmacy"]'],
  supermarket: ['["shop"="supermarket"]']
};

function showPlaceMessage(message) {
  placeMessage.textContent = message;
  placeMessage.hidden = !message;
}

function renderPlaces(results, center) {
  places = results;
  var prompt = placeForRoute ? 'Chọn điểm đến' : 'Chọn địa điểm để tìm phòng xung quanh';
  placeSelect.replaceChildren(new Option(prompt, ''));
  places.forEach(function(place, index) {
    var distance = map.distance(center, [place.lat, place.lng]) / 1000;
    var km = distance.toLocaleString('vi-VN', { maximumFractionDigits: 1 });
    placeSelect.add(new Option(place.name + ' · ' + km + ' km từ tâm bản đồ', String(index)));
  });
  placeSelect.hidden = !places.length;
}

function rtrOpenNearbyPlaces(universityOnly, routeCategory) {
  showSearchPanel(placeForm);
  placeRequest++;
  placeForRoute = Boolean(routeCategory);
  placeSubmit.disabled = placeCategory.disabled = false;
  placeHeading.textContent = routeCategory === 'school' ? 'Chọn trường học làm điểm đến'
    : routeCategory === 'company' ? 'Chọn nơi làm việc làm điểm đến'
    : universityOnly ? 'Chọn trường đại học' : 'Tìm phòng gần địa điểm';
  document.getElementById('place-category').hidden = universityOnly;
  placeCategory.value = routeCategory || (universityOnly ? 'university' : 'market');
  placeName.value = '';
  placeName.placeholder = placeCategory.value === 'university' ? 'Ví dụ Đại học Thái Nguyên' : 'Có thể để trống';
  placeSubmit.textContent = universityOnly ? 'Tìm trường trong vùng' : 'Tìm địa điểm trong vùng';
  clearPlace.hidden = placeForRoute || !searchCircle;
  placeSelect.setAttribute('aria-label', placeForRoute ? 'Chọn điểm đến' : 'Địa điểm để tìm phòng xung quanh');
  renderPlaces(universityOnly ? [universityReference] : [], map.getCenter());
  showPlaceMessage('');
}

function getPlaceBounds() {
  var displayedCenter = map.getCenter();
  var center = displayedCenter.wrap();
  var bounds = map.getBounds();
  var shift = center.lng - displayedCenter.lng;
  return [
    Math.max(-90, bounds.getSouth(), center.lat - 0.08),
    Math.max(-180, bounds.getWest() + shift, center.lng - 0.08),
    Math.min(90, bounds.getNorth(), center.lat + 0.08),
    Math.min(180, bounds.getEast() + shift, center.lng + 0.08)
  ];
}

function placeQuery(category, bounds) {
  var box = bounds.map(function(coordinate) { return coordinate.toFixed(5); }).join(',');
  var clauses = placeCategories[category].map(function(selector) {
    return 'nwr' + selector + '(' + box + ');';
  }).join('');
  return '[out:json][timeout:7];(' + clauses + ');out center 250;';
}

async function fetchPlaces(query) {
  var endpoints = [
    'https://overpass.private.coffee/api/interpreter',
    'https://maps.vk.com/osm/tools/overpass/api/interpreter'
  ];
  for (var endpoint of endpoints) {
    var controller = new AbortController();
    var timer = setTimeout(function() { controller.abort(); }, 8500);
    try {
      var response = await fetch(endpoint + '?data=' + encodeURIComponent(query), {
        signal: controller.signal, credentials: 'omit'
      });
      if (response.ok) {
        var data = await response.json();
        if (Array.isArray(data.elements) && !data.remark && !data.error) return data.elements;
      }
    } catch {
      // Try the next endpoint when the service or network fails.
    } finally {
      clearTimeout(timer);
    }
  }
  throw new Error('Overpass is temporarily unavailable.');
}

function getMatchingPlaces(elements, category, label, name, center, localUniversities) {
  var results = elements.map(function(item) {
    var tags = item.tags || {};
    var point = item.center || item;
    var title = tags['name:vi'] || tags.name || tags.brand || tags.operator;
    if (category === 'university' && !title) return null;
    return { name: title || label, lat: point.lat, lng: point.lon };
  }).filter(function(place) {
    return place && Number.isFinite(place.lat) && Math.abs(place.lat) <= 90 &&
      Number.isFinite(place.lng) && Math.abs(place.lng) <= 180 &&
      (!name || normalizeQuery(place.name).includes(name));
  }).concat(localUniversities);
  results.sort(function(a, b) {
    return map.distance(center, [a.lat, a.lng]) - map.distance(center, [b.lat, b.lng]);
  });
  var seen = new Set();
  return results.filter(function(place) {
    var key = normalizeQuery(place.name) + '/' + place.lat.toFixed(4) + '/' + place.lng.toFixed(4);
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

placeCategory.addEventListener('change', function() {
  renderPlaces([], map.getCenter());
  showPlaceMessage('');
});
placeForm.addEventListener('submit', async function(event) {
  event.preventDefault();
  var request = ++placeRequest;
  var category = placeCategory.value;
  var label = placeCategory.selectedOptions[0].textContent;
  var name = normalizeQuery(placeName.value);
  var center = map.getCenter().wrap();
  var bounds = getPlaceBounds();
  var reference = universityReference;
  var localUniversities = category === 'university' &&
    reference.lat >= bounds[0] && reference.lng >= bounds[1] && reference.lat <= bounds[2] && reference.lng <= bounds[3] &&
    normalizeQuery(reference.name).includes(name) ? [reference] : [];
  placeSubmit.disabled = placeCategory.disabled = true;
  renderPlaces(localUniversities, center);
  showPlaceMessage('Đang tìm địa điểm…');
  try {
    var elements = await fetchPlaces(placeQuery(category, bounds));
    if (request !== placeRequest) return;
    renderPlaces(getMatchingPlaces(elements, category, label, name, center, localUniversities), center);
    showPlaceMessage(places.length ? '' : 'Không tìm thấy địa điểm. Hãy thử di chuyển bản đồ hoặc đổi tên tìm kiếm.');
  } catch {
    if (request === placeRequest) showPlaceMessage('Chưa tải được dữ liệu địa điểm trực tuyến. Hãy thử lại.');
  } finally {
    if (request === placeRequest) placeSubmit.disabled = placeCategory.disabled = false;
  }
});

placeSelect.addEventListener('change', function() {
  if (placeSelect.value === '') return;
  var place = places[Number(placeSelect.value)];
  if (!place) return;
  var position = L.latLng(place.lat, place.lng);
  if (placeForRoute) {
    selectRouteDestination(position, place.name);
    return;
  }
  if (placeMarker) placeMarker.remove();
  var label = document.createElement('span');
  label.textContent = place.name;
  placeMarker = L.circleMarker(position, {
    radius: 8, color: '#fff', weight: 3, fillColor: '#269067', fillOpacity: 1
  }).addTo(map).bindTooltip(label, { permanent: true, direction: 'top' });
  clearPlace.hidden = false;
  rtrFocusSearch(position);
  if (typeof rtrDirectionsContextChanged === 'function') rtrDirectionsContextChanged();
});

clearPlace.addEventListener('click', function() {
  if (placeMarker) placeMarker.remove();
  if (searchCircle) searchCircle.remove();
  placeMarker = searchCircle = null;
  placeSelect.value = '';
  clearPlace.hidden = true;
  rtrUpdateResults();
  if (typeof rtrDirectionsContextChanged === 'function') rtrDirectionsContextChanged();
});
