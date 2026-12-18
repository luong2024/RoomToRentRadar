# Use Cases — RoomToRentRadar

<!--
CONTEXT NOTE (2026-11-12): every E* flow needs a test (AGENTS.md §6). §4 traceability matrix is machine-checked against
openapi.yaml operationIds, BR-* and SCR-* ids — keep it complete when adding a story (US15 → UC-25, SCR-ACC-03).
SCR-ONB-01 was retired on 2026-11-12 (no onboarding step; campus = ICTU by default, changed via SCR-ACC-02).
- 2026-12-15: US15 §3.6 (UC-53..UC-57) and §4 rows reference the proposed payment contract staged in
  docs/api/openapi.payment.proposed.yaml (ADR-016).
-->

| Field | Value |
|---|---|
| Status | Draft v1.0 — 2026-11-11 |
| Inputs | [prd.md](prd.md) (stories & AC), [business-analysis.md](business-analysis.md) (rules `BR-*`) |
| Outputs used by | [ui-ux-spec.md](ui-ux-spec.md) (screens `SCR-*`), [api/openapi.yaml](api/openapi.yaml) (`operationId`) |

> **For AI agents:** to implement a story, find its row in §4 *Traceability matrix*, then read the referenced UC (flows & errors), the `BR-*` rules, the screen spec and the API operation. Error flows (`E*`) are mandatory test cases (GUARDRAILS 1.5.5 negative testing).

---

## 1. Actors

| Actor | Type | Description |
|---|---|---|
| Guest | Primary | Anonymous user. Can browse, search, view details (no phone), compare. Opening the map asks to sign in. |
| Student | Primary | Signed-in `Student` (local or ICTU SSO). Guest capabilities + map and directions, favourites, saved searches/alerts, contact, chat, report. |
| Landlord | Primary | Signed-in `Landlord`. **Unverified**: profile only. **Verified**: manage listings, reply to chats. |
| Admin | Primary | Moderation of landlords/users and listing/user reports; audit logs. Has every Student permission too. |
| Scheduler | Secondary (system) | Background jobs inside the API (alert matcher, photo cleanup). |
| Routing service | Secondary (external) | OpenRouteService — travel time and directions. |
| Push service | Secondary (external) | Firebase Cloud Messaging. |
| ICTU SSO | Secondary (external) | OIDC identity provider for `@ictu.edu.vn`. |
| Map library | Secondary (device) | Mapsui, drawing OpenStreetMap tiles (ADR-006). |
| Tile server | Secondary (external) | OpenStreetMap tile server. |
| Location service | Secondary (device) | Android location, with the user's permission. |
| SePay Payment Gateway | Secondary (external) | SePay Payment Gateway Sandbox — hosted checkout form POST, IPN webhook (X-Secret-Key) and order-detail lookup for US15 (ADR-016). |

```mermaid
flowchart LR
  G([Guest]) --- UC01[UC-01 Browse] & UC03[UC-03 Details] & UC05[UC-05 Filter] & UC13[UC-13 Compare]
  S([Student]) --- UC06[UC-06 Map area] & UC18[UC-18 Directions] & UC10[UC-10 Favourites] & UC07[UC-07 Saved search] & UC08[UC-08 Alerts] & UC15[UC-15 Report] & UC17[UC-17 Chat]
  L([Landlord]) --- UC30[UC-30 Create listing] & UC32[UC-32 Edit listing] & UC34[UC-34 House rules] & UC17
  A([Admin]) --- UC40[UC-40 Approve/reject landlord] & UC45[UC-45 Manage users] & UC42[UC-42 Resolve report]
  SCH([Scheduler]) --- UC09[UC-09 Deliver alert]
  S -.inherits.-> G
```

## 2. Use case template

Each UC: **Actor · Story/AC · Preconditions · Main flow · Alternatives (A) · Errors (E) · Postconditions · Rules**. Error HTTP codes follow [system-architecture.md §7.2](system-architecture.md#72-error-model).

---

## 3. Use cases

### 3.1 Discovery & search

#### UC-01 Browse verified rooms near campus
- **Actor:** Guest/Student · **Story:** US01 AC1–AC4
- **Pre:** selected campus known (default ICTU).
- **Main:** 1) User opens *Explore* (SCR-HOME-01). 2) App shows cached first page instantly (if any) and requests `searchRooms` with `campusId`, `sort=distance`, `pageNumber=1`. 3) System returns Available + verified listings with distance (BR-LST-06, BR-SRCH-03). 4) App renders cards (cover, title, rent, area, distance, verified badge, [heart]). 5) On scroll near end, app requests the next page.
- **A1:** user changes campus via chip → UC-02 → list reloads from page 1.
- **A2:** offline → cached page + banner "You are offline"; infinite scroll disabled.
- **E1:** server error → error state with *Retry*. **E2:** zero results → empty state suggesting increasing distance/clearing filters.
- **Post:** none (read-only). **Rules:** BR-CMP-03, BR-SRCH-03..05.

#### UC-02 Select campus
- **Actor:** Guest/Student · **Story:** US01 AC1, US09 AC2
- **Main:** 0) First launch uses ICTU as the campus with no question asked (BR-CMP-01). 1) User taps the campus chip on Explore/Map or *Campus* in Account → campus picker (SCR-ACC-02). 2) User picks a campus from `listCampuses`. 3) Guest → saved on device; signed-in → `updateMyProfile { selectedCampusId }`.
- **A1:** user signs in later → device choice is uploaded if profile has none; profile wins otherwise.
- **Rules:** BR-CMP-01..03.

#### UC-03 View room details
- **Actor:** Guest/Student · **Story:** US02 AC1–AC4, US11 AC1–AC2
- **Main:** 1) User taps a card/pin/favourite/alert. 2) App shows header from the card data immediately, requests `getRoomDetail` (campusId). 3) Screen shows gallery, title, rent, status, last-updated, key facts, monthly cost breakdown, amenities, Safety Score, house rules, location map, travel time (UC-12), landlord block, sticky contact bar.
- **A1 Guest:** landlord phone is `null`; contact bar shows "Sign in to contact" → UC-21 → returns to detail.
- **A2 Unavailable** (`Rented`/`Unpublished`, BR-LST-04a): banner "This room is no longer available", contact disabled, section "Similar rooms" from `getSimilarRooms` (BR-LST-10).
- **E1:** listing not found / `Suspended` / legacy `PendingReview`/`Rejected` for non-owner/non-admin → `404` → "Listing does not exist" + back.
- **Rules:** BR-AUTH-07, BR-LST-03, -06, -08, -09, -10, BR-HR-01, -03, BR-CNT-01.

#### UC-04 View gallery & 360°
- **Actor:** Guest/Student · **Story:** US03 AC1–AC4
- **Main:** 1) User taps gallery → full-screen swipe gallery (SCR-ROOM-02) loading `thumb` then `medium`. 2) Panorama items show a "360°" badge; tap opens viewer (SCR-ROOM-03) with drag/gyro.
- **A1:** no photos → placeholder image. **A2:** panorama viewer fails to load → show flat image + toast.
- **Rules:** BR-MED-01, -04, -05.

#### UC-05 Search with filters
- **Actor:** Guest/Student · **Story:** US04 AC1–AC4
- **Main:** 1) User taps *Filters* → filter sheet (SCR-SRCH-01) with live result count. 2) User sets rent/area range, room types, max distance, sort. 3) App calls `searchRooms` (debounced 300 ms) and shows count. 4) *Show N rooms* applies; active filters show as removable chips + count above the list.
- **A1:** remove a chip → re-query. **A2:** *Clear filters* → defaults (BR-SRCH-06).
- **E1:** invalid range is prevented client-side; server `400` shows inline message.
- **Rules:** BR-SRCH-01..06.

#### UC-06 Draw an area on the map
- **Actor:** Student, Admin (landlords can open the map from *Explore*) · **Story:** US05 AC1–AC3
- **Pre:** signed in; selected campus known (default ICTU).
- **Main:** 1) First time only: a screen explains why location helps, then the system dialog asks for it (BR-LOC-01). 2) *Map* (SCR-MAP-01) opens at the user's position, otherwise at the selected campus, and searches the visible area. 3) The user narrows the area: *Draw* (tap 3–20 points, the polygon renders live; tap the first point or *Show rooms*), a quick radius around the campus (BR-SRCH-09), or moves the map and taps *Search this area* (BR-SRCH-10). 4) App calls `searchRoomsInArea` with the polygon + filters + sort (`newest` is sent as `distance`). 5) Pins show price labels; tapping a pin shows a preview card (cover, rent, area, distance); tapping the card opens the room details (UC-03) in a sheet over the map. 6) The list view shows the same results in the selected order.
- **A0:** guest opens *Map* → sign-in sheet; after signing in they return to the map (BR-AUTH-07). **A1:** *Clear area* → back to the visible-area results. **A2:** location refused or off → map at the campus; the locate button asks again or opens the system settings. **A3:** no rooms around the user → card "Show rooms around {campus}". **A4:** campus changed → map and radius follow the new campus. **A5:** dragging a point of a drawn area moves it. While drawing, the shape changes at once. After *Show rooms*, the first drag opens editing (*Undo*, *Cancel*, *Done*): *Done* searches the new area, *Cancel* or *Back* keeps the old one without a new search; the E1 rules apply and block *Done*. Quick radius areas cannot be edited.
- **E1:** < 3 points, self-intersecting or > 100 km² → "Invalid area" with the reason (client) / `400` (server). **E2:** > 200 results → server returns 200 nearest + `truncated = true` → hint "Zoom in to see more". **E3:** offline → banner, the drawn area is kept, *Retry*.
- **Rules:** BR-AUTH-07, BR-LOC-01..02, BR-SRCH-04, -07, -09, -10.

#### UC-07 Save a search (named area / filters)
- **Actor:** Student · **Story:** US05 AC4, US07 AC1
- **Main:** 1) From list or map, user taps *Save search*. 2) Sheet: name (prefilled e.g. "Near ICTU < 2M"), toggle *Get alerts*. 3) App calls `createSavedSearch` with current filters + polygon. 4) Appears in *Saved › Searches* (SCR-SAVED-01); tapping re-runs it.
- **A1:** Guest → sign-in prompt, then resumes. **A2:** alert toggle on & notification permission not granted → ask OS permission; if denied keep alert but inbox only (BR-ALR-06).
- **E1:** 11th saved search → `409` "Maximum 10 saved searches". **E2:** duplicate name → `409`.
- **Rules:** BR-SRCH-08, BR-ALR-01.

#### UC-08 Manage alerts
- **Actor:** Student · **Story:** US07 AC1, AC3
- **Main:** in SCR-SAVED-01 the user switches alert `Active`/`Paused`/`Off` (`setSavedSearchAlert`) or deletes the saved search (`deleteSavedSearch`).
- **Rules:** BR-ALR-01.

#### UC-09 Deliver new-listing alert (system)
- **Actor:** Scheduler · **Story:** US07 AC2, AC4
- **Trigger:** `UC-30` creates a listing directly as `Available` (or `UC-33` republishes a migrated legacy listing with `PublishedAtUtc == null` for the first time) → domain event `ListingPublished`; plus sweep every 5 min.
- **Main:** 1) Matcher loads saved searches with alert `Active`. 2) For each match (filters + polygon + distance to that search's campus) not yet alerted (BR-ALR-05): 3) if today's push count < 3 → send FCM to all user devices; 4) always write inbox notification + alert log.
- **A1:** no device token → inbox only. **A2:** FCM returns invalid token → delete token.
- **E1:** FCM outage → retry with backoff up to 10 min, then inbox only.
- **Post:** `SavedSearchAlertLogs` row per (search, room). **Rules:** BR-ALR-02..06.

#### UC-10 Add / remove favourite
- **Actor:** Student · **Story:** US06 AC1, AC2, AC4
- **Main:** 1) Tap [heart-outline] on card/detail → optimistic fill → `addFavourite` (PUT, idempotent). 2) Tap [heart] → optimistic clear → snackbar *Removed from saved · Undo* 5 s → then `removeFavourite`.
- **A1:** *Undo* within 5 s → restore, no API call (BR-FAV-03). **A2:** Guest → sign-in prompt, resume action after login. **A3:** offline → queued operation replayed when online.
- **E1:** API failure → revert icon + toast. **E2:** 201st favourite → `409`.
- **Rules:** BR-FAV-01..03.

#### UC-11 View favourites
- **Actor:** Student · **Story:** US06 AC2, AC3
- **Main:** *Saved › Rooms* lists favourites (`listMyFavourites`) with current rent and availability; unavailable ones greyed; actions: open detail, add to compare, remove.
- **Rules:** BR-FAV-04.

#### UC-12 View travel time to campus
- **Actor:** Guest/Student · **Story:** US09 AC1–AC3
- **Main:** detail requests `getRoomTravelTimes(roomId, campusId)`; shows distance + duration for Motorbike, Bus (est.), Walking.
- **A1:** routing unavailable → `isFallback = true` → "Straight-line distance: 1.2 km".
- **Rules:** BR-TRV-01..04.

#### UC-13 Compare rooms
- **Actor:** Guest/Student · **Story:** US10 AC1, AC2
- **Main:** 1) *Compare* on card/detail/favourite adds to device tray (badge on floating bar). 2) With ≥ 2 rooms, *Compare now* opens SCR-CMP-01 → `compareRooms(ids, campusId)`. 3) Table rows per BR-CPR-02, best value highlighted.
- **A1:** 4th room → dialog "Replace which room?". **A2:** a room became unavailable → column shows "No longer available" and stays.
- **Rules:** BR-CPR-01, -02.

#### UC-14 Share comparison as image
- **Actor:** Guest/Student · **Story:** US10 AC3
- **Main:** *Share* renders the table to PNG (captures the view) → OS share sheet (Zalo/Messenger/…).
- **Rules:** BR-CPR-03.

### 3.2 Trust & contact

#### UC-15 Report a listing
- **Actor:** Student/Landlord · **Story:** US12 AC1–AC3
- **Main:** 1) [more] › *Report listing* on detail. 2) Sheet: reason (radio), note. 3) `reportRoom` → `201`. 4) Confirmation "Thank you, we will review it within 24 hours".
- **A1:** Guest → sign-in prompt. **E1:** already reported (open) → `409` "You have already reported this listing". **E2:** `Other` without note → inline error. **E3:** daily limit → `429`.
- **Rules:** BR-RPT-01..03, -05.

#### UC-19 Report a user (US18)
- **Actor:** Signed-in user (Student / Landlord / Admin) · **Story:** US18 AC1–AC2
- **Main:** 1) From listing detail (landlord) or chat (other participant), user opens Report User form, selects a user-scoped reason (`Scam`, `Harassment`, `Spam`, `FakeProfile`, `InappropriateContent`, `Other`) and optional note (required for `Other`). 2) `reportUser` (`POST /api/users/{userId}/reports`) → `201 ReportCreatedDto`.
- **E1:** target user missing → `404`. **E2:** self-report, target is `Admin`, invalid reason for User, or `Other` without note → `400`. **E3:** already has an `Open` report against the same user → `409 ALREADY_REPORTED`. **E4:** shared daily limit (10/day UTC+7) exceeded → `429 RATE_LIMITED`.
- **Rules:** BR-RPT-01..03, -05, -06.

#### UC-26 View my submitted reports (US18)
- **Actor:** Signed-in user · **Story:** US18 AC3
- **Main:** 1) User opens *Account → My Reports* (`listMyReports`, `GET /api/me/reports`, optional `status` and `targetType` filters). 2) Sees paginated history (newest first) showing target summary, type (`Listing`/`User`), reason, submitted date, current status (`Open`/`Dismissed`/`ActionTaken`), and Admin resolution note when resolved.
- **E1:** invalid filter or page params → `400`. **E2:** unauthenticated → `401`.
- **Rules:** BR-RPT-07.

#### UC-16 Call / Zalo the landlord
- **Actor:** Student · **Story:** US02 AC4, US11 AC2
- **Main:** 1) Tap *Call* or *Zalo* on contact bar. 2) First time for this listing → house-rules summary sheet → *Continue*. 3) App opens dialer (`tel:`) or `https://zalo.me/<phone>`.
- **Rules:** BR-CNT-01, BR-HR-03.

#### UC-17 Chat with landlord
- **Actor:** Student, Landlord · **Story:** US14 AC1–AC4
- **Main (start):** 1) Student taps *Message* on detail → (rules sheet, UC-16 step 2) → `startConversation(roomId)` returns existing or new conversation → SCR-CHAT-02 with listing card pinned.
- **Main (send):** 2) User types → `sendMessage { clientMessageId, body }` → bubble shows *Sending* → *Sent*. 3) Recipient online: SignalR `MessageReceived`; offline: FCM push.
- **Main (read):** 4) Opening a conversation calls `markConversationRead`; list (SCR-CHAT-01, `listMyConversations`) shows last message + unread badge; tab badge = total unread.
- **A1:** network drop → message stays *Not sent · Retry*; retry reuses `clientMessageId` (BR-CHT-04). **A2:** history paging `getConversationMessages(before=…)`.
- **E1:** listing not Available when starting → `409` "Room is no longer available". **E2:** non-participant → `404`. **E3:** rate limit → `429`.
- **Rules:** BR-CHT-01..07.

#### UC-18 Get directions to a room (team addition, task T05.4)
- **Actor:** Student, Landlord, Admin (signed in) · **Story:** US05
- **Pre:** signed in; a room is selected on the map.
- **Main:** 1) User taps *Directions* on the preview card, half sheet, or full sheet header. 2) SCR-MAP-02 calls `getRoomDirections` for motorbike (estimate) and walking from the user's precise location and shows the route line, duration, distance, and route summary. 3) *Start* → the next turn, the following turn, remaining distance, duration and arrival time update while the user moves (`BR-DIR-04`); moving off-route requests a new route. 4) Reaching the room (≤ 30 m) shows the arrival state; *End* returns to the map.
- **A1:** no location or approximate (coarse) location only → route preview from the selected campus, *Start* disabled, and *Turn on precise location* button shown.
- **A2:** off-route reroute fails (network/routing error or rate limit) → keep the existing route on screen and show a non-blocking status message.
- **E1:** routing unavailable or straight-line distance > 50 km (`BR-DIR-03`) → `isFallback = true` → message with the straight-line distance.
- **E2:** rate limit exceeded → `429 RATE_LIMITED` → message asking to try again shortly.
- **E3:** unauthenticated → `401` → sign-in prompt (`BR-AUTH-07`).
- **Rules:** BR-DIR-01..04, BR-LOC-02, BR-AUTH-07. **API:** `getRoomDirections` (added to `openapi.yaml` in T05.4).

### 3.3 Accounts (US13 — backend implemented)

#### UC-20 Register
- **Actor:** Guest · **Story:** US13 AC1, AC4
- **Main:** SCR-AUTH-02: choose role *Student* / *Landlord* → email, password, full name, (phone required for landlord), (student code optional), review/accept Terms & Privacy (SCR-AUTH-03, `acceptedTerms = true`, `termsVersion = "1.0"`) → `registerUser` → server validates input, sends 6-digit OTP via SMTP, stores a temporary `PendingEmailRegistration` (no `Users` row or JWT created yet), returns `201 RegisterResultDto` → app opens SCR-AUTH-04 (*Verify Email*).
- **E1:** duplicate email in `Users` `409 EMAIL_TAKEN`. **E2:** weak password / invalid phone `400` (message from server shown inline). **E3:** `Admin` role → `403 FORBIDDEN_ROLE`. **E4:** Terms not accepted or unsupported `termsVersion` → `400 VALIDATION_FAILED`. **E5:** resend/re-register within 60 s cooldown → `429 VERIFICATION_COOLDOWN`. **E6:** SMTP delivery failure → `503 EMAIL_DELIVERY_FAILED` (no pending record written).
- **Rules:** BR-AUTH-01..03, -05, -08, -09.

#### UC-20a Verify email (OTP) & resend code
- **Actor:** Guest completing Local registration · **Story:** US13 AC1, AC4 (T13.10, T13.11)
- **Main:** SCR-AUTH-04 shows target email, 6-digit OTP input, *Verify* button, and *Resend code* button with 60 s countdown → user enters 6-digit OTP → `verifyEmail` → atomically creates the `Users` account (`EmailVerifiedAtUtc` set, `Version = 1`) + marks pending registration completed → returns `200 AuthTokensDto` → app saves session and enters home.
- **A1 (Resend):** after 60 s cooldown, user taps *Resend code* → `resendEmailVerification` → sends new 6-digit OTP via SMTP, revokes prior pending record, restarts 60 s countdown.
- **E1:** invalid OTP or missing pending registration → `400 INVALID_VERIFICATION_CODE`. **E2:** expired OTP (> 10 min) → `400 VERIFICATION_CODE_EXPIRED`. **E3:** 5 wrong attempts → `400 VERIFICATION_TOO_MANY_ATTEMPTS` (pending revoked; must resend/re-register). **E4:** resend before 60 s → `429 VERIFICATION_COOLDOWN`. **E5:** email already registered concurrently → `409 EMAIL_TAKEN`. **E6:** SMTP failure → `503 EMAIL_DELIVERY_FAILED` (cooldown not consumed).
- **Rules:** BR-AUTH-06, BR-AUTH-09.

#### UC-21 Sign in with email/password
- **Main:** `loginUser` → tokens stored (refresh in SecureStorage) → resume pending action (favourite, contact…).
- **E1:** wrong credentials (including unconfirmed registrations not yet in `Users`) `401 INVALID_CREDENTIALS`. **E2:** locked `403 ACCOUNT_LOCKED` "Account locked until HH:mm".
- **Rules:** BR-AUTH-05, -06.

#### UC-22 Sign in with Google
- **Main:** *Continue with Google* → system browser (`WebAuthenticator` + PKCE S256) → Google `id_token` → `loginWithGoogle`. Existing `Student`/`Landlord` → tokens issued → home.
- **A1 New user (2-step completion):** `loginWithGoogle` returns `requiresRegistration = true` with verified Google email/name (and auto-suggested `suggestedStudentCode` for `@ictu.edu.vn`) → app shows *Complete Sign-Up* (choose `Student` or `Landlord`, enter Vietnamese phone if `Landlord`, review/accept Terms & Privacy SCR-AUTH-03) → submits `loginWithGoogle` with `acceptedTerms = true`, `termsVersion = "1.0"` → `201` tokens → home.
- **A2 User cancels browser:** returns silently to sign-in screen without error banner.
- **E1:** invalid/expired/unverified token → `401 INVALID_TOKEN`. **E2:** existing `Admin` account or `role = Admin` → `403 FORBIDDEN_ROLE`. **E3:** Landlord missing/invalid phone → `400 VALIDATION_FAILED`. **E4:** Step 2 Terms not accepted or unsupported `termsVersion` → `400 VALIDATION_FAILED`.
- **Rules:** BR-AUTH-02, BR-AUTH-03, BR-AUTH-04, BR-AUTH-08.

#### UC-23 Keep session / sign out
- **Main:** HTTP handler refreshes on `401` once (single-flight) via `refreshToken`; *Sign out* → `revokeToken` + clear tokens, device registration removed (`unregisterDevice`).
- **E1:** refresh fails → sign-out locally, show sign-in.

#### UC-24 Edit profile
- **Main:** SCR-ACC-01: full name, phone (landlord), selected campus, language (UC-25), notification preferences → `updateMyProfile`.

#### UC-25 Change app language
- **Actor:** any user (Guest/Student/Landlord/Admin) · **Story:** US15 AC1–AC4
- **Main:** 1) Account → *Language* opens the language picker (SCR-ACC-03) showing *English* and *Tiếng Việt*, current one checked. 2) User picks one. 3) App switches culture and every visible page re-renders immediately; the back stack is kept. 4) Choice saved on device; signed-in → `updateMyProfile { preferredLanguage }`.
- **A1:** offline and signed in → device switches immediately; the profile update is retried when back online (last choice wins).
- **A2:** first launch → language from the device (BR-I18N-01), no question asked.
- **E1:** profile update fails (5xx) → language stays switched on device; silent retry on next start.
- **Rules:** BR-I18N-01..04.

### 3.4 Landlord (US08, US11)

#### UC-30 Create listing
- **Actor:** Verified Landlord · **Story:** US08 AC1, AC2, AC4
- **Pre:** `is_verified = true` (else SCR-LL-01 shows "Awaiting verification" and *Post listing* disabled — `403` server-side).
- **Main (wizard SCR-LL-02, 4 steps):** 1) *Photos*: pick ≥ 3 photos (+ optional 360°) → each uploads immediately in background via `uploadPhoto` (progress per photo). 2) *Details*: title, room type, rent, deposit, area, occupants, furnishing, available-from, description. 3) *Location*: searchable Province → Ward → optional Hamlet/Street selectors, then the free address detail; tap/drag/center and confirm the pin on the map (starts at campus), and map gestures are not stolen by scrolling. 4) *Amenities & safety*: amenities, safety features, utilities pricing, house rules (optional, can be added later). 5) *Publish listing* → `createListing { photoIds, … }` → server re-checks the landlord account in the DB → status `Available` immediately (`PublishedAtUtc` and `VerifiedAtUtc` assigned, `ListingPublished` emitted) → success screen "Listing published" (the room is visible on the public feed at once; post-publish moderation goes through user reports — `UC-15`/`UC-42`).
- **A1:** leave mid-way → draft kept on device (not server) and offered next time.
- **E1:** photo problems are rejected client-side first, and always re-checked by the server: > 10 MB → `413 FILE_TOO_LARGE`; not a real JPEG/PNG (magic bytes, even if named `.jpg`) or malformed/truncated/unsupported structure (including a broken marker/chunk chain) → `415 UNSUPPORTED_MEDIA_TYPE`; other invalid input (empty file, panorama not 2:1, missing `kind`, declared-length mismatch, pixel cap) → `400 VALIDATION_FAILED`. **E2:** < 3 photos → *Publish listing* disabled. **E3:** validation `400` per field. **E4:** account verification revoked or account locked by Admin after the JWT was issued → server DB check returns `403` (`BR-AUTH-03`, `BR-LST-06`, `BR-ADM-02`).
- **Rules:** BR-LST-01..03, -06, -11, BR-ADDR-01..04, BR-MED-01..03, BR-AUTH-03.

#### UC-31 Manage my listings
- **Main:** SCR-LL-01 lists own listings grouped by the effective statuses (*Available / Live*, *Rented*, *Unpublished*, *Suspended*) with counts via `listMyListings`; a suspended listing shows its `statusReason`; legacy `PendingReview`/`Rejected` rows are moved to `Unpublished` when migrated in `T08.11` (not auto-published).

#### UC-32 Edit listing
- **Actor:** Landlord (owner) · **Story:** US08 AC3
- **Main:** open editor prefilled from `getMyListing` (ETag) → change → `updateListing` with `If-Match` → saved immediately after full validation; `NeedsReReview` is deprecated and stays `false`; post-publish moderation happens through user reports (`UC-15`/`UC-42`, `BR-LST-05`).
- **E1:** `409`/`412` concurrency → "This listing was updated elsewhere" + reload. **E2:** not owner → `404`. **E3:** account verification revoked or account locked by Admin after the JWT was issued → server DB check returns `403` (`BR-AUTH-03`, `BR-LST-06`, `BR-ADM-02`).

#### UC-33 Change availability / unpublish / republish
- **Main:** Actions on a SCR-LL-01 item: *Mark rented* (`markListingRented`), *Mark available* (`markListingAvailable`), *Unpublish* (`unpublishListing`), *Republish* (`republishListing`, requires a verified and active landlord). `MarkAvailable` and `Republish` re-read the account in the DB and return `403` if verification was revoked or the account is locked (`BR-LST-06`, `BR-ADM-02`). `resubmitListing` is deprecated and returns `409 INVALID_STATE_TRANSITION`; a `Suspended` listing cannot be reopened by the landlord in US08 MVP (Admin unsuspend is deferred to US20); other invalid transitions return `409` (`BR-LST-04`).

#### UC-34 Update house rules
- **Actor:** Landlord (owner) · **Story:** US11 AC3
- **Main:** SCR-LL-03 → `updateHouseRules` → new version; history via `listHouseRulesVersions`.
- **Rules:** BR-HR-01, -02.

### 3.5 Admin (supporting US08, US12, US13)

#### UC-40 Approve or reject landlord (US13, US19)
- **Main:** SCR-ADM-01 › *Users* (merged with UC-45; filterable by *Pending landlord*) lists pending landlords (`listAdminUsers` / `listPendingLandlords`); Admin calls the phone to verify, taps *Approve* (`approveLandlordAdmin` with `If-Match`) → `LandlordVerificationStatus = Approved`, `IsVerified = true`, audit log `LANDLORD_APPROVED`, landlord gets push/inbox "Your account has been verified" (`LandlordApproved`). New tokens carry `is_verified = true` after refresh.
- **A1 (Reject):** Admin taps *Reject* with required reason (`rejectLandlord` with `If-Match`) → `LandlordVerificationStatus = Rejected`, `IsVerified = false`, `LandlordRejectionReason` saved, audit log `LANDLORD_REJECTED`, landlord gets push/inbox (`LandlordRejected`).
- **E1:** user not a landlord → `400`. **E2:** landlord already approved/rejected → `409`. **E3:** missing/stale `If-Match` → `428`/`412`. **Rules:** BR-AUTH-03, BR-ADM-01, BR-ADM-04.

#### UC-45 Manage user accounts (US19)
- **Main:** SCR-ADM-01 › *Users* lists users (`listAdminUsers` with optional `search`, `role`, `status`) → Admin opens user detail (`getAdminUser`, receives `ETag`) → taps *Lock* with required reason (`lockUser` with `If-Match`) → `IsLockedByAdmin = true`, all refresh tokens revoked, audit log `USER_LOCKED`.
- **A1 (Unlock):** On a locked user, Admin taps *Unlock* (`unlockUser` with `If-Match`) → clears admin lock and auto-lockout (`FailedLoginCount = 0`, `LockoutEndUtc = null`), audit log `USER_UNLOCKED`.
- **E1:** self-lock or target is `Admin` → `403`. **E2:** already locked (on lock) or not locked (on unlock) → `409`. **E3:** missing/stale `If-Match` → `428`/`412`. **Rules:** BR-ADM-02, BR-ADM-03, BR-ADM-04.

#### UC-41 Moderate listing *(Retired)*
- **Retired:** pre-publish listing approval queue (*Listings* / *Changes* and *SCR-ADM-02*) is removed from `SCR-ADM-01`. Verified landlords publish listings directly; post-publish moderation is handled via **UC-42 Resolve report** (*SCR-ADM-01 › Reports* → *SCR-ADM-03*).

#### UC-42 Resolve report (US12, US18, US20)
- **Main:** *Reports* queue (`listReports?status=Open&targetType=...&reason=...`, high-priority first, BR-RPT-05, BR-RPT-09) → Admin opens report detail (`getReportDetail`, receives strong `ETag`, full listing/user context, reporter note, account-wide `violationHistoryCount`, `openReportsCount`, and up to 10-message `chatSnippet` if reported from chat) → *Dismiss* (optional note) or *Take action* (`SuspendListing` / `WarnUser` on Listing reports; `WarnUser` / `LockUser` on User reports) with mandatory reason → `resolveReport` with strong `If-Match` → returns updated `ReportDto` + `ETag`. Reporter always receives localized `ReportResolved` (`targetType = Report`, `targetId = reportId`); on `ActionTaken` affected user/landlord is notified (`ListingSuspended` / `ReportResolved`) and `AuditLogs` records `REPORT_RESOLVED` + symmetric `LISTING_SUSPENDED` / `USER_WARNED` / `USER_LOCKED` (BR-RPT-04, BR-RPT-08, BR-RPT-09).
- **E1:** invalid/empty filter or invalid target×action/reason → `400`. **E2:** missing report → `404`. **E3:** missing `If-Match` → `428`; weak/stale `If-Match` → `412`. **E4:** already resolved (same version) or concurrent DB write → `409`. **E5:** Admin self-lock or locking an Admin → `403`.

#### UC-44 Query audit logs
- **Main:** API only (`getAuditLogs`) through Scalar/HTTP client — no mobile screen in MVP. **Rules:** BR-AUD-02.

#### UC-50 Chat with Role-Aware AI Assistant (US17)
- **Main:** User taps the persistent AI FAB above the bottom navigation bar → opens `SCR-AI-01` (`AppRoutes.Assistant`) with role-scoped quick-prompt chips → sends a natural-language message (`sendAssistantMessage`) → server resolves `EffectiveRole` (`Guest` / `Student` / `Landlord` / `Admin`) from JWT, exposes only allowed tools to `IAiAssistantProviderPort`, executes up to 3 read/client-action tool rounds, persists the turn in SQLite (for authenticated users), and returns `reply`, `clientActions[]`, and optional `pendingAction` → client `IAiActionDispatcher` applies allowed navigation/filter/draft actions.
- **A1 (Guest):** Stateless turn (client sends up to 10 recent turns); read-only public search/detail/compare/filter/map actions only; requesting Saved/Landlord/Admin prompts sign-in or declines.
- **E1:** Message empty or > 1,000 chars → `400 VALIDATION_FAILED`. **E2:** Cross-role tool attempt → `403 AI_TOOL_FORBIDDEN` + audit log. **E3:** LLM quota exceeded → `429 AI_QUOTA_EXCEEDED` (client shows graceful fallback). **E4:** LLM provider timeout/unavailable → `503 AI_PROVIDER_UNAVAILABLE` (client shows graceful fallback). **Rules:** BR-AI-01, BR-AI-04, BR-AI-05, BR-AI-06.

#### UC-51 Confirm or Cancel AI Mutating Action (US17)
- **Main:** When a landlord asks to change a listing status (`Available` / `Rented` / `Unpublished`), Phase 1 validates ownership/state and returns a `PendingAction` preview card (listing title, old → new status, expiry) without mutating DB → user taps *Confirm* → client calls `confirmAssistantAction` → server re-checks `UserId`, role, TTL (5 min), and `Pending` status, invokes the real transition UseCase with `If-Match`, marks the pending action `Confirmed`, logs to `AuditLogs`, and returns the result.
- **A1 (Cancel):** User taps *Cancel* → `cancelAssistantAction` marks the pending action `Cancelled`; no listing change occurs.
- **E1:** Action not found or owned by another user → `404 AI_ACTION_NOT_FOUND` / `403 AI_TOOL_FORBIDDEN`. **E2:** Expired (> 5 min) → `410 AI_ACTION_EXPIRED`. **E3:** Already confirmed/cancelled (replay) → `409 AI_ACTION_ALREADY_RESOLVED`. **E4:** Listing modified concurrently → `412 ETAG_MISMATCH` / `409 CONCURRENCY_CONFLICT`. **Rules:** BR-AI-02, BR-AI-03.

#### UC-52 Browse AI Assistant Conversation History (US17)
- **Main:** Signed-in user opens `SCR-AI-01` → loads recent conversations (`listAssistantConversations`) and messages (`getAssistantConversationMessages`, including linked `PendingAction` status badges) from SQLite, or starts a new conversation.
- **E1:** Unauthenticated (`Guest`) → `401 UNAUTHORIZED`. **E2:** Accessing another user's conversation → `404 NOT_FOUND` (anti-IDOR). **Rules:** BR-AI-01, BR-AI-02.

### 3.6 Payments (US15)

#### UC-53 Create room-deposit payment order
- **Actor:** Student · **Story:** US15 AC1
- **Pre:** signed-in active account via future `PaymentPayerPolicy` (authenticated JWT, role-agnostic — not role-filtering `StudentPolicy`) plus use-case payer eligibility (`Student`/`Admin` allowed; `Landlord` → `403 PAYMENT_NOT_ALLOWED`; locked rejected → `403 ACCOUNT_LOCKED`; anonymous → `401 UNAUTHORIZED`), room `Available` with `DepositVnd > 0`, verified non-locked landlord.
- **Main:** app calls `createPaymentOrder` (`POST /api/me/payment-orders`, header `Idempotency-Key`, body `{ purposeType: RoomDeposit, roomId }`) → after JWT `PaymentPayerPolicy` authentication, inside one `BEGIN IMMEDIATE` transaction server validates active payer eligibility, room, active holds and idempotency, snapshots `AmountVnd = Rooms.DepositVnd` (`Currency = VND`), creates `PaymentOrder` `Created` + `PaymentAttempt` #1 `Initiated` (`ProviderOrderRef = RTR-{OrderId12}-A1`) + 15-min hold + `LaunchTokenHash`; DB-only plus local HMAC-SHA256 form signing/token creation, no outbound provider call and no 503; returns `201 PaymentOrderDetailDto` with strong `ETag` and a fresh `checkoutAction` (raw short-lived `launchUrl` returned once; only SHA-256 hash stored; never persisted or re-served); repeat same key + body → `200` same order with `checkoutAction: null`.
- **A1:** retry with same key → returns existing order `200` with `checkoutAction: null` and no new hold/attempt/charge; the raw launch URL cannot be reconstructed or reissued, so a client needing a new launch action calls `createPaymentAttempt` (UC-54) while the order is active/unexpired and `AttemptCount < 3`.
- **E1:** ineligible room / zero deposit / unverified landlord → `409 ROOM_NOT_DEPOSITABLE`. **E2:** another active order holds the room → `409 ROOM_DEPOSIT_IN_PROGRESS`. **E3:** payer already has an active order → `409 ACTIVE_PAYMENT_ORDER_EXISTS`. **E4:** same `Idempotency-Key` with different payload → `409 PAYMENT_IDEMPOTENCY_CONFLICT`. **E5:** invalid purpose (`purposeType` bound as raw string and explicitly whitelisted via `Enum.IsDefined` against `PaymentPurposeType` before enum mapping; unknown/unsupported value → `400 PAYMENT_INVALID_PURPOSE`, not generic `VALIDATION_FAILED`) / missing header → `400 VALIDATION_FAILED`. **E6:** Landlord / anonymous / locked → `403 PAYMENT_NOT_ALLOWED` / `401 UNAUTHORIZED` / `403 ACCOUNT_LOCKED`. **E7:** browser cannot open/complete provider checkout → order stays `Created`/`Pending` until expiry, no `Failed` state, no server state change; student retries via `createPaymentAttempt` or lets the order expire/reconcile; `createPaymentOrder` itself makes no provider call and returns no 503.
- **Post:** active `PaymentOrder` holds the room and payer exclusively for 15 min; room stays `Available`.
- **Rules:** BR-PAY-01..05, BR-PAY-08.

#### UC-54 Manage checkout launch, retries, cancellation & status
- **Actor:** Student · **Story:** US15 AC2, AC3
- **Main:** app opens `checkoutAction.launchUrl` in the system browser (`launchPaymentCheckout` `GET /api/payments/checkout/{launchToken}` returns auto-submit signed HTML POST to SePay Sandbox, no-store; launcher token TTL expires only this launcher URL, not an already-launched attempt while the order is active) → SePay redirects to `handlePaymentReturn` `GET /api/payments/return` → deep-link `roomtorentradar://payments/return?orderId=...` (UX signal only) → app always calls `getMyPaymentOrder` (`GET /api/me/payment-orders/{paymentOrderId}`) for authoritative status and `listMyPaymentOrders` for history (offset paging). `getMyPaymentOrder` and `listMyPaymentOrders` never expose a launch URL (`getMyPaymentOrder.checkoutAction` is always `null`); only SHA-256 `LaunchTokenHash` is stored.
- **A1:** browser closed early → order stays `Created`/`Pending` until expiry; a launched attempt remains active even after launcher token TTL passes; an expired launcher link or a lost launch response (replay/GET return `checkoutAction: null`) requires a new attempt via `createPaymentAttempt` (old raw token cannot be reissued), while an earlier already-opened provider checkout page may still complete while the order is active; app re-queries status. **A2:** retry checkout → `createPaymentAttempt` (`POST /api/me/payment-orders/{paymentOrderId}/attempts`, strong `If-Match`) on `Created`/`Pending` while `AttemptCount < 3` and before `ExpiresAtUtc`, up to 3 attempts per order; performs DB-only plus local HMAC-SHA256 form signing/token creation in one `BEGIN IMMEDIATE` transaction (`AttemptCount++`, new `Initiated` attempt, `Version++`, new `ETag`, advances `Created` → `Pending` or keeps `Pending`), makes no outbound provider call and returns no 503; does not invalidate earlier provider checkout pages; verified success can match any attempt's `ProviderOrderRef`; returns updated `PaymentOrderDetailDto` + `ETag` + fresh `checkoutAction` (raw launch URL returned once, never stored/re-served); 4th → `409 PAYMENT_ATTEMPT_LIMIT_REACHED`. **A3:** cancel before capture → `cancelPaymentOrder` (`POST /api/me/payment-orders/{paymentOrderId}/cancel`, strong `If-Match`) after server provider lookup confirms not `CAPTURED` → `Cancelled`; open attempts (`Initiated`/`Launched`) marked `Expired`; response `checkoutAction` is `null`. **A4:** verified terminal provider failure for a matched attempt → only that attempt becomes `Failed`; order stays active (`Created`/`Pending`), `FailedAtUtc` unset, hold continues, student may retry via `createPaymentAttempt` while attempts and time remain; timeout never marks `Failed`; final allowed attempt (`AttemptNumber = 3`) failure or verified order-level terminal failure → order `Failed` (`FailedAtUtc` set, failed attempt `Failed`, other non-terminal attempts `Expired`, hold released, history retained, no further attempts).
- **E1:** invalid/expired launch token → `404 PAYMENT_LAUNCH_TOKEN_INVALID` (`application/problem+json` `ProblemDetails` with `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, CSP `form-action` headers). **E2:** other user's/missing order → `404 NOT_FOUND`. **E3:** missing/stale/weak `If-Match` → `428 IF_MATCH_REQUIRED` / `412 ETAG_MISMATCH`; concurrent write → `409 CONCURRENCY_CONFLICT`. **E4:** invalid state, expired/terminal order, or provider already `CAPTURED` on cancel → `409 PAYMENT_INVALID_STATE`. **E5:** provider unavailable on cancel order-detail lookup → `503 PAYMENT_PROVIDER_UNAVAILABLE` (`createPaymentAttempt` makes no provider lookup).
- **Post:** server-authoritative status/history visible; `Succeeded` is applied only via authenticated IPN or trusted reconciliation (UC-55).
- **Rules:** BR-PAY-05..08, BR-PAY-12, BR-PAY-15; ADR-004.

#### UC-55 Receive SePay IPN & reconcile payment orders (system)
- **Actor:** SePay Payment Gateway / Scheduler · **Story:** US15 AC3, AC4
- **Main:** SePay calls `receiveSepayPaymentNotification` (`POST /api/webhooks/payments/sepay`, `X-Secret-Key`, raw snake_case wire body documented as `SepayIpnWirePayload`) → the controller reads the raw body and authenticates `X-Secret-Key` fixed-time BEFORE any parsing/normalization (never model-bound; missing/invalid → `401 RejectedAuth` even for empty/malformed bodies), then the adapter normalizes whitelisted wire fields into the internal camelCase `SepayIpnRequest`, records append-only `PaymentWebhookEvents` (normalized + `PayloadSha256` only), dedupes `ProviderEventKey`, correlates order/attempt by reference, validates amount/currency `VND`/transaction ref for an active order (`Created`/`Pending`) matching any attempt's `ProviderOrderRef` → single `BEGIN IMMEDIATE` tx: `PaymentOrders → Succeeded`, matched `PaymentAttempts → Succeeded` (from `Initiated`/`Launched`), other non-terminal attempts `→ Expired`, `Rooms Available → Rented` (`Version++`), `Notifications` `DepositPaymentSucceeded` (Student) + `RoomDepositReceived` (Landlord, `targetType = PaymentOrder`), post-commit FCM; returns `200 SepayIpnAckDto` with `paymentOrderId`.
- **A1:** missed IPN (Dev Tunnel down) → `PaymentReconciliationService` every 60 s calls provider order-detail lookup and recovers `CAPTURED` for an active order (`Created`/`Pending`, matching any attempt's `ProviderOrderRef`; matched attempt `Succeeded`, other non-terminal attempts `Expired`); expires stale active orders and marks non-terminal attempts `Expired` when provider healthy; +5 min grace on provider 5xx/timeout. **A2:** verified terminal provider failure for a matched attempt → only that attempt becomes `Failed`, other attempts unchanged, order stays active (`Created`/`Pending`) while `AttemptCount < 3` and before `ExpiresAtUtc` (hold continues, retry via `createPaymentAttempt`); verified order-level terminal failure or final allowed attempt (`AttemptNumber = 3`) failure → order `Failed` (`FailedAtUtc` set, failed attempt `Failed`, other non-terminal attempts `Expired`, hold released, history retained, no further attempts); timeout never marks `Failed`.
- **E1:** invalid/missing secret → `401`, `Rejected`/`RejectedAuth` with `PayloadSha256` and no state change; raw-body auth runs before parsing/model binding so empty/malformed/snake_case bodies still get `401` (never framework `400`); `ProviderEventKey` may be `NULL` when an unauthenticated payload has no parseable event id (partial unique dedupe applies only to accepted rows; no raw payload/headers stored). **E2:** duplicate/replayed IPN → `200`, `DuplicateIgnored`, no double effect. **E3:** known-order amount/currency mismatch, conflicting order/attempt references or conflicting transaction reference, late money after `Expired`/`Cancelled`/`Failed`, `TRANSACTION_VOID` after `Succeeded`, contradictory evidence, or room no longer `Available` → `RequiresReview` with `ReviewReasonCode` (attempts frozen unchanged; Admin notified via `DepositPaymentRequiresReview`); never `Succeeded`; a `TransactionVoid` review after `Succeeded` can only be resolved via `ResolveOffline` (`ConfirmSucceeded` always rejected `409 PAYMENT_INVALID_STATE` even if the room later becomes `Available`). **E4:** two concurrent IPNs → single effect via transaction/unique/version. **E5:** provider timeout → never `Failed`; order stays `Created`/`Pending` with open attempts active and is reconciled later; +5 min grace on provider unhealthy; when provider healthy the expiry sweep marks order `Expired` and non-terminal attempts `Expired`. **E6:** unknown order reference (no `PaymentOrder`/`PaymentAttempt` matches `ProviderOrderRef`/transaction) → `200` ack `received: true`, `processingStatus = UnmatchedOrder`, `paymentOrderId = null`; accepted append-only `PaymentWebhookEvents` row with `PaymentOrderId = NULL`, `PaymentAttemptId = NULL`, `ProcessingStatus = UnmatchedOrder`, normalized fields + `PayloadSha256` only, `NoteCode = UnmatchedReference`; no order/room/notification state change; evidence retained.
- **Post:** order/room/notifications update atomically once; webhook evidence retained append-only.
- **Rules:** BR-PAY-08..13; ADR-013 (Dev Tunnels).

#### UC-56 View landlord deposit receipts
- **Actor:** Landlord · **Story:** US15 AC5
- **Main:** `listLandlordDepositReceipts` (`GET /api/landlord/payment-orders`, bearer auth, offset paging) returns only `Succeeded` orders for rooms owned by the caller via `LandlordDepositReceiptDto` (`paymentOrderId`, `roomId`, `roomTitle`, `amountVnd`, `currency`, `succeededAtUtc`) — no payer PII, card/provider internals or raw payloads.
- **E1:** unauthenticated → `401`. **E2:** wrong role → `403`. **E3:** invalid paging → `400`.
- **Rules:** BR-PAY-15.

#### UC-57 Review & resolve flagged payment orders
- **Actor:** Admin · **Story:** US15 AC5
- **Pre:** order requires review for a correlated known order (mismatch/late/void/room unavailable/conflicting reference).
- **Main:** Admin lists with `listAdminPaymentOrders` (`GET /api/admin/payment-orders`, optional status filter + paging), opens detail via `getAdminPaymentOrder` (`GET /api/admin/payment-orders/{paymentOrderId}`, returns `AdminPaymentOrderDetailDto` with attempts + webhook events + strong `ETag`) → resolves via `resolvePaymentOrderReview` (`POST /api/admin/payment-orders/{paymentOrderId}/resolve-review`, strong `If-Match`, `{ action, note }`): `ConfirmSucceeded` only when amount/currency match, `ReviewReasonCode != TransactionVoid`, room still `Available`, AND no other active (`Created`/`Pending`) `PaymentOrder` exists for the same `RoomId`, checked inside the same `BEGIN IMMEDIATE` transaction → matched attempt `Succeeded` (including from `Expired`/`Failed` when review was triggered by late/contradictory evidence), other non-terminal attempts `Expired`, same atomic success effect + notifications; else `409 PAYMENT_INVALID_STATE`. After `TRANSACTION_VOID` following `Succeeded`, room remains `Rented` with no automatic revert (room can only change through normal landlord/room moderation flow), `SucceededAtUtc`/history retained, `ReviewReasonCode = TransactionVoid` excludes `ConfirmSucceeded` (`409 PAYMENT_INVALID_STATE`, even if the room later becomes `Available` through normal moderation), and only `ResolveOffline` resolves the review. `ResolveOffline` requires trimmed note 5–500 chars → `ResolvedOffline` (manual refund outside the system), leaves attempts unchanged and performs no room mutation; both record `ReviewedByUserId`/`ReviewedAtUtc`/`ReviewResolutionNote`, `Version++`, resilient post-commit `AuditLogs` + `DepositReviewResolved` notification; returns updated detail + `ETag`.
- **E1:** invalid action/note → `400 VALIDATION_FAILED`. **E2:** missing/stale/weak `If-Match` → `428 IF_MATCH_REQUIRED` / `412 ETAG_MISMATCH`; concurrent write → `409 CONCURRENCY_CONFLICT`. **E3:** order not `RequiresReview` or `ConfirmSucceeded` with room unavailable, mismatched amount/currency, `ReviewReasonCode = TransactionVoid` (including after `TRANSACTION_VOID` following `Succeeded`, even if the room later becomes `Available`; the room remains `Rented` until normal moderation), or another active (`Created`/`Pending`) `PaymentOrder` for the same `RoomId` → `409 PAYMENT_INVALID_STATE`. **E4:** non-admin → `403 FORBIDDEN`. **E5:** unknown order → `404 NOT_FOUND`.
- **Rules:** BR-PAY-07, BR-PAY-14, BR-PAY-15.

---

## 4. Traceability matrix

| Story | Use cases | Screens | API operations |
|---|---|---|---|
| US01 | UC-01, UC-02 | SCR-HOME-01, SCR-ACC-02 | `searchRooms`, `listCampuses`, `updateMyProfile` |
| US02 | UC-03, UC-16 | SCR-ROOM-01 | `getRoomDetail`, `getSimilarRooms` |
| US03 | UC-04 | SCR-ROOM-02, SCR-ROOM-03 | `getRoomDetail` (photos), static `/media/*` |
| US04 | UC-05 | SCR-SRCH-01, SCR-HOME-01 | `searchRooms` |
| US05 | UC-06, UC-07, UC-18 | SCR-MAP-01, SCR-MAP-02, SCR-SAVED-01 | `searchRoomsInArea`, `createSavedSearch`, `getRoomDirections` |
| US06 | UC-10, UC-11 | SCR-FAV-01 | `listMyFavourites`, `addFavourite`, `removeFavourite` |
| US07 | UC-07, UC-08, UC-09 | SCR-SAVED-01, SCR-NOTI-01 | `listMySavedSearches`, `createSavedSearch`, `updateSavedSearch`, `deleteSavedSearch`, `setSavedSearchAlert`, `registerDevice`, `unregisterDevice`, `listMyNotifications`, `markNotificationsRead` |
| US08 | UC-30…UC-33 | SCR-LL-01, SCR-LL-02 | `uploadPhoto`, `deletePhoto`, `createListing`, `listMyListings`, `getMyListing`, `updateListing`, `markListingRented`, `markListingAvailable`, `unpublishListing`, `republishListing` (`resubmitListing` is deprecated), `listAddressProvinces`, `listAddressWards`, `listAddressHamlets`, `getAddressCatalogVersion` |
| US09 | UC-12 | SCR-ROOM-01 | `getRoomTravelTimes` |
| US10 | UC-13, UC-14 | SCR-CMP-01 | `compareRooms` |
| US11 | UC-03, UC-16, UC-34 | SCR-ROOM-01, SCR-LL-03 | `getRoomDetail`, `updateHouseRules`, `listHouseRulesVersions` |
| US12 | UC-15, UC-42 | SCR-ROOM-04, SCR-ADM-03 | `reportRoom`, `listReports`, `resolveReport` |
| US13 | UC-20, UC-20a, UC-21…UC-24, UC-40, UC-44 | SCR-AUTH-01, SCR-AUTH-02, SCR-AUTH-03, SCR-AUTH-04, SCR-ACC-01, SCR-ADM-01 | `registerUser`, `verifyEmail`, `resendEmailVerification`, `loginUser`, `loginWithGoogle`, `refreshToken`, `revokeToken`, `getCurrentUser`, `updateMyProfile`, `listPendingLandlords`, `approveLandlord`, `getAuditLogs` |
| — (ops) | — | — | `getHealth` |
| US14 | UC-17 | SCR-CHAT-01, SCR-CHAT-02 | `startConversation`, `listMyConversations`, `getConversation`, `getConversationMessages`, `sendMessage`, `markConversationRead`, hub `/hubs/chat` |
| US15 | UC-25 | SCR-ACC-01, SCR-ACC-03 | `updateMyProfile`, `getCurrentUser` |
| US17 | UC-50, UC-51, UC-52 | SCR-AI-01 | `sendAssistantMessage`, `listAssistantConversations`, `getAssistantConversationMessages`, `confirmAssistantAction`, `cancelAssistantAction` |
| US18 | UC-19, UC-26, UC-42 | SCR-ROOM-04, SCR-ACC-04, SCR-ADM-03 | `reportUser`, `listMyReports`, `listReports`, `resolveReport` |
| US19 | UC-40, UC-45 | SCR-ADM-01 | `listPendingLandlords`, `approveLandlordAdmin`, `rejectLandlord`, `listAdminUsers`, `getAdminUser`, `lockUser`, `unlockUser` |
| US20 | UC-42 | SCR-ADM-01, SCR-ADM-03 | `listReports`, `getReportDetail`, `resolveReport`, `reportUser` (optional `conversationId`) |
| US15 | UC-53, UC-54, UC-55, UC-56, UC-57 | — (MAUI screens tracked in Chặng C) | `createPaymentOrder`, `listMyPaymentOrders`, `getMyPaymentOrder`, `createPaymentAttempt`, `cancelPaymentOrder`, `launchPaymentCheckout`, `handlePaymentReturn`, `receiveSepayPaymentNotification`, `listLandlordDepositReceipts`, `listAdminPaymentOrders`, `getAdminPaymentOrder`, `resolvePaymentOrderReview` (staged in `docs/api/openapi.payment.proposed.yaml`, promoted to `openapi.yaml` in Chặng B per ADR-016) |
| US21 | UC-44 *(+ Admin Dashboard & Campus Master-Data)* | — *(UI in T21.2)* | `getAdminDashboardSummary`, `listAdminCampuses`, `getAdminCampus`, `updateAdminCampus`, `getAuditLogs` |
