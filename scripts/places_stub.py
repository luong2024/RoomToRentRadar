"""Local Google Places (New) Nearby Search stub for US16 E2E runs.

Point the API at it with `NearbyPlaces__PlacesApiBaseUrl=http://127.0.0.1:5099/`
and a dummy `NearbyPlaces__PlacesApiKey`. The stub answers
`POST /v1/places:searchNearby` with deterministic Vietnamese places placed a
few hundred metres from the requested circle centre, so amenity groups, map
markers and distances render without a real provider key.

Usage:
    python scripts/places_stub.py [--port 5099] [--mode ok|error|rate-limited|empty]
                                  [--delay-ms 0]

Modes simulate provider behaviour for stale/unavailable/empty checks:
`error` answers HTTP 500, `rate-limited` answers HTTP 429, `empty` answers
HTTP 200 with no places so the app shows its "no amenities found" state.
"""

import argparse
import json
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

NAMES_BY_TYPE = {
    "preschool": "Trường Mầm non Sao Mai",
    "primary_school": "Trường Tiểu học Hòa Bình",
    "secondary_school": "Trường THCS Lê Quý Đôn",
    "school": "Trường THPT Lê Quý Đôn",
    "university": "Trường ĐH Bách Khoa",
    "library": "Thư viện Khoa học Tổng hợp",
    "market": "Chợ Bến Thành",
    "supermarket": "WinMart+",
    "convenience_store": "Circle K",
    "grocery_store": "Bách hóa Xanh",
    "department_store": "Co.opmart",
    "shopping_mall": "Vincom Center",
    "bus_station": "Bến xe buýt Chợ Lớn",
    "train_station": "Ga Sài Gòn",
    "subway_station": "Ga Metro Bến Thành",
    "light_rail_station": "Ga xe điện Thủ Thiêm",
    "transit_station": "Trạm xe buýt Hàm Nghi",
    "parking": "Bãi giữ xe Vincom",
    "hospital": "Bệnh viện Chợ Rẫy",
    "pharmacy": "Nhà thuốc Pharmacity",
    "doctor": "Phòng khám Đa khoa Sài Gòn",
    "dentist": "Nha khoa Sài Gòn",
    "medical_lab": "Trung tâm Xét nghiệm Medlatec",
    "police": "Công an Phường Bến Nghé",
    "city_hall": "UBND Quận 1",
    "local_government_office": "UBND Phường Bến Thành",
    "post_office": "Bưu điện Thành phố",
    "atm": "ATM BIDV",
    "bank": "Ngân hàng Vietcombank",
    "restaurant": "Quán ăn Ngon",
    "cafe": "Cà phê The Workshop",
    "food_court": "Food Court Nowzone",
    "meal_takeaway": "Cơm tấm Ba Ghẻ",
    "park": "Công viên Tao Đàn",
    "national_park": "Công viên Quốc gia Cần Giờ",
    "gym": "Phòng gym California",
    "yoga_studio": "Yoga Living",
}


def build_places(body):
    circle = (body.get("locationRestriction") or {}).get("circle") or {}
    center = circle.get("center") or {}
    lat = float(center.get("latitude", 10.703))
    lng = float(center.get("longitude", 106.703))
    types = [t for t in body.get("includedTypes") or [] if isinstance(t, str)]
    max_results = int(body.get("maxResultCount") or 2)
    if not types:
        return []

    places = []
    for index in range(min(max_results, len(types), 2)):
        place_type = types[index]
        # ~230-460 m offsets keep distances inside every configured radius.
        offset = 0.002 * (index + 1)
        places.append(
            {
                "id": f"stub-{place_type}-{round(lat, 5)}-{round(lng, 5)}-{index}",
                "displayName": {
                    "text": NAMES_BY_TYPE.get(place_type, place_type.replace("_", " ").title())
                },
                "types": [place_type],
                "location": {
                    "latitude": lat + offset,
                    "longitude": lng + offset * 0.75,
                },
                "formattedAddress": f"{100 + index} Đường Stub, Quận 1, TP. Hồ Chí Minh",
                "rating": 4.5 - index * 0.3,
            }
        )
    return places


class PlacesStubHandler(BaseHTTPRequestHandler):
    server_version = "PlacesStub/1.0"
    mode = "ok"
    delay_ms = 0

    def do_GET(self):
        if self.path.rstrip("/") in ("", "/healthz"):
            self._send_json(200, {"status": "ok", "mode": self.mode})
            return
        self._send_json(404, {"error": {"message": "Not found"}})

    def do_POST(self):
        if not self.path.startswith("/v1/places:searchNearby"):
            self._send_json(404, {"error": {"message": "Not found"}})
            return

        if not self.headers.get("X-Goog-Api-Key"):
            self._send_json(403, {"error": {"message": "API key missing"}})
            return

        if self.delay_ms > 0:
            time.sleep(self.delay_ms / 1000.0)

        if self.mode == "rate-limited":
            self._send_json(429, {"error": {"message": "Quota exceeded"}})
            return
        if self.mode == "error":
            self._send_json(500, {"error": {"message": "Internal stub error"}})
            return
        if self.mode == "empty":
            self._send_json(200, {"places": []})
            return

        length = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(length) if length else self._read_chunked()
        try:
            body = json.loads(raw or b"{}")
        except json.JSONDecodeError:
            self._send_json(400, {"error": {"message": "Invalid JSON body"}})
            return
        if not body.get("includedTypes"):
            print(
                f"unexpected body (content-length={length}): {raw[:300]!r}",
                flush=True,
            )

        places = build_places(body)
        print(
            f"searchNearby types={body.get('includedTypes')} "
            f"radius={((body.get('locationRestriction') or {}).get('circle') or {}).get('radius')} "
            f"-> {len(places)} places",
            flush=True,
        )
        self._send_json(200, {"places": places})

    def _read_chunked(self):
        # HttpClient streams JsonContent, so the request arrives chunked.
        if "chunked" not in (self.headers.get("Transfer-Encoding") or "").lower():
            return b""
        data = bytearray()
        while True:
            line = self.rfile.readline().strip()
            if not line:
                break
            size = int(line, 16)
            if size == 0:
                self.rfile.readline()
                break
            data.extend(self.rfile.read(size))
            self.rfile.readline()
        return bytes(data)

    def _send_json(self, status, payload):
        data = json.dumps(payload).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, fmt, *args):
        pass


def main():
    parser = argparse.ArgumentParser(description="Google Places Nearby Search stub for US16 E2E.")
    parser.add_argument("--port", type=int, default=5099)
    parser.add_argument(
        "--mode", choices=("ok", "error", "rate-limited", "empty"), default="ok"
    )
    parser.add_argument("--delay-ms", type=int, default=0)
    args = parser.parse_args()

    PlacesStubHandler.mode = args.mode
    PlacesStubHandler.delay_ms = args.delay_ms
    server = ThreadingHTTPServer(("127.0.0.1", args.port), PlacesStubHandler)
    print(f"Places stub listening on http://127.0.0.1:{args.port} (mode={args.mode})", flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()
