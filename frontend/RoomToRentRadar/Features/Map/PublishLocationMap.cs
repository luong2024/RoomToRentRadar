using System.Globalization;
using System.Web;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Map;

internal static class PublishLocationMap
{
    public static HtmlWebViewSource Create(double latitude, double longitude)
    {
        var center = string.Create(CultureInfo.InvariantCulture, $"{latitude},{longitude}");
        return new HtmlWebViewSource
        {
            BaseUrl = ApiEndpoint.BaseAddress.AbsoluteUri,
            Html = $$"""
                <!doctype html><html lang="vi"><head><meta charset="utf-8">
                <meta name="viewport" content="width=device-width,initial-scale=1">
                <link rel="stylesheet" href="{{CampusMapService.LeafletCss}}" integrity="{{CampusMapService.LeafletCssIntegrity}}" crossorigin="anonymous">
                <style>
                  *{box-sizing:border-box}html,body{height:100%;margin:0}
                  body{display:flex;flex-direction:column;font:13px system-ui,sans-serif;color:#253b4a;background:#f2faf4}
                  form{display:flex;gap:6px;padding:6px}input,button,select{font:inherit;border-radius:8px;padding:6px;border:1px solid #c7dbd0}
                  input{flex:1;min-width:0}button{background:#993300;color:#fff;cursor:pointer}
                  select,.location-actions{margin:0 6px 4px}#map{flex:1;min-height:0}
                  .location-actions{display:flex;align-items:center;gap:6px}
                  #status{flex:1;margin:0}
                  .location-pin{background:#993300;border:3px solid #fff;border-radius:50%;box-shadow:0 2px 8px #0006}
                </style></head>
                <body>
                <form><input id="query" type="search" aria-label="Tìm địa chỉ" placeholder="Tìm địa chỉ hoặc tên đường…" required minlength="3" maxlength="150">
                <button type="submit">Tìm địa chỉ</button></form>
                <select id="matches" aria-label="Địa chỉ phù hợp" hidden></select>
                <div class="location-actions">
                  <p id="status" role="status">Kéo ghim, chạm bản đồ hoặc xác nhận ghim hiện tại.</p>
                  <button type="button" id="confirm-pin" hidden>Dùng ghim</button>
                </div>
                <div id="map"></div>
                <script src="{{CampusMapService.LeafletJs}}" integrity="{{CampusMapService.LeafletJsIntegrity}}" crossorigin="anonymous"></script>
                <script>
                  var initial = [{{center}}];
                  var map = typeof L !== 'undefined' ? L.map('map').setView(initial, 17) : null;
                  var marker = null;
                  var status = document.getElementById('status');
                  if (map) {
                    var basemap = L.tileLayer('{{CampusMapService.TileUrl}}', {
                      attribution:'{{CampusMapService.TileAttribution}}',maxNativeZoom:18,maxZoom:19
                    });
                    basemap.on('tileerror', function(event) { event.tile.style.visibility = 'hidden'; });
                    basemap.addTo(map);
                    marker = L.marker(initial, {draggable:true,
                      icon:L.divIcon({className:'location-pin', iconSize:[22,22], iconAnchor:[11,11]})
                    }).addTo(map);
                  } else {
                    status.textContent = 'Chưa tải được nền bản đồ. Bạn vẫn có thể tìm và chọn địa chỉ phòng.';
                  }
                  var matches = document.getElementById('matches');
                  var form = document.querySelector('form');
                  var places = [];
                  var cache = new Map();
                  var lastSearch = 0;
                  function choose(point, address) {
                    if (marker) {
                      point = L.latLng(point).wrap();
                      marker.setLatLng(point);
                    }
                    status.textContent = map ? 'Vị trí đã chọn. Có thể kéo ghim để chỉnh lại.' : 'Đã chọn vị trí theo địa chỉ.';
                    var data = new URLSearchParams({latitude:point.lat.toFixed(6),longitude:point.lng.toFixed(6)});
                    if (address) data.set('address', address);
                    window.location.href = 'rtr://listing-location?' + data;
                  }
                  if (marker) {
                    var confirmPin = document.getElementById('confirm-pin');
                    confirmPin.hidden = false;
                    confirmPin.addEventListener('click', function(){ choose(marker.getLatLng()); });
                    marker.on('dragend', function(){ choose(marker.getLatLng()); });
                  }
                  if (map) map.on('click', function(event){ choose(event.latlng); });
                  matches.addEventListener('change', function() {
                    if (!matches.value) return;
                    var place = places[Number(matches.value)];
                    var point = {lat:place.lat, lng:place.lng};
                    if (map) map.setView(point, 17);
                    choose(point, place.address);
                  });
                  form.addEventListener('submit', async function(event) {
                    event.preventDefault();
                    var query = document.getElementById('query').value.trim();
                    var button = form.querySelector('button');
                    if (query.length < 3 || button.disabled || Date.now() - lastSearch < 1000) return;
                    button.disabled = true;
                    matches.hidden = true;
                    status.textContent = 'Đang tìm địa chỉ…';
                    var controller = new AbortController();
                    var timer = setTimeout(function(){controller.abort();}, 8000);
                    try {
                      var center = map ? map.getCenter().wrap() : {lat:initial[0], lng:initial[1]};
                      var params = new URLSearchParams({q:query, countrycode:'VN', lat:center.lat.toFixed(3), lon:center.lng.toFixed(3), limit:6});
                      var cacheKey = params.toString();
                      places = cache.get(cacheKey);
                      if (!places) {
                        lastSearch = Date.now();
                        var response = await fetch('https://photon.komoot.io/api/?' + cacheKey,
                          {signal:controller.signal,credentials:'omit'});
                        if (!response.ok) throw new Error('Address service unavailable');
                        var data = await response.json();
                        places = (data.features || []).filter(function(feature) {
                          return feature.geometry?.type === 'Point' &&
                            (!feature.properties.countrycode || feature.properties.countrycode.toLowerCase() === 'vn');
                        }).map(function(feature) {
                          var p = feature.properties;
                          var street = [p.housenumber,p.street].filter(Boolean).join(' ');
                          var address = [...new Set([p.name,street,p.district,p.city,p.state].filter(Boolean))].join(', ');
                          return {address:address.slice(0,300),lng:feature.geometry.coordinates[0],lat:feature.geometry.coordinates[1]};
                        }).filter(function(item) {
                          return item.address && Number.isFinite(item.lat) && Number.isFinite(item.lng);
                        });
                        if (cache.size >= 20) cache.clear();
                        cache.set(cacheKey, places);
                      }
                      matches.replaceChildren(new Option('Chọn một địa chỉ', ''));
                      places.forEach(function(place,index){matches.add(new Option(place.address, String(index)));});
                      matches.hidden = !places.length;
                      status.textContent = places.length ? 'Chọn một địa chỉ rồi kéo ghim nếu cần.'
                        : 'Chưa tìm thấy địa chỉ. Hãy thử thêm tên đường hoặc tỉnh, thành phố.';
                    } catch {
                      status.textContent = 'Chưa tải được kết quả tìm địa chỉ. Vui lòng thử lại.';
                    } finally { clearTimeout(timer); button.disabled = false; }
                  });
                  if (map) new ResizeObserver(function(){map.invalidateSize({pan:false});}).observe(document.getElementById('map'));
                </script></body></html>
                """
        };
    }

    public static bool TryRead(Uri uri, out double latitude, out double longitude, out string? address)
    {
        var query = HttpUtility.ParseQueryString(uri.Query);
        address = query["address"];
        var validLat = double.TryParse(query["latitude"], NumberStyles.Float, CultureInfo.InvariantCulture, out latitude);
        var validLng = double.TryParse(query["longitude"], NumberStyles.Float, CultureInfo.InvariantCulture, out longitude);
        return validLat && validLng && latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180 &&
            (latitude != 0 || longitude != 0);
    }
}
