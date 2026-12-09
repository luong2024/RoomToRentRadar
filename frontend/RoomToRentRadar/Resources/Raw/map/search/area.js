var areaMenu = document.getElementById('area-menu');
var areaToggle = document.getElementById('toggle-area-menu');
var drawPanel = document.getElementById('draw-area');
var drawStatus = document.getElementById('draw-area-status');
var applyArea = document.getElementById('apply-draw-area');
var undoArea = document.getElementById('undo-draw-area');
var activeArea = document.getElementById('active-drawn-area');
var areaDraft = null;
var draftLayer = L.layerGroup().addTo(map);
var drawnLayer = null;
var drawnPoints = null;
var areaReferenceLongitude = 0;

function rtrCloseAreaMenu() {
  setPanelState(areaToggle, areaMenu, false);
}

function rtrIsDrawingArea() {
  return Boolean(areaDraft);
}

function rtrCancelAreaDrawing() {
  if (!areaDraft) return;
  areaDraft = null;
  draftLayer.clearLayers();
  drawPanel.hidden = true;
  map.getContainer().classList.remove('drawing-area');
}

function rtrClearDrawnArea() {
  rtrCancelAreaDrawing();
  if (!drawnLayer) return;
  drawnLayer.remove();
  drawnLayer = drawnPoints = null;
  activeArea.hidden = true;
}

function projectAreaPoint(point, referenceLongitude) {
  // Keep all vertices and room coordinates in the same displayed world copy.
  var longitude = point.lng + 360 * Math.round((referenceLongitude - point.lng) / 360);
  return map.project(L.latLng(point.lat, longitude), 16);
}

function crossProduct(a, b, c) {
  return (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
}

function onAreaEdge(a, b, point) {
  var margin = 0.01;
  return point.x >= Math.min(a.x, b.x) - margin && point.x <= Math.max(a.x, b.x) + margin &&
    point.y >= Math.min(a.y, b.y) - margin && point.y <= Math.max(a.y, b.y) + margin &&
    Math.abs(crossProduct(a, b, point)) <= margin * a.distanceTo(b);
}

function areaEdgesCross(a, b, c, d) {
  if (onAreaEdge(a, b, c) || onAreaEdge(a, b, d) || onAreaEdge(c, d, a) || onAreaEdge(c, d, b)) return true;
  return Math.sign(crossProduct(a, b, c)) * Math.sign(crossProduct(a, b, d)) < 0 &&
    Math.sign(crossProduct(c, d, a)) * Math.sign(crossProduct(c, d, b)) < 0;
}

function isValidArea(points) {
  var signedArea = 0;
  for (var i = 0; i < points.length; i++) {
    var next = (i + 1) % points.length;
    if (points[i].distanceTo(points[next]) < 0.01) return false;
    signedArea += crossProduct(points[0], points[i], points[next]);
    for (var j = i + 2; j < points.length; j++) {
      var end = (j + 1) % points.length;
      if (end !== i && areaEdgesCross(points[i], points[next], points[j], points[end])) return false;
    }
  }
  return Math.abs(signedArea) >= 0.01;
}

function rtrAreaContains(position) {
  if (!drawnPoints) return true;
  var point = projectAreaPoint(position, areaReferenceLongitude);
  var inside = false;
  for (var i = 0, j = drawnPoints.length - 1; i < drawnPoints.length; j = i++) {
    var a = drawnPoints[j];
    var b = drawnPoints[i];
    if (onAreaEdge(a, b, point)) return true;
    if ((a.y > point.y) !== (b.y > point.y) &&
        point.x < a.x + (b.x - a.x) * (point.y - a.y) / (b.y - a.y)) inside = !inside;
  }
  return inside;
}

function renderAreaDraft() {
  draftLayer.clearLayers();
  var count = areaDraft.length;
  drawStatus.textContent = count ? count + ' điểm đã chọn. Cần ít nhất 3 điểm để áp dụng.' :
    'Chạm vào từng góc của vùng muốn tìm trên bản đồ.';
  if (count >= 3) drawStatus.textContent = count + ' điểm đã chọn. Áp dụng để lọc phòng trong vùng.';
  applyArea.disabled = count < 3;
  undoArea.disabled = count === 0;
  if (count > 1) {
    var outline = count > 2 ? [...areaDraft, areaDraft[0]] : areaDraft;
    L.polyline(outline, { color: '#993300', weight: 2, dashArray: '5 5', interactive: false }).addTo(draftLayer);
  }
  areaDraft.forEach(function(point) {
    L.circleMarker(point, {
      radius: 5, color: '#fff', weight: 2, fillColor: '#993300', fillOpacity: 1, interactive: false
    }).addTo(draftLayer);
  });
}

areaToggle.addEventListener('click', function() { setPanelState(areaToggle, areaMenu, areaMenu.hidden); });
document.addEventListener('click', function(event) {
  if (!areaMenu.contains(event.target) && !areaToggle.contains(event.target)) rtrCloseAreaMenu();
});
document.addEventListener('keydown', function(event) {
  if (event.key !== 'Escape') return;
  if (rtrIsDrawingArea() || !areaMenu.hidden) areaToggle.focus();
  rtrCloseAreaMenu();
  rtrCancelAreaDrawing();
});
document.getElementById('choose-university').addEventListener('click', function() { rtrOpenNearbyPlaces(true); });
document.getElementById('choose-nearby-places').addEventListener('click', function() { rtrOpenNearbyPlaces(false); });

document.getElementById('start-draw-area').addEventListener('click', function() {
  showSearchPanel(null);
  if (!roomList.hidden) toggleList.click();
  if (typeof pendingRoutePoint !== 'undefined') pendingRoutePoint = null;
  document.getElementById('publish-location').hidden = true;
  map.closePopup();
  areaDraft = [];
  drawPanel.hidden = false;
  map.getContainer().classList.add('drawing-area');
  renderAreaDraft();
});
map.on('click', function(event) {
  if (!rtrIsDrawingArea()) return;
  if (areaDraft.length >= 100) {
    drawStatus.textContent = 'Đã chọn 100 điểm. Hãy áp dụng vùng hoặc lùi một điểm.';
    return;
  }
  areaDraft.push(event.latlng);
  renderAreaDraft();
});
undoArea.addEventListener('click', function() {
  if (!rtrIsDrawingArea()) return;
  areaDraft.pop();
  renderAreaDraft();
});
document.getElementById('cancel-draw-area').addEventListener('click', rtrCancelAreaDrawing);
document.getElementById('clear-draw-area').addEventListener('click', function() {
  rtrClearDrawnArea();
  rtrUpdateResults();
});
applyArea.addEventListener('click', function() {
  if (!areaDraft || areaDraft.length < 3) return;
  var reference = areaDraft[0].lng;
  var projected = areaDraft.map(function(point) { return projectAreaPoint(point, reference); });
  if (!isValidArea(projected)) {
    drawStatus.textContent = 'Hãy chọn các góc khác nhau theo thứ tự quanh vùng để các cạnh không cắt nhau.';
    return;
  }
  var vertices = areaDraft;
  rtrClearDrawnArea();
  if (searchCircle) {
    searchCircle.remove();
    searchCircle = null;
    clearPlace.hidden = true;
  }
  areaReferenceLongitude = reference;
  drawnPoints = projected;
  drawnLayer = L.polygon(vertices, {
    color: '#993300', weight: 2, fillColor: '#ffb489', fillOpacity: 0.18, interactive: false
  }).addTo(map);
  activeArea.hidden = false;
  rtrUpdateResults();
});
