var routeOrigin = document.getElementById('route-origin');
var routeDestination = document.getElementById('route-destination');
var routeMode = document.getElementById('route-mode');
var routeSummary = document.getElementById('route-summary');
var routeAlternatives = document.getElementById('route-alternatives');
var routeButton = routeForm.querySelector('button[type="submit"]');
var routeLayer = L.layerGroup().addTo(map);
var routeRoomId = null;
var pendingRoutePoint = null;
var routePoints = { from: null, to: null };
var routePointMarkers = {};
var alternatives = [];
var routeRequest = null;
var lastRouteRequest = 0;
var routeAttribution = 'Định tuyến: <a href="https://routing.openstreetmap.de/" target="_blank" rel="noopener">OSRM / FOSSGIS</a> · ' +
  '<a href="https://www.openstreetmap.org/fixthemap" target="_blank" rel="noopener">Sửa bản đồ</a>';
var routeDistance = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 });
var routeProfiles = { driving: 'car', bicycling: 'bike', walking: 'foot' };

function setRouteMessage(message) {
  routeSummary.textContent = message;
  routeSummary.hidden = !message;
}

function clearRouteResult() {
  if (routeRequest) routeRequest.abort();
  routeRequest = null;
  routeButton.disabled = false;
  routeLayer.clearLayers();
  map.attributionControl.removeAttribution(routeAttribution);
  alternatives = [];
  routeAlternatives.replaceChildren();
  routeAlternatives.hidden = true;
}

function rtrDirectionsContextChanged() {
  clearRouteResult();
  setRouteMessage('');
}

function rtrRememberDirectionsRoom(roomId) {
  if (routeRoomId === roomId) return;
  routeRoomId = roomId;
  if (routeOrigin.value === 'room' || routeDestination.value === 'room') rtrDirectionsContextChanged();
}

function rtrDirectionsFromRoom(roomId) {
  rtrRememberDirectionsRoom(roomId);
  routeOrigin.value = 'room';
  routeDestination.value = placeMarker ? 'place' : (routePoints.to ? 'point' : (userMarker ? 'user' : 'place'));
  rtrDirectionsContextChanged();
  showSearchPanel(routeForm);
  if (!placeMarker && !routePoints.to && !userMarker)
    setRouteMessage('Chọn một địa điểm, lấy vị trí của bạn hoặc chọn điểm đến trên bản đồ.');
}

function routePoint(source, end) {
  if (source === 'room') {
    var room = rooms.find(function(entry) { return entry.id === routeRoomId; });
    return room ? room.position : null;
  }
  if (source === 'user') return userMarker ? userMarker.getLatLng() : null;
  if (source === 'place') return placeMarker ? placeMarker.getLatLng() : null;
  return routePoints[end];
}

function getRouteEndpoints() {
  var from = routePoint(routeOrigin.value, 'from');
  var to = routePoint(routeDestination.value, 'to');
  if (!from || !to) {
    setRouteMessage('Chọn đủ điểm đi và điểm đến trước khi tiếp tục.');
    return null;
  }
  if (map.distance(from, to) < 1) {
    setRouteMessage('Điểm đi và điểm đến đang trùng nhau.');
    return null;
  }
  return { from: from, to: to };
}

function pickRoutePoint(end) {
  setRoomListMode(false);
  rtrDirectionsContextChanged();
  pendingRoutePoint = end;
  setRouteMessage(end === 'from' ? 'Chạm bản đồ để chọn điểm đi.' : 'Chạm bản đồ để chọn điểm đến.');
}

document.getElementById('pick-origin').addEventListener('click', function() { pickRoutePoint('from'); });
document.getElementById('pick-destination').addEventListener('click', function() { pickRoutePoint('to'); });
document.getElementById('route-to-school').addEventListener('click', function() { rtrOpenNearbyPlaces(false, 'school'); });
document.getElementById('route-to-work').addEventListener('click', function() { rtrOpenNearbyPlaces(false, 'company'); });

function setRoutePoint(end, point, label) {
  routePoints[end] = point.wrap();
  if (routePointMarkers[end]) routePointMarkers[end].remove();
  var tooltip = document.createElement('span');
  tooltip.textContent = label;
  routePointMarkers[end] = L.circleMarker(routePoints[end], {
    radius: 7, color: '#fff', weight: 3, fillColor: end === 'from' ? '#1768A7' : '#268451', fillOpacity: 1
  }).addTo(map).bindTooltip(tooltip);
  (end === 'from' ? routeOrigin : routeDestination).value = 'point';
  rtrDirectionsContextChanged();
}

function selectRouteDestination(point, name) {
  pendingRoutePoint = null;
  setRoutePoint('to', point, name);
  if (!routePoint(routeOrigin.value, 'from')) {
    if (routeRoomId) routeOrigin.value = 'room';
    else if (userMarker) routeOrigin.value = 'user';
  }
  showSearchPanel(routeForm);
  var origin = routePoint(routeOrigin.value, 'from');
  var message = 'Điểm đến đã chọn: ' + name + '.';
  if (origin) message += ' Đường thẳng · ' + routeDistance.format(map.distance(origin, point) / 1000) + ' km.';
  else message += ' Chọn điểm đi để đo khoảng cách.';
  setRouteMessage(message);
}

map.on('click', function(event) {
  if (typeof rtrIsDrawingArea === 'function' && rtrIsDrawingArea()) return;
  if (!pendingRoutePoint || routeForm.hidden) return;
  var end = pendingRoutePoint;
  pendingRoutePoint = null;
  var label = end === 'from' ? 'Điểm đi' : 'Điểm đến';
  setRoutePoint(end, event.latlng, label);
  setRouteMessage(label + ' đã được chọn.');
});

[routeOrigin, routeDestination, routeMode].forEach(function(control) {
  control.addEventListener('change', function() {
    pendingRoutePoint = null;
    rtrDirectionsContextChanged();
  });
});

function renderRoute(index) {
  var route = alternatives[index];
  if (!route) return;
  setRoomListMode(false);
  routeLayer.clearLayers();
  var path = route.geometry.coordinates.map(function(point) { return [point[1], point[0]]; });
  var line = L.polyline(path, { color: '#1675BF', weight: 5, opacity: .86 }).addTo(routeLayer);
  map.fitBounds(line.getBounds(), { padding: [22, 22], maxZoom: 17, animate: false });
  var distance = routeDistance.format(route.distance / 1000) + ' km';
  var minutes = Math.max(1, Math.round(route.duration / 60)) + ' phút';
  setRouteMessage((index === 0 ? 'Tuyến nhanh nhất trong các tuyến tìm được' : 'Tuyến thay thế') +
    ' · ' + distance + ' · khoảng ' + minutes);
}

routeAlternatives.addEventListener('change', function() { renderRoute(Number(routeAlternatives.value)); });

routeForm.addEventListener('submit', async function(event) {
  event.preventDefault();
  var endpoints = getRouteEndpoints();
  if (!endpoints || routeRequest) return;
  if (Date.now() - lastRouteRequest < 1000) return;

  pendingRoutePoint = null;
  clearRouteResult();
  var request = new AbortController();
  routeRequest = request;
  routeButton.disabled = true;
  setRouteMessage('Đang tìm tuyến đường…');
  var timer = setTimeout(function() { request.abort(); }, 10000);
  try {
    var points = [endpoints.from, endpoints.to].map(function(point) {
      return point.lng.toFixed(6) + ',' + point.lat.toFixed(6);
    }).join(';');
    var profile = routeProfiles[routeMode.value];
    var url = 'https://routing.openstreetmap.de/routed-' + profile + '/route/v1/driving/' + points +
      '?alternatives=true&overview=simplified&geometries=geojson';
    lastRouteRequest = Date.now();
    var response = await fetch(url, { signal: request.signal, credentials: 'omit' });
    if (!response.ok) throw new Error('Route HTTP ' + response.status);
    var data = await response.json();
    if (routeRequest !== request) return;
    alternatives = (data.routes || []).filter(function(route) {
      return Number.isFinite(route.duration) && Number.isFinite(route.distance) &&
        route.geometry?.type === 'LineString' && route.geometry.coordinates.length > 1;
    }).sort(function(a, b) { return a.duration - b.duration; });
    if (!alternatives.length) {
      setRouteMessage('Chưa tìm thấy tuyến cho phương tiện này. Bạn có thể đo đường thẳng.');
      return;
    }
    alternatives.forEach(function(route, index) {
      var title = index === 0 ? 'Tuyến nhanh nhất' : 'Tuyến thay thế ' + index;
      routeAlternatives.add(new Option(title + ' · ' + routeDistance.format(route.distance / 1000) + ' km · ' +
        Math.max(1, Math.round(route.duration / 60)) + ' phút', String(index)));
    });
    routeAlternatives.hidden = alternatives.length < 2;
    map.attributionControl.addAttribution(routeAttribution);
    renderRoute(0);
  } catch {
    if (routeRequest === request)
      setRouteMessage('Dịch vụ chỉ đường đang bận. Bạn vẫn có thể đo đường thẳng hoặc xem trên Google Maps.');
  } finally {
    clearTimeout(timer);
    if (routeRequest === request) {
      routeRequest = null;
      routeButton.disabled = false;
    }
  }
});

document.getElementById('measure-route').addEventListener('click', function() {
  var endpoints = getRouteEndpoints();
  if (!endpoints) return;
  setRoomListMode(false);
  pendingRoutePoint = null;
  clearRouteResult();
  var line = L.polyline([endpoints.from, endpoints.to], {
    color: '#238457', weight: 4, dashArray: '6 8'
  }).addTo(routeLayer);
  map.fitBounds(line.getBounds(), { padding: [22, 22], maxZoom: 17, animate: false });
  setRouteMessage('Đường thẳng · ' + routeDistance.format(map.distance(endpoints.from, endpoints.to) / 1000) + ' km');
});

function googleCoordinates(point) {
  return point.lat.toFixed(6) + ',' + point.lng.toFixed(6);
}

function buildGoogleMapsUrl(query) {
  var hasRoute = Boolean(query.origin);
  var external = new URL(hasRoute ? 'https://www.google.com/maps/dir/' : 'https://www.google.com/maps/@');
  external.search = new URLSearchParams(hasRoute ? {
    api: '1', origin: query.origin, destination: query.destination, travelmode: query.mode
  } : {
    api: '1', map_action: 'map', center: query.center, zoom: query.zoom
  }).toString();
  return external.href;
}

function openGoogleMaps(url) {
  window.location.href = 'rtr://external-google?url=' + encodeURIComponent(url);
}

function googleAreaQuery() {
  return { center: googleCoordinates(map.getCenter().wrap()), zoom: map.getZoom() };
}

function googleRouteQuery() {
  var endpoints = getRouteEndpoints();
  if (!endpoints) return null;
  return { origin: googleCoordinates(endpoints.from.wrap()),
    destination: googleCoordinates(endpoints.to.wrap()), mode: routeMode.value };
}

document.getElementById('open-google-area').addEventListener('click', function() {
  openGoogleMaps(buildGoogleMapsUrl(googleAreaQuery()));
});

document.getElementById('open-google-route').addEventListener('click', function() {
  var query = googleRouteQuery();
  if (query) openGoogleMaps(buildGoogleMapsUrl(query));
});
