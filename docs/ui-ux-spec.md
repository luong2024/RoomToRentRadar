# UI/UX Specification — RoomToRentRadar

<!--
CONTEXT NOTE (2026-11-12): the visual target for every SCR-* is the Claude Design canvas linked in AGENTS.md (frames named
"TASK (owner) · screen · US · SCR-id"). The canvas draws screens in English; US15 requires every screen in EN and VI (row 7 shows the rules).
Icons in the canvas are stroke placeholders — the app uses Fluent System Icons, never emoji. Colours come only from §3 tokens.
-->

| Field | Value |
|---|---|
| Status | Draft v1.0 — 2026-11-11 |
| Platform | .NET MAUI 10 · Android first (ADR-013) · bilingual UI: English (en-US) + Vietnamese (vi-VN), switchable in-app (US15) |
| Detailed method skills | `.agents/skills/ui/01…08` (this spec applies them to our screens) |
| Inputs | [use-cases.md](use-cases.md) (UC-*), [business-analysis.md](business-analysis.md) (BR-*) |

> **For AI agents:** every screen has an ID `SCR-<AREA>-NN`, a *primary action*, required *states* and the API operations it calls. A screen is not done until all listed states are implemented. Use only the tokens in §3 (no hard-coded colours/sizes in pages). Strings come from the copy rules in §6.

---

## 1. Design principles (applied)

1. **Visual-first discovery** (marketplace pattern, Rightmove): big cover photo, price in bold, distance to *my campus* on every card.
2. **One primary action per screen** (Polaris): e.g. detail → *Contact*; filter sheet → *Show N rooms*; editor step → *Continue*.
3. **Trust is visible:** verified badge, Safety Score, last-updated date, status banner — never hidden behind taps.
4. **Thumb zone:** primary actions in the bottom third (sticky bars, FAB-style buttons); touch targets ≥ 48 dp.
5. **Recognition over recall:** active filters as chips, saved searches named automatically, campus always shown.
6. **Never a blank screen:** skeletons for loading, helpful empty states, error with *Retry*, offline banner with cached data (ADR-004).
7. **Respect the guest:** browsing, details and compare work without an account; sign-in is requested only at the moment of a protected action (opening the map is one), then the action resumes.

## 2. Information architecture & navigation

### 2.1 Bottom tabs (role-aware bottom navigation control)

| Tab (route) | Guest | Student | Landlord | Admin |
|---|---|---|---|---|
| Explore (`explore`) — list | ✓ | ✓ | ✓ | ✓ |
| Map (`map`) | ✓ (sign-in prompt) | ✓ | – | ✓ |
| Saved (`saved`) — rooms / searches | ✓ (sign-in prompt) | ✓ | – | ✓ |
| My listings (`my-listings`) | – | – | ✓ | – |
| Messages (`messages`) | ✓ (sign-in prompt) | ✓ | ✓ | ✓ |
| Moderation (`moderation`) | – | – | – | ✓ |
| Account (`account`) | ✓ (sign in / register) | ✓ | ✓ | ✓ |

Max 5 tabs visible: Landlord = Explore, My listings, Messages, Account; Admin = Explore, Map, Moderation, Messages, Account (Admin reaches *Saved* from Account). Tabs are rebuilt after sign-in/out. Landlords have no Map tab; the map button on *Explore* still opens the map.

### 2.2 Flow map

```mermaid
flowchart LR
  WELCOME[SCR-AUTH-01 Welcome / Sign in] -- browse as guest --> HOME[SCR-HOME-01 Explore]
  HOME -. campus chip .-> CAMPUS[SCR-ACC-02 Campus picker] --> HOME
  HOME --> FILTER[SCR-SRCH-01 Filters] --> HOME
  HOME --> ROOM[SCR-ROOM-01 Room detail]
  MAP[SCR-MAP-01 Map] --> SHEET[Room details sheet over the map]
  SHEET --> DIR[SCR-MAP-02 Directions]
  ROOM --> GAL[SCR-ROOM-02 Gallery] --> PANO[SCR-ROOM-03 360°]
  ROOM --> REPORT[SCR-ROOM-04 Report sheet]
  ROOM --> CHAT[SCR-CHAT-02 Conversation]
  CHAT --> REPORT
  ROOM --> CMP[SCR-CMP-01 Compare]
  ROOM -. protected action .-> AUTH[SCR-AUTH-01 Sign in] -. resume .-> ROOM
  SAVED[SCR-FAV-01 / SCR-SAVED-01] --> ROOM
  NOTI[SCR-NOTI-01 Notifications] --> ROOM
  LL[SCR-LL-01 My listings] --> EDIT[SCR-LL-02 Listing editor] --> RULES[SCR-LL-03 House rules]
  ADM[SCR-ADM-01 Moderation] --> ADMUSER[Admin User Detail]
  ADM --> ADMREP[SCR-ADM-03 Report detail]
```

### 2.3 Campus selection pattern (US01, US09 — decided with references)

References: Airbnb/Rightmove (location chip at the top of results). UniHomes/StuRents ask "which university?" first, but almost all our users study at ICTU, so a mandatory question would be a wasted step (revised 2026-11-12).
- **No onboarding step.** First launch uses **ICTU** as the campus (BR-CMP-01); results appear immediately. The campus only matters to students of the other Thái Nguyên University schools, who change it once.
- **Campus picker** (SCR-ACC-02, full-screen sheet): title "Measure distances from", ICTU listed first, other TNU campuses below with search, primary *Use this campus*. Opened from the campus chip or from *Account*.
- **Campus chip** at the top of *Explore* and *Map*: `[pin] Near ICTU v` → bottom sheet picker (SCR-ACC-02). Changing it reloads results and travel times.
- Distance labels always name the campus: "1.2 km to ICTU".
- Signed-in users: selection saved in profile (syncs); guests: on device (BR-CMP-02).

## 3. Design tokens (`Resources/Styles/Colors.xaml`, `Styles.xaml`)

Use semantic tokens only; method in `.agents/skills/ui/02-design-system`. The palette is the team's **"Navy Blue + Ocean Blue + Teal"** design system implemented in PR #22 (`Resources/Styles/Colors.xaml`, plan `.agents/plans/UI_DESIGN_SYSTEM_PLAN.md`). This document is the single source for *which pairs are allowed*; the XAML files are the single source for the values. If the two disagree, fix the XAML or open a docs PR — do not invent colours.

### 3.1 Colour (light / dark) — values from `Colors.xaml`
| Token (XAML key) | Light | Dark | Use |
|---|---|---|---|
| `ActionPrimary` | `#163A5F` (Navy) | `#3572A5` | primary buttons, active tab |
| `ActionSecondary` | `#256D85` (Ocean) | `#256D85` | secondary buttons, focus ring (`BorderFocus`) |
| `ActionAccent` | `#4CB5AE` (Teal) | `#5CE1D6` | highlights, badges, selected chips, illustrations |
| `ActionAccentSubtle` | `#E6F6F5` | `#15333A` | active filter chip fill (text: `TextBrand`) |
| `ActionDisabled` | `#E2E8F0` | `#1E293B` | disabled map button fill (text/icon: `TextSecondary`) |
| `TextBrand` | `#163A5F` | `#5CE1D6` | links, brand text |
| `SurfaceCanvas` | `#F4F7FA` | `#0B131E` | page background |
| `SurfaceCard` | `#FFFFFF` | `#162234` | cards |
| `SurfaceElevated` | `#FFFFFF` | `#22334B` | sheets, dialogs |
| `SurfaceSubtle` | `#E8EEF5` | `#1A283C` | chips, input fill |
| `SurfaceSelected` | `#EEF7F6` | `#1E3947` | selected list row, e.g. campus picker (text: `TextPrimary` / `TextSecondary`) |
| `OverlayScrimDark` | — | `#B80B131E` | scrim over full-screen media in both themes (SCR-ROOM-02/03 hint card; text stays `TextPrimaryDark`) |
| `BorderInput` | `#CBD5E1` | `#3A5273` | outlined search field border |
| `TextPlaceholder` | `#64748B` | `#94A3B8` | input placeholder and its icon, unselected radio ring (on `SurfaceCard`) |
| `TextPrimary` | `#1E293B` | `#F4F7FA` | body text, **prices** (bold, not coloured) |
| `TextSecondary` | `#475569` | `#CBD5E1` | secondary text |
| `TextMuted` | `#94A3B8` | `#64748B` | **non-essential** hints and disabled only |
| `TextInverse` | `#FFFFFF` | `#0B131E` | text on primary/secondary |
| `BorderSubtle` | `#E2E8F0` | `#273B55` | borders, dividers |
| `StatusSuccess` | `#16A34A` | `#4CB5AE` | verified badge (icon + text) |
| `StatusWarning` | `#D97706` | `#F59E0B` | pending/unavailable banners |
| `StatusDanger` | `#DC2626` | `#EF4444` | errors, destructive |
| `StatusWarningSubtle` | `#FEF3C7` | `#3B2A0A` | offline/warning banner fill (text: `StatusWarningText`) |
| `StatusDangerBorder` | `#FECACA` | `#7F1D1D` | inline error card border |
| `StatusInfo` | `#0284C7` | `#38BDF8` | info |
| `Favourite` *(to add)* | `#DC2626` | `#EF4444` | filled heart (reuse danger red) |

### 3.1.1 Allowed text/background pairs (WCAG 2.2 AA — contrast measured 2026-11-11)
| Pair | Ratio | Rule |
|---|---|---|
| `TextPrimary` on `SurfaceCanvas` / `SurfaceCard` | 13.6 : 1 | ✅ default body text |
| `TextSecondary` on white | 7.6 : 1 | ✅ |
| `TextSecondary` on `ActionDisabled` | 6.15 : 1 (light) / 9.85 : 1 (dark) | ✅ disabled map buttons |
| `TextInverse` on `ActionPrimary` (light) | 11.6 : 1 | ✅ primary button |
| `TextInverse` on `ActionSecondary` | 5.8 : 1 | ✅ secondary button |
| **`ActionPrimary` (Navy) text on `ActionAccent` (Teal)** | 4.7 : 1 | ✅ **accent button/badge text must be Navy** |
| ~~White on `ActionAccent` (light)~~ | 2.5 : 1 | ❌ **forbidden** (PR #22 `AccentButton` currently violates this) |
| ~~`ActionAccent` Teal used as text on white/canvas~~ | 2.3–2.5 : 1 | ❌ forbidden — Teal is a fill colour, not a text colour in light mode |
| `TextMuted` on white (light) | 2.6 : 1 | ⚠️ only for non-essential decoration; never for price, status, form errors or required info |
| `StatusSuccess`/`StatusWarning` as **text** on white | 3.3 / 3.2 : 1 | ⚠️ large text/icons only. For small text use darker variants `#15803D` (5.0 : 1) and `#B45309` (5.0 : 1) — add as `StatusSuccessText`/`StatusWarningText` |
| `StatusDanger` text on white | 4.8 : 1 | ✅ |
| Dark: `TextPrimary` on `SurfaceCanvas` | 17.3 : 1 | ✅ |
| Dark: `TextSecondary` on `SurfaceCard` | 10.8 : 1 | ✅ |
| Dark: `TextInverse` on `ActionAccent` | 11.7 : 1 | ✅ |
| Dark: `TextMuted` on `SurfaceCard` | 3.4 : 1 | ⚠️ non-essential only |
| Dark: `StatusDanger` on `SurfaceCard` | 4.3 : 1 | ⚠️ use for icons/large text, or lighten to ≥ `#F87171` for small text |

Icons and large text (≥ 18 pt or 14 pt bold) need ≥ 3 : 1. No gradients, no neon.

### 3.2 Typography (bundled Open Sans — full Vietnamese diacritics)
| Token | Size / weight | Use |
|---|---|---|
| `Display` | 24 / Semibold | screen titles |
| `Title` | 20 / Semibold | section titles, price on detail |
| `Headline` | 17 / Semibold | card title, price on card |
| `Body` | 15 / Regular | body |
| `Label` | 13 / Semibold | chips, buttons, badges |
| `Caption` | 12 / Regular | meta (distance, updated date) |
Line height 1.4; support OS font scaling up to 130% without truncating prices.

### 3.3 Spacing, shape, elevation
Spacing scale 4-pt: `4, 8, 12, 16, 24, 32`. Page padding 16. Card radius 12, chip radius 16 (pill), sheet radius 16 top. Elevation: cards flat with 1 px `Outline`; sheets/dialogs shadow level 2 only.

### 3.4 Iconography
Fluent System Icons (bundled `FluentSystemIcons-Regular.ttf`). Icons accompany meaning (heart, map, filter, chat, phone); no decorative icons before every line.

## 4. Global components & states

| Component | Spec |
|---|---|
| `RoomCard` | 16:10 cover (thumb), verified badge overlay top-left, [heart] top-right (48 dp hit), **price "2.5M/mo"**, title (2 lines max), `25 m² · Boarding room · 1.2 km to ICTU`, *Compare* text button. Fixed height for scroll perf. |
| `FilterChip` | removable chip `Under 3M [x]`; *Clear filters* text chip at end. |
| `StatusBanner` | full-width under header: Warning colour for `Rented`/`Unpublished` (public), `Suspended` (owner/admin views), a landlord account awaiting verification (owner), and offline; Verified colour for the verified-landlord badge. |
| `StickyContactBar` | bottom of detail: price + *Call* · *Zalo* · primary *Message*. Guest: single primary *Sign in to contact*. |
| `Skeleton` | grey blocks matching final layout; shimmer ≤ 1.2 s cycle. |
| `EmptyState` | illustration-free: icon + title + 1-line hint + one action. |
| `ErrorState` | message from errorCode map (§6) + *Retry*. |
| `OfflineBanner` | "You are offline – showing saved data" (Warning). |
| `Snackbar` | bottom, 5 s, one action (e.g. *Undo*). |
| `SignInPrompt` sheet | "Sign in to …" + *Sign in* / *Create account* / *Not now*. |

Required states for every data screen: **Loading (skeleton) · Content · Empty · Error · Offline**.

## 5. Screen catalogue

> Wireframes write icons as `[icon-name]` placeholders (e.g. `[pin]`, `[heart]`). Implement them with Fluent System Icons glyphs — never emoji (AGENTS.md §6).

Format: **Purpose · Primary action · Content · States/edge cases · API · Story**.

### SCR-ONB-01 (retired)
Retired 2026-11-12: there is no onboarding step; campus selection lives in SCR-ACC-02 (§2.3). The ID is not reused.

### SCR-AUTH-01 Sign in
Primary: *Sign in*. Content: email, password (show/hide), *Continue with Google* (outlined, all Student/Landlord users; `WebAuthenticator` + PKCE), *Forgot password?* (post-MVP: hidden), link *Create account*, *Continue as guest*. States: inline field errors; `ACCOUNT_LOCKED` shows unlock time; cancelled Google prompt returns silently; new Google user navigates to Step 2 completion. Full EN/VI localization (US15). API: `loginUser`, `loginWithGoogle`. US13.

### SCR-AUTH-02 Register & Google Sign-Up Completion
Step 1 role cards: *I am a student* / *I am a landlord*. Step 2 form (phone required for landlord, live password rules checklist, landlord pending-verification notice, mandatory Terms & Privacy checkbox with link to SCR-AUTH-03 and inline error when unchecked). For new Google users (`requiresRegistration = true`), `CompleteGoogleRegistrationPage` shows the verified Google email, editable full name, role selector (*Student* / *Landlord*), optional student code (auto-suggested for `@ictu.edu.vn`), required phone for landlord, and mandatory Terms & Privacy checkbox with link to SCR-AUTH-03. Both flows block signup until Terms & Privacy (`v1.0`) are accepted (`BR-AUTH-08`). API: `registerUser`, `loginWithGoogle`. US13.

### SCR-AUTH-03 Terms of Service & Privacy Policy
Dedicated bilingual (EN/VI) page (`TermsAndPrivacyPage`, route `auth/terms-privacy`) showing the current version (`v1.0`), Terms of Service sections (roles, verified listings, acceptable use, moderation), and Privacy Policy sections (minimal personal data per NFR-06, phone visibility gating, session storage). Opened from SCR-AUTH-02 in **accept mode** (primary *Accept & Continue* button marks the signup checkbox and returns) or from SCR-ACC-01 (*Help, terms & privacy*) in **read-only mode**. US13, BR-AUTH-08.

### SCR-AUTH-04 Verify Email (OTP)
Primary: *Verify*. Dedicated bilingual (EN/VI) page (`VerifyEmailPage`, route `verify-email`) shown after Local registration (SCR-AUTH-02) to confirm the 6-digit OTP before the `Users` account is created. Content: target email address, 6-digit numeric OTP input (paste-friendly, inline validation), primary *Verify* button with loading state, *Resend code* button with live 60 s countdown, error banner (`errorCode` map) and resend confirmation banner. Full Light/Dark token compliance and `FluentUI` icons (0 emoji). API: `verifyEmail`, `resendEmailVerification`. US13, BR-AUTH-09 (T13.11).

### SCR-HOME-01 Explore (list)
```
┌──────────────────────────────────────────┐
│ [pin] Near ICTU v              [bell] 2   │  campus chip · notifications
│ [filter] Filters (2)   Sort: Nearest v    │
│ (Under 3M x)(Boarding room x) Clear all   │  active chips
│ 128 rooms · [star] Save search            │  count always visible (US04 AC3)
│ ┌──────────────────────────────────────┐ │
│ │ [cover photo]  [check] Verified [heart]│ │
│ │ 2.5M/mo                              │ │
│ │ Private room near ICTU               │ │
│ │ 25 m² · Boarding room · 1.2 km to ICTU│ │
│ └──────────────────────────────────────┘ │
│ ...infinite scroll (20/page)...           │
│ ┌ Compare (2) ─────────── Compare now ┐  │  floating compare tray
├──────────────────────────────────────────┤
│ Explore   Map   Saved   Messages  Account │
└──────────────────────────────────────────┘
```
Primary: open a room. States: skeleton cards; empty "No rooms match – try a larger distance or *Clear filters*"; offline cached page. Pull-to-refresh. API: `searchRooms`. US01, US04, US06, US10.

### SCR-SRCH-01 Filters (bottom sheet, full height)
Content: rent range slider (0–10M, step 100k) + quick chips (*Under 1.5M*, *Under 2M*, *Under 3M*); area range (5–100 m²); room type multi-select chips; max distance segmented (*1 · 2 · 3 · 5 · 10 km*); sort radio. Sticky footer: *Clear* (text) · primary **Show 42 rooms** (live count, debounced 300 ms). API: `searchRooms` (pageSize=1 for count). US04 AC1–AC4.

### SCR-MAP-01 Map search
```
┌──────────────────────────────────────────┐
│ [pin] Near ICTU v        [filter] [list]  │
│ [pen] Draw  300 m  500 m  1 km  2 km  3 km│
│          [search] Search this area        │  after the map moves
│      (2.5M)    (1.8M)                     │  price-label pins
│   <ICTU>        (user position)           │
│ 7 rooms on the map              [locate]  │
│                © OpenStreetMap contributors
└──────────────────────────────────────────┘
Draw mode: "Draw your area. Tap to add points, drag to move them. Tap the first point to finish."
           "4 of 20 points · 2 rooms inside"   [undo] Undo  [x] Clear  [check] Show rooms
Radius:    dashed circle · "3 rooms within 500 m"  [x] Clear area  [lock] Save area
```
- **Guest:** sign-in sheet over the dimmed map (*Sign in* / *Create account* / *Back to the list*); no search and no location request (BR-AUTH-07).
- **First open when signed in:** full screen explaining location use (*Allow location* / *Not now, start at my campus*), then the system dialog (BR-LOC-01).
- The map starts at the user, otherwise at the selected campus; changing the campus chip moves the map and redraws the radius. If an area was already drawn, changing the campus clears that area, moves the map to the new campus and searches around it; while actively drawing vertices, the vertices and camera stay unchanged (UC-06 A4).
- **Moving points (US05 AC1):** a touch that starts within 24 dp of a point and moves more than 8 dp drags that point; a smaller movement stays a tap, and a drag elsewhere pans the map. A tap on an existing point adds nothing; a second finger cancels the drag. The shape turns red while it breaks a rule. *Undo* goes back one change (an added or a moved point).
- **Editing a searched area:** a drawn area shows its points, and the card says it can be dragged. The first drag opens *Edit your area*: price pins and search controls are hidden, the count follows each change, and the bar shows *Undo*, *Cancel* and *Done* (disabled while the area is invalid). *Done* searches the new area; *Cancel* or *Back* restores the old area and results. Points cannot be dragged while a card, sheet, list or directions are open. An empty drawn area also says its points can be dragged. Quick radius areas have no points.
- **Pins:** each room shows its short price (§6). Pins that would overlap at the current zoom share a count bubble; tapping it zooms in, and rooms closer than 20 m to each other are listed instead.
- **Pin tap:** preview card at the bottom (photo, price, title, area · type, distance to campus, verified; primary *Directions*, locked *Save*, *Share*). The card uses the search result only (`BR-SRCH-07`), so travel times appear in the sheet.
- **Card tap or drag up:** details sheet over the map, half then full height, without a page change. Half: drag handle is an accessible expand button (≥ 48 dp, TalkBack label), title, rent, deposit, verified, area · type, distance, actions (*Directions*, *Save · soon* locked, *Share*, *Contact*) and photos. Full: header has Back/collapse, title, *Directions* icon button and *Share* icon button, followed by the SCR-ROOM-01 content with its contact bar, over the tab bar. Closing returns to the same map position; *Back* closes one layer at a time (full → half → card → map).
- **List:** the list button shows the same results; choosing a room moves the map to it and opens its half sheet. When the visible area is larger than 100 km² and cannot be searched, the list displays *"Zoom in to search"* instead of *"0 rooms"* / empty-area suggestions. *"Showing the 200 nearest rooms. Zoom in to see more."* appears only when results are truncated and viewing the full result list — not when listing rooms at a single location.
- Disabled map buttons (*Zoom in to search*, *Undo*, *Clear*, *Show rooms*) use `ActionDisabled` fill with `TextSecondary` text/icons and no shadow; the map credit caption uses `TextSecondary`.
- Sort comes from the filter sheet (`distance`, `price_asc`, `price_desc`; `newest` is sent as `distance`); the list view shows that order. *Save area* is shown locked until saved searches ship (UC-07).
- **States:** loading "Finding rooms…"; truncated "Showing the 200 nearest rooms. Zoom in to see more."; invalid area ("Use 3 to 20 points." / "Edges can't cross." / "This area is larger than 100 km².") with *Show rooms* disabled; empty "No rooms here yet" + *Clear area*; offline banner + *Retry*, drawn area kept; location off banner + *Turn on*; no rooms around the user: "No rooms near you yet" + *Show rooms around ICTU* / change campus; visible area above 100 km²: *Search this area* disabled, "Zoom in to search".
- API: `searchRoomsInArea`, `createSavedSearch`. US05. Tasks: T05.1 (map, drawing, radius, location, states), T05.3 (pins, preview, sheet, list, saved areas), T05.4 (directions and map interactions).

### SCR-MAP-02 Directions (team addition, task T05.4)
- Rendered as states directly on `MapPage` (no separate Shell route), hiding map search controls, pins and the bottom tab bar while active; map taps do nothing.
- **Preview:** top from/to bar (Back, origin *"Your location"* or selected campus, room title), *Motorbike* (est.) and *Walking* mode chips with durations, outlined route line + destination pin + user location dot, bottom sheet with duration, distance, route summary (*"via X and Y"* from the 2 longest named segments), motorbike estimate note, *Start* (disabled when no precise location) and *Steps*.
- **Navigating:** top guidance banner (maneuver icon, distance to turn, instruction; dark sub-bar *"Then <icon> <next instruction>"*), user heading arrow + traversed path in muted grey + remaining route in teal/ocean, *Re-centre* button when panned away from following, bottom bar with remaining duration, distance, arrival time, *All steps* button and *End*.
- **Steps sheet:** list of all turn-by-turn steps with distance and duration per step.
- **Back behaviour:** steps sheet open → closes steps sheet; navigating → returns to preview; preview → returns to the previous card or sheet state, preserving the drawn area, radius and search results.
- **States:** loading route; preview; navigating; off-route rerouting (*"Off route, finding a new one…"* — keeps existing route if reroute fails); arrived (within 30 m); no location or coarse location only (preview from selected campus + *Turn on precise location*, *Start* disabled); routing unavailable or > 50 km straight-line fallback (*"Can't get directions now. X km in a straight line."*); offline/error + *Retry*; rate-limited (`429 RATE_LIMITED`).
- Shows the attribution `"© openrouteservice.org by HeiGIT | Map data © OpenStreetMap contributors"` above bottom panels so it is always visible.
- API: `getRoomDirections` (added to `openapi.yaml` in T05.4). US05; UC-18; BR-DIR-01..04, BR-LOC-02.

### SCR-ROOM-01 Room detail
Order (inverted pyramid, US11 AC2 rules before contact):
1. Gallery header (swipe, `1/12`, 360° badge) — placeholder if none.
2. `StatusBanner` if not Available; *Updated 3 days ago* (US02 AC2).
3. Title, **price/month** and deposit in the short form of §6, verified badge, [heart], share, [more] (Report).
4. Key facts row: area · room type · max occupants · furnishing · available from.
5. **Monthly costs**: rent, electricity ₫/kWh, water, internet, parking, other → "Estimated ~2.9M/mo".
6. Amenities (grid, first 8 + *See all*).
7. **Safety**: Safety Score `4/5 · Verified` + checklist.
8. **House rules** (quiet hours, guests, cooking, parking, other) — always expanded summary (US11).
9. Location: a read-only OpenStreetMap preview (`RoomMap` `Preview` mode, ADR-014) with the room's price pin and *© OpenStreetMap contributors* always visible, above the address. A vertical swipe on it scrolls the page; a tap opens the Map tab at the room (guests see the sign-in sheet; inside the Map tab's room sheet it returns to the map and the room's card). **Getting to ICTU**: [motorbike] 8 mins · [bus] ~19 mins (est.) · [walk] 25 mins; fallback text (US09).
10. Landlord block: name, *Verified*, member since, and *Report landlord* action (hidden for the listing's own landlord; also shown beside *Report this listing* when unavailable — US18 AC1–AC2).
11. If unavailable: **Similar rooms** carousel (US02 AC3).
12. `StickyContactBar` (disabled when unavailable).
States: header renders from card data instantly; sections skeleton; 404 → "Listing does not exist". First contact tap → house-rules summary sheet (BR-HR-03). API: `getRoomDetail`, `getSimilarRooms`, `getRoomTravelTimes`. US02, US03, US09, US11.

### SCR-ROOM-02 Gallery · SCR-ROOM-03 360° viewer
Full-screen viewer that follows the app light/dark theme, swipe, pinch-zoom, counter; panorama: drag + gyro toggle, *Close*. Progressive thumb→medium. US03.

### SCR-ROOM-04 Report sheet
Dual-mode sheet for reporting a **listing** (`report?roomId=`, US12) or a **user** (`report-user?targetType=User&userId=&conversationId=`, US18, US20). User mode displays a compact target summary card (initials, name, role when supplied), a transparent chat-context notice when opened from a conversation (`BR-CHT-02`, up to 10 recent messages attached via `conversationId`), user-scoped reason radio list (BR-RPT-01), note field (required for *Other*), primary *Send report*, confirmation state "Thank you…" with *View my reports* CTA (`my-reports?reportId=`) and *Done*, guest sign-in prompt with return route (BR-AUTH-07), and self-report guard (BR-RPT-06). API: `reportRoom`, `reportUser`. US12, US18, US20.

### SCR-FAV-01 Saved › Rooms
Segmented control *Rooms | Searches*. Cards show current price & availability (unavailable greyed with label). Swipe or [heart] to remove → snackbar *Removed from saved · Undo* (5 s). Empty: "Tap the heart icon to save rooms you like". API: `listMyFavourites`, `removeFavourite`. US06.

### SCR-SAVED-01 Saved › Searches & alerts
Row: name, summary ("< 3M · Boarding room · ≤ 2 km · Drawn area"), alert switch with states *On / Paused / Off*, [more] (Rename, Delete). Tap → runs search in Explore/Map. API: saved-search ops. US05 AC4, US07.

### SCR-NOTI-01 Notifications
List grouped *Today / Earlier*; unread dot; tap deep-links; *Mark all as read*. API: `listMyNotifications`, `markNotificationsRead`. US07.

### SCR-CMP-01 Compare
Pinned sticky room header (up to 3 rooms with cover, title, unavailable badge, and 48 dp *Remove* hit target; 2 rooms fit screen without horizontal scroll, 3 rooms scroll horizontally in sync with the matrix), top *Key differences* real-value insights card (per-available-room factual strengths: monthly cost/rent, cost per m², move-in cost, distance to campus, area, exclusive/extra amenities, verified safety + incomplete-utility caution), *Differences only* toggle chip, sectioned matrix (`BR-CPR-02` + `BR-CPR-04` value metrics, collapsible utility cost breakdown, inline `+/−` deltas, differing amenities sorted ahead of shared amenities, `SubText` and *Best Value* rendered independently without masking each other), and primary *Share as image* exporting the full table + insights as PNG (`BR-CPR-03`). Empty (<2 rooms): "Add at least 2 rooms to compare". API: `compareRooms`. US10.

### SCR-CHAT-01 Conversations · SCR-CHAT-02 Conversation
List: listing thumb, other party name, last message, time, unread badge. Conversation: header with back, avatar, name/role, and a top-right flag button to report the other participant (hidden for self or Admin, opens SCR-ROOM-04 user mode with `conversationId` attached — US18 AC1–AC2, US20 AC2, BR-CHT-02), pinned listing card (tap → detail), bubbles (mine right / Primary), status *Sending / Sent / Not sent · Retry*, date separators, composer with send button (disabled when empty), load older on scroll top. Landlord sees the student's name only (no phone). API: chat ops + hub. US14, US18, US20.

### SCR-ACC-01 Account · SCR-ACC-02 Campus picker · SCR-ACC-03 Language · SCR-ACC-04 My Reports
Account: profile, role badge, landlord verification status, *Campus*, *Language* (shows current: "English" / "Tiếng Việt"), *Personal details*, *Saved searches*, *Notifications*, *My reports* (signed-in only, opens `SCR-ACC-04`), *Help, terms & privacy* (opens SCR-AUTH-03 in read-only mode), notification settings (push on/off), *Sign out*. Guest: sign-in/register CTAs plus *Campus*, *Language* and *Help, terms & privacy* rows. API: `getCurrentUser`, `updateMyProfile`. US13, US18.
Language (SCR-ACC-03): bottom sheet titled "Language / Ngôn ngữ" (always bilingual so a user who picked the wrong language can find it), two radio rows each written in its own language — *English*, *Tiếng Việt* — current one checked; selecting applies immediately and closes the sheet. API: `updateMyProfile { preferredLanguage }` when signed in. US15, UC-25.
My Reports (SCR-ACC-04, route `my-reports` / `my-reports?reportId=`): signed-in report history ordered newest first, with server-side status (*All · Open · Action taken · Dismissed*) and type (*All types · Listing · User*) filter chips, pull-to-refresh, infinite pagination, and distinct empty vs filtered-empty (*Clear filters*) states. Each inline card displays type pill, status pill, target summary, localized reason, submitted timestamp, reporter's note (when present), highlighted *Admin response* box with resolution note & resolved timestamp when resolved, and a *View listing* action on Listing reports; deep-links from `ReportResolved` notifications (`targetType = Report`) highlight the matching report card. API: `listMyReports`. US18 AC3–AC4, UC-26.

### SCR-LL-01 My listings (landlord)
Header counts/filter chips use the effective statuses: *Available*, *Rented*, *Unpublished*, *Suspended*. Card shows status badge, views placeholder (post-MVP), and actions per state (`BR-LST-04`): *Edit*, *Mark rented*/*Mark available*, *Unpublish*/*Republish*; no *Resubmit* action. The suspended reason (`StatusReason`) is visible on the card. Legacy `PendingReview`/`Rejected` rows become *Unpublished* after the T08.11 migration (not auto-published). Unverified landlord: banner + disabled *Post listing*. Primary FAB-style *+ Post listing*. API: `listMyListings` + transitions. US08.

### SCR-LL-02 Listing editor (wizard, 4 steps + review)
Progress `1/4`. **Photos** (grid, per-photo upload progress, drag to reorder, mark 360°, min 3 indicator) → **Details** (numeric keypad for money with live "2,500,000 ₫" formatting) → **Location** (searchable Province → Ward → optional Hamlet/Street selectors plus the free address detail and the map; `RoomMap` `PinPicker` mode: a gesture that starts on the map never scrolls the form, and the tile credit stays visible; tap, drag or center the pin (starting at campus), and the pin camera/selection survives Back/Edit, language switch and draft restore) → **Amenities & safety** (chips, utilities) → **Review** → primary *Publish listing* (Vietnamese: *Đăng tin*). Completion shows the listing is published publicly (not submitted for review). Sticky *Continue* in thumb zone; draft autosave on device. Validation inline per BR-LST-01. API: `uploadPhoto`, `createListing`/`updateListing`. US08.

### SCR-LL-03 House rules editor
Time pickers (quiet hours, curfew), policy segmented controls, parking text, flags, other rules; *Save* creates a version; *History* list. API: `updateHouseRules`, `listHouseRulesVersions`. US11 AC3.

### SCR-ADM-01 Moderation hub · SCR-ADM-03 Report detail
Hub segmented *Users · Reports (n)* (listing approval queues *Listings* / *Changes* and *SCR-ADM-02* are retired; verified landlords publish directly and moderation happens post-publish via *Reports*). **Users** merges pending-landlord verification (*UC-40*) and user account management (*UC-45*): search, role/status filters (including *Pending landlord*), inline *Call* / *Approve* / *Reject* (reason required) on pending landlords, and tap to open *Admin User Detail* (`admin/user`) for full inspection and *Lock* / *Unlock*. **Reports** (*UC-42*, US20 AC1): unified Listing & User reports queue (`listReports`) with 3 horizontal 48 dp filter chip rows — *Status* (default *Open*, plus *Action taken*, *Dismissed*, *All* + *Reset*), *Target type* (*All · Listing · User*), and target-scoped *Reason* — while the header KPI tile always reflects the global open-report count; high-priority pinned first; cards show target type, status, reason, chat-context and enforcement pills; tap → *SCR-ADM-03* (`admin/report?reportId=`). **Report detail (`SCR-ADM-03`, US20 AC2–AC4)** loads `getReportDetail` (strong `ETag`) with `openReportsCount`, account-wide `violationHistoryCount`, full Listing + Landlord or Target User context (drill-down to `RoomDetail` / `AdminUserDetail` and quick *Call*), reporter note, chronological `chatSnippet` (distinguishing reported user vs reporter, with room link), read-only *Resolution summary* for resolved reports, and for `Open` reports: *Dismiss* (optional note) or *Take action* with target-scoped enforcement (*Suspend listing* [≥ 5 chars, `BR-LST-04`] / *Warn landlord* on Listing; *Warn user* / *Lock user account* on User), inline destructive impact warning + destructive CTA button, `412`/`409` concurrency banner with auto-reload, and post-resolve toast + back navigation. API: admin ops. US12, US13, US19, US20.

### SCR-AI-01 Role-Aware AI Assistant (US17)
- **Persistent entry point (AC1):** Floating Action Button (≥ 48 dp, Fluent System Icons glyph, zero emoji) positioned above `BottomNavBarControl` (bottom-right, safe-area inset) on primary tabs; opens dedicated Shell route `AppRoutes.Assistant`.
- **Header:** Back button, title (*AI Assistant* / *Trợ lý AI*), role pill (`Guest` / `Student` / `Landlord` / `Admin`), and *New chat* action (for signed-in users with SQLite history).
- **Body:** Scrollable message stream (`x:DataType` DataTemplates) supporting user bubbles, assistant bubbles, **Quick-prompt chips** tailored to the current role, and inline **Confirmation Cards** (AC5: action title, target summary, field-level `old → new` preview, status badge `Pending`/`Confirmed`/`Cancelled`/`Expired`, ≥ 48 dp *Confirm* and *Cancel* buttons disabled while submitting).
- **States:** Loading typing indicator, Empty welcome with role quick-prompts, Offline banner (`IConnectivity`), and graceful LLM fallback banner (`AI_PROVIDER_UNAVAILABLE` / `AI_QUOTA_EXCEEDED`), all localized in `AppResources.resx` and `AppResources.vi.resx` (US15) using light/dark design tokens. API: `sendAssistantMessage`, `listAssistantConversations`, `getAssistantConversationMessages`, `confirmAssistantAction`, `cancelAssistantAction`. US17.

## 6. Content & formatting rules (en-US, vi-VN)

| Item | Rule | English (en-US) | Tiếng Việt (vi-VN) |
|---|---|---|---|
| Short price (room card, detail header and sticky bar, similar rooms, compare card, estimated total) | million, or thousand under 1M; up to 3 decimals, no trailing zeros. Only whole thousands are shortened; any other amount is written in full, never rounded | `2.5M/mo`, `2.95M/mo`, `950k/mo`, `2,454,321 ₫/mo` | `2,5 tr/tháng`, `2,95 tr/tháng`, `950k/tháng`, `2.454.321 ₫/tháng` |
| Deposit under the price | same short form; English names the currency | `Deposit 2.4M VND`, `Deposit 2,454,321 VND` | `Tiền cọc 2,4 tr`, `Tiền cọc 2.454.321 ₫` |
| Monthly costs, forms, shared text | full VND, culture thousands separator | `2,500,000 ₫`, `3,500 ₫ / kWh` | `2.500.000 ₫`, `3.500 ₫ / kWh` |
| Area | `m²` | `25 m²` | `25 m²` |
| Distance to campus (straight line, `BR-SRCH-03`) | km with 1 decimal, also under 1 km; `< 0.1 km` when it rounds to zero | `1.2 km to ICTU`, `0.9 km to ICTU`, `< 0.1 km to ICTU` | `1,2 km tới ICTU`, `0,9 km tới ICTU`, `< 0,1 km tới ICTU` |
| Route distance (US09) | metres under 1 km, otherwise km with 1 decimal | `850 m`, `1.4 km` | `850 m`, `1,4 km` |
| Duration | minutes, `~` for estimates | `8 mins`, `~19 mins (est.)` | `8 phút`, `~19 phút (ước tính)` |
| Dates | relative ≤ 7 days, else absolute | `3 days ago`, `15 Nov 2026` | `3 ngày trước`, `15/11/2026` |

Formatting always uses the **current UI culture** (`CultureInfo.CurrentCulture`), never a hard-coded separator.
| Tone | friendly, concise | "You saved this room" |
| Localisation | every user-facing string exists in `Resources/Strings/AppResources.resx` (en-US, fallback) **and** `AppResources.vi.resx` (vi-VN), including the `errorCode` map and enum labels (`RoomType_BoardingRoom`, `Amenity_Wifi`…). XAML binds through a localization source that raises change notifications (not `x:Static`) so an in-app switch re-renders open pages (US15). Vietnamese text is ~20–30 % longer: labels must wrap, never truncate buttons | `{Binding [SignIn], Source={x:Static loc:LocalizedStrings.Instance}}` |
| Proper nouns | campus names, addresses and people names stay in Vietnamese with diacritics | `Trường Đại học Công nghệ Thông tin và Truyền thông` |

`errorCode` → message map (client `Resources/Strings`): `VALIDATION_FAILED` "Please check the values you entered." · `INVALID_SORT_OPTION` "That sort option is not supported." · `INVALID_PRICE_RANGE` "The price range is not valid." · `INVALID_AREA_RANGE` "The area range is not valid." · `INVALID_DISTANCE_RANGE` "The distance filter is not valid." · `CAMPUS_NOT_FOUND` "That campus could not be found." · `INVALID_STATE_TRANSITION` "This action is not allowed in the current state." · `INVALID_CREDENTIALS` "Invalid email or password." · `ACCOUNT_LOCKED` "Your account is temporarily locked, please try again in {time}." · `INVALID_VERIFICATION_CODE` "The verification code is incorrect." · `VERIFICATION_CODE_EXPIRED` "The verification code has expired. Please request a new code." · `VERIFICATION_TOO_MANY_ATTEMPTS` "Too many incorrect attempts. Please request a new code." · `VERIFICATION_COOLDOWN` "Please wait before requesting another verification code." · `EMAIL_DELIVERY_FAILED` "Could not send the verification email. Please try again shortly." · `EMAIL_TAKEN` "This email address is already in use." · `LANDLORD_NOT_APPROVED` "Landlord account is pending approval." · `ROOM_NOT_FOUND` "Listing does not exist." · `LISTING_NOT_AVAILABLE` "Room is no longer available." · `ALREADY_REPORTED` "You have already reported this listing." · `LIMIT_EXCEEDED` "Limit reached." · `CONCURRENCY_CONFLICT`/`ETAG_MISMATCH` "Data has changed, please refresh." · `RATE_LIMITED` "Too many requests, please try again shortly." · network "No internet connection." · fallback "An unexpected error occurred, please try again.".

Vietnamese (`AppResources.vi.resx`): `VALIDATION_FAILED` "Vui lòng kiểm tra lại các giá trị đã nhập." · `INVALID_SORT_OPTION` "Kiểu sắp xếp này không được hỗ trợ." · `INVALID_PRICE_RANGE` "Khoảng giá không hợp lệ." · `INVALID_AREA_RANGE` "Khoảng diện tích không hợp lệ." · `INVALID_DISTANCE_RANGE` "Bộ lọc khoảng cách không hợp lệ." · `CAMPUS_NOT_FOUND` "Không tìm thấy cơ sở này." · `INVALID_STATE_TRANSITION` "Thao tác này không hợp lệ ở trạng thái hiện tại." · `INVALID_CREDENTIALS` "Email hoặc mật khẩu không đúng." · `ACCOUNT_LOCKED` "Tài khoản tạm thời bị khoá, vui lòng thử lại sau {time}." · `INVALID_VERIFICATION_CODE` "Mã xác thực không đúng." · `VERIFICATION_CODE_EXPIRED` "Mã xác thực đã hết hạn. Vui lòng yêu cầu mã mới." · `VERIFICATION_TOO_MANY_ATTEMPTS` "Bạn đã nhập sai quá nhiều lần. Vui lòng yêu cầu mã mới." · `VERIFICATION_COOLDOWN` "Vui lòng chờ trước khi gửi lại mã xác thực." · `EMAIL_DELIVERY_FAILED` "Không thể gửi email xác thực. Vui lòng thử lại sau." · `EMAIL_TAKEN` "Email này đã được sử dụng." · `LANDLORD_NOT_APPROVED` "Tài khoản chủ trọ đang chờ duyệt." · `ROOM_NOT_FOUND` "Tin đăng không tồn tại." · `LISTING_NOT_AVAILABLE` "Phòng không còn trống." · `ALREADY_REPORTED` "Bạn đã báo cáo tin đăng này." · `LIMIT_EXCEEDED` "Đã đạt giới hạn." · `CONCURRENCY_CONFLICT`/`ETAG_MISMATCH` "Dữ liệu đã thay đổi, vui lòng tải lại." · `RATE_LIMITED` "Quá nhiều yêu cầu, vui lòng thử lại sau ít phút." · network "Không có kết nối mạng." · fallback "Đã có lỗi xảy ra, vui lòng thử lại.".

## 7. Accessibility & interaction

- `SemanticProperties.Description` on icon-only buttons (heart, share, filter); headings use `SemanticProperties.HeadingLevel`.
- Do not rely on colour alone (status banners include text; best-value cell includes "Best Value").
- Motion: 150–250 ms ease-out; respect reduced motion (no shimmer when animations disabled).
- Gestures always have a visible alternative (swipe-to-remove favourite ↔ heart button).
- Keyboard: numeric keypads for money/area; `ReturnType=Next` through forms.

## 8. Acceptance checklist per screen (for UI PRs)

- [ ] Matches screen spec order and primary action; tokens only.
- [ ] Loading / Empty / Error / Offline states implemented.
- [ ] `x:DataType` on page and every `DataTemplate`.
- [ ] Every string in both `AppResources.resx` and `AppResources.vi.resx`, formatted per §6 for the current culture; errors via `errorCode` map; screen checked in **both** languages (no truncation).
- [ ] Touch targets ≥ 48 dp; contrast AA; semantic descriptions.
- [ ] Protected actions trigger `SignInPrompt` and resume after login.
