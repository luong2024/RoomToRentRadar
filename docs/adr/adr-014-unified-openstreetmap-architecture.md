# ADR-014: One OpenStreetMap component for every map screen

- **Status:** Accepted
- **Date:** 2026-12-14
- **Deciders:** Group 2 (task T05.5)
- **Related:** US05, US08, US02, BR-SRCH-07..10, BR-LOC-01..02, BR-DIR-01..04; extends [ADR-006](adr-006-maps-and-spatial-search.md) (the library and tile choice stay); uses [ADR-004](adr-004-client-offline-cache.md) and [ADR-007](adr-007-routing-and-travel-time.md)

## Context
ADR-006 chose Mapsui with OpenStreetMap tiles behind one wrapper, `Pages/Controls/RoomMap`. The wrapper grew for the Map tab and was then reused by the listing editor. An audit of `develop2` on 2026-12-14 found:

| Finding | Where | Effect |
|---|---|---|
| Every map builds its own `HttpTileSource` and `FileCache`, with no size limit and no guard against two maps using the same folder | `RoomMap` constructor | The cache grows without bound; connections are not reused |
| A static `_latest` reference lets a new map destroy the previous one, and the listing editor opts out with `IsolateInstanceLifecycle` | `RoomMap` | Only one map may be alive; every new use needs the opt-out |
| Nothing stops a parent `ScrollView` from taking a drag that starts on the map | listing editor, step 3 | Dragging the house pin can scroll the form instead |
| The room detail shows two white `BoxView` lines and a dot instead of a map | `LocationTravelTimesControl` | The location is not shown (SCR-ROOM-01) |
| The pin shapes are cached without a limit | `RoomPinRenderer` | Native memory grows with every new price |
| The tile credit is painted on the map canvas | Mapsui attribution widget | TalkBack cannot read it and it cannot be restyled for the dark theme |

The team needs maps on three screens (Map tab, listing editor, room detail) that stay stable, work from cached tiles without a network, and follow the [OSMF tile usage policy](https://operations.osmfoundation.org/policies/tiles/).

## Options considered
| Option | Pros | Cons |
|---|---|---|
| A. Patch `RoomMap` separately for each screen | Smallest first change | Each screen adds its own flags and lifecycle; the problems above stay shared and untested |
| **B. One `RoomMap` with explicit modes, one shared tile pipeline, pure C# rules underneath** | One place for caching, gestures, lifecycle and credit; most rules become unit-testable | A larger refactor |

## Decision
We will use option B.

**Tiles.** One `HttpClient` and one disk cache serve every map in the app.
- `IMapTileSourceFactory` (singleton) creates each map's tile layer. `MapTileOptions` holds the address, User-Agent, credit texts, cache folder, age, size and timeout.
- `BoundedFileTileCache`: tiles are kept 7 days from download, up to 50 MB; above that the least recently used are removed. A corrupt or empty file is deleted and counts as a miss. Cache errors never break the map.
- User-Agent: `RoomToRentRadar/1.0 (ICTU Student Project; +https://github.com/luong2024/RoomToRentRadar)`.
- A failed download (`429` or `5xx`) is retried at most twice with a growing pause. No prefetch, bulk download or offline packs.

**Modes.** `MapInteractionMode` says what a map is for.

| Mode | Screen | Pan and zoom | Tap | Drag |
|---|---|---|---|---|
| `Interactive` | Map tab | yes | yes | area points |
| `PinPicker` | listing editor step 3 | yes | yes | the house pin |
| `Preview` | room detail | no | opens the Map tab at the room | no |

Outside `Preview`, a touch on the map tells the parent views not to take the gesture (`requestDisallowInterceptTouchEvent`). In `Preview`, a vertical swipe scrolls the page.

**Gestures.** `MapGestureStateMachine` (pure C#) decides what a touch does: a 24 dp touch radius, 8 dp before a drag starts, a lift more than 48 dp from the last position cancels, a second finger or a pinch cancels, and the tap that follows a drag is ignored.

**Lifecycle.** No static reference between maps. A map releases its native resources when its view is unloaded and builds them again, at the same position, when it is loaded again. Shell keeps left pages alive, so waiting for the handler to disconnect would keep their maps. A released map ignores late timer and dispatcher callbacks.

**Credit.** Each map shows one MAUI label (`MapAttributionMode`: `Standard`, `Route`, `Hidden`) that TalkBack can read and that opens `https://www.openstreetmap.org/copyright`. It is placed above panels that reach the bottom edge, stays in the gap below floating cards, and is never covered. With a route it shows the ADR-007 text. `Hidden` is only for when another view shows the same credit over the map (the guest sign-in sheet).

**Memory.** At most 256 pin shapes are cached; removed ones are disposed.

**Boundary.** Only `Pages/Controls/RoomMap*.cs`, `Services/Maps/MapTileSourceFactory.cs` and platform map helpers may use Mapsui or BruTile. `Services/Maps/Core` and page models stay free of them.

**Android targets (T05.7).** No crash over 20 quick tab and page changes; less than 10% memory growth after 20 changes once warmed up; cached tiles shown in airplane mode after a restart; the credit visible and readable by TalkBack on all three screens; 95th-percentile frame time under 32 ms while panning and zooming.

## Consequences
- Positive: one cache, one lifecycle and one credit for every screen; several maps can be alive; cache and gesture rules are tested without a device.
- Negative / trade-offs: a map is rebuilt when its page is shown again (tiles come from the disk cache); the refactor touches every `RoomMap` file.
- Follow-up work: T05.6 implements this; T05.7 verifies it on Android.

## Compliance
Unit tests for the tile cache, tile settings, gesture rules and credit placement; an architecture test for the library boundary; an Appium journey for the three screens; an `adb` report in `docs/qa/` with the measured targets.
