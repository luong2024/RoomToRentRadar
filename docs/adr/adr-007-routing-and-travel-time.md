# ADR-007: OpenRouteService for travel time, cached, with straight-line fallback

- **Status:** Accepted (revised 2026-11-29: new host, in-app directions)
- **Date:** 2026-11-11
- **Related:** US09, US05 (directions), BR-TRV-01..04, BR-DIR-01..04, BR-LOC-02, ERD `TravelTimeEstimates`

## Context
US09 needs distance and travel time by motorbike, bus and walking, using the profile campus, with a straight-line fallback. Rooms and campuses do not move, so results are highly cacheable.

## Options considered
| Option | Pros | Cons |
|---|---|---|
| Google Routes API | Best data, has `TWO_WHEELER` mode in some countries | Paid after free monthly cap; billing account; transit data in Thái Nguyên is thin |
| **OpenRouteService (ORS) hosted API** | Free key (daily quota sufficient with caching), OSM data, foot & driving profiles, simple REST | No transit, no motorbike profile; quota limits |
| Public OSRM demo server | Free | Not allowed for production use, no SLA |
| Self-host OSRM/GraphHopper | Unlimited | Server resources and setup beyond course scope |

## Decision
- Port `ITravelTimePort` (Outbound) with adapters `OpenRouteServiceTravelTimeAdapter` and `MockTravelTimeAdapter` (Development/tests; disabled by default per GUARDRAILS 1.5.4).
- Motorbike ≈ ORS `driving-car` duration; Walking = `foot-walking`; Bus = labelled estimate `driving × 1.6 + 10 min` (BR-TRV-02).
- Server caches per (room, campus, mode) for 30 days in `TravelTimeEstimates`; first request computes, later requests are DB reads. Optionally precompute for the default campus when a listing is approved.
- Timeout 3 s; on failure return straight-line Haversine with `isFallback = true` (US09 AC3). API key from configuration/secret; missing key outside Development → startup fails fast unless the mock is explicitly enabled in Development.

## Revision 2026-11-29: new host and in-app directions
- The hosted API moved to `https://api.heigit.org/openrouteservice`. The old host `api.openrouteservice.org` was removed (it answers `410`); existing keys keep working. The code default and its tests are updated in task T05.4.
- In-app directions (team addition to US05, task T05.4): the app calls `POST /api/rooms/{roomId}/directions` with JSON body `{ origin, mode }` (`Motorbike` or `Walking`; `Bus` is rejected with `400`). Origin coordinates stay out of the URL and server logs (`BR-LOC-02`); the destination is resolved from `roomId`. The server calls ORS `POST /v2/directions/{profile}/geojson` via `IDirectionsPort` so the API key stays on the server. Directions are **not cached**, are rate-limited to 10 requests/min per user (`429 RATE_LIMITED`), and skip ORS with a straight-line fallback when the origin is > 50 km from the room (`BR-DIR-03`). The new operation `getRoomDirections` is added to `openapi.yaml` in T05.4.
- Coordinates are sent as `[longitude, latitude]` (GeoJSON order).
- Instruction texts are written by the app from the step type and street name (en/vi, US15), so they do not depend on the languages the service offers.
- Motorbike uses `driving-car`, walking uses `foot-walking`. No traffic data, voice guidance or background navigation.
- Screens that show a route display "© openrouteservice.org by HeiGIT | Map data © OpenStreetMap contributors".

## Consequences
- Positive: free; ~1 external call per (room, campus, mode) ever.
- Negative: bus time is an estimate (clearly labelled in UI).
- Follow-up: verify ORS quota on sign-up (free account, no card); document key in `appsettings.Development.json` placeholder only.

## Compliance
Adapter contract tests (success, timeout → fallback, quota error → fallback); no API key in committed files.
