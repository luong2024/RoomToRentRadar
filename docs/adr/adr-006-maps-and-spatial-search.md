# ADR-006: Mapsui with OpenStreetMap tiles + in-process spatial filtering

- **Status:** Accepted (revised 2026-11-29: map library changed from .NET MAUI Maps)
- **Date:** 2026-11-11
- **Related:** US05, US08 (pin drop), BR-SRCH-03, BR-SRCH-07, BR-SRCH-09, BR-SRCH-10, BR-LOC-01, BR-LOC-02, ADR-002, ADR-007
- **Extended by:** [ADR-014](adr-014-unified-openstreetmap-architecture.md) (2026-12-14): shared tile cache, map modes, lifecycle and tile credit of `RoomMap` on every screen

## Context
US05 needs pins, preview cards and polygon drawing; US08 needs the landlord to place a pin; US01/US04 need distance to campus. Budget prefers free tools; the server datastore is SQLite (no native spatial index).

The first version of this ADR chose .NET MAUI Maps (Google Maps on Android). On 2026-11-29 the team could not obtain a Google Maps key: the Maps SDK requires a billing account on the Google Cloud project.

## Options considered — map control
| Option | Pros | Cons |
|---|---|---|
| **Mapsui + OpenStreetMap tile server** | Free, no account or key; stable raster tiles; polygons, dashed outlines, label pins and tap coordinates | Public tile server with a usage policy and no SLA; less polished gestures than a native map |
| Mapsui + OpenFreeMap tiles (the earlier fallback) | Free, no key | Vector tiles; Mapsui renders them only through an experimental package |
| `Microsoft.Maui.Controls.Maps` (Google Maps SDK on Android) | Official, native, familiar | Needs a billing account the team cannot set up; .NET MAUI 10 has no custom pin images |
| WebView + Leaflet | Flexible | Web-in-app feel, bridge complexity, slower |

## Options considered — spatial query on SQLite
| Option | Pros | Cons |
|---|---|---|
| SpatiaLite extension | Real spatial SQL | Native extension packaging on Windows/Linux/Android, extra complexity |
| **Bounding box on indexed lat/lng + exact check in C#** | Pure SQL + pure C# Domain service, testable, fast for ≤ thousands of rows | Not suitable for millions of rows (not our scale) |

## Decision
- Client map: **Mapsui** (`Mapsui.Maui` 5.2.0, drawn with SkiaSharp) showing raster tiles from `https://tile.openstreetmap.org/{z}/{x}/{y}.png`. Checked on an Android 16 emulator on 2026-11-29: tiles, dashed polygon, label pin, tap coordinates, cached tiles without a network.
- Tile usage rules ([OSMF tile usage policy](https://operations.osmfoundation.org/policies/tiles/)): send a User-Agent that names the app; keep "© OpenStreetMap contributors" visible, never under a sheet or button; cache tiles on the device for 7 days; no bulk download, prefetch or offline packs. The tile address, User-Agent and cache age live in one client setting so the provider can be changed (the server may be slow or block access).
- Every page uses one wrapper control `Pages/Controls/RoomMap` (campus marker, pins, polygon, circle, user position, map tap, visible bounds); only that control knows the map library. The US08 pin drop reuses it.
- **Implementation note (T08.9):** the ListingEditor-only Android `MapTouchGuard` (`Pages/Controls/ListingEditor/MapTouchGuard.cs` with its `Platforms/Android` partial) inspects the Skia surface inside `RoomMap` solely to stop the parent step `ScrollView` from intercepting map gestures. It does not draw, drive or own the map; this is a scoped exception that must be folded into `RoomMap` (or the T05.6 map-architecture owner's equivalent) before any other page reuses it. Non-Android targets have no guard.
- **Drawing UX:** tap to add 3–20 vertices with a live polygon; tap the first point or *Show rooms* to finish; *Undo* and *Clear*. Only a single tap adds a point and map rotation is locked. A point can be dragged to move it, also after the area was searched; a touch that starts on a point moves that point and not the map. No freehand drawing, which conflicts with panning.
- **Quick radius** (BR-SRCH-09) and **Search this area** (BR-SRCH-10) are sent as polygons to `searchRoomsInArea`; no new endpoint.
- **Location** (BR-LOC-01..02): Android "while in use" permission, asked when a signed-in user first opens the map, used to centre the map and for directions (ADR-007), never stored.
- **Pin-drop for landlords** instead of paid geocoding: map opens at campus, landlord drags the pin to the house; address text typed manually.
- **Server spatial search:** `SELECT … WHERE Status='Available' AND Latitude BETWEEN … AND Longitude BETWEEN …` (bbox of polygon or of the distance circle), then Domain services `HaversineDistanceCalculator` and `PolygonContainment` (ray casting) do the exact filtering and distance sort. A short-lived (30 s) in-memory read cache of Available room cards in the API keeps search p95 < 300 ms.
- Client-side clustering is not needed at ≤ 200 pins (BR-SRCH-07); price-label pins.

## Consequences
- Positive: free, with no key or billing; price-label pins and dashed outlines are drawn directly; zero spatial infrastructure; fully unit-testable geometry.
- Negative: the public tile server has no guarantee; map text looks slightly soft on high-density screens; the app grows by the SkiaSharp libraries; areas not seen before need the network.
- Follow-up: `ACCESS_COARSE_LOCATION` and `ACCESS_FINE_LOCATION` in `AndroidManifest` (task T05.1).

## Compliance
Unit tests for `PolygonContainment` (convex, concave, edge, self-intersection rejection) and Haversine; tile settings in one place; attribution checked in UI review; no SpatiaLite reference.
