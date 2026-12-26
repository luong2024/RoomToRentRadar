# Product Requirements Document (PRD) — RoomToRentRadar

<!--
CONTEXT NOTE (2026-11-12) — scope change log, newest last:
- 2026-11-11: US14 in-app chat added by the team (PO stories stay US01–US13). Admin console = supporting capability, not a story.
- 2026-11-12: English/Vietnamese language switch added as cross-cutting capability (NFR-08); "Vietnamese UI" removed from §5.2 out-of-scope.
- 2026-11-12: course scope — Android only, no store/APK distribution, no public hosting (NFR-09, ADR-013).
- Story points for US14–US21 are aligned with the Google Sheet backlog.
- AC text of US01–US13 is copied from the plan sheet; never reword it — clarifications go below each story.
- 2026-12-23: Synced with Google Sheet: US15 is exclusively Online room deposit payment (8 SP, ADR-016); US16 (Room rating/review & sentiment map pins, 8 SP) and US19 (Admin landlord verification & user management, 5 SP) added; Sprint 2–4 planned features (nearby amenities, area security, roommate sharing, odd-job marketplace, rideshare matching) restored to product scope; US08 retains direct publication (ADR-011).
-->

| Field | Value |
|---|---|
| Product | RoomToRentRadar — Student Room Rental Radar |
| Team | Group 2 — Software Development Process Training Course (ICTU) |
| Product Owner | Vũ Huy Lượng (instructor) |
| Scrum Master | Nguyễn Văn Tuân |
| Status | Draft v1.0 — 2026-11-11 |
| Source of truth for scope | `06. Project Plan - Group 2.xlsx` (sheet *Sprint 1* = full MVP backlog US01–US13) |
| Related docs | [business-analysis.md](business-analysis.md) · [use-cases.md](use-cases.md) · [erd.md](erd.md) · [system-architecture.md](system-architecture.md) · [ui-ux-spec.md](ui-ux-spec.md) · [api/openapi.yaml](api/openapi.yaml) · [adr/](adr/index.md) |

> **Reading rule for AI agents:** this file defines *what* and *why*. Exact field names live in [erd.md](erd.md), exact endpoints in [api/openapi.yaml](api/openapi.yaml), business rules (`BR-*`) in [business-analysis.md](business-analysis.md). If two documents disagree, stop and ask — do not guess.

---

## 1. Vision

> *"Rightmove for ICTU students."* A mobile app where students find **verified** rooms near their campus in minutes — browse, filter, draw an area on the map, compare, save, get alerted, and contact the landlord safely — instead of scrolling through unverified Facebook/Zalo groups.

Reference product: **Rightmove** (rightmove.co.uk). We adopt its proven patterns — location-first search, draw-a-search, rich listing pages, favourites, saved searches with alerts, agent (landlord) portal with moderation — and adapt them to the Vietnamese student rental market (VND prices, utilities priced per kWh/m³, motorbike commute, Zalo as the default messenger).

## 2. Problem statement

| Today (as-is) | Consequence |
|---|---|
| Rooms are advertised in Facebook groups, Zalo groups, flyers on walls. | Information is scattered, outdated ("đã cho thuê"), and hard to compare. |
| No verification of landlords or listings. | Scams (fake deposits), misleading photos, hidden fees. |
| Prices exclude utilities (electricity, water, internet, parking). | Students cannot compute the real monthly cost. |
| No notion of "distance to my campus". | Students waste time visiting rooms that are too far. |

## 3. Goals & success metrics

| ID | Goal | Metric | Target (from Project Plan) |
|---|---|---|---|
| G1 | Deliver the full MVP backlog | % of US01–US13 meeting all AC | 100% |
| G2 | Quality before handover | Defects at acceptance | 0 Critical, ≤ 3 High; ≥ 95% stories meet AC |
| G3 | Stakeholder satisfaction | PO + pilot-user satisfaction | ≥ 90% |
| G4 | Pilot adoption | Pilot users / verified listings | 50 pilot users, 100 verified listings, 3 faculties |
| G5 | Trust | Share of listings in the feed that are verified | 100% (unverified listings are never shown) |

## 4. Users (personas — details in [business-analysis.md §4](business-analysis.md#4-personas))

| Persona | Role in system | Primary job-to-be-done |
|---|---|---|
| **Student** (ICTU and other Thái Nguyên University students) | `Student` | Find a safe, affordable room near campus fast. |
| **Landlord** | `Landlord` (unverified → verified by Admin) | Fill rooms quickly with reliable tenants. |
| **Admin / Moderator** (university staff or team) | `Admin` | Keep the platform trustworthy: approve landlords, moderate listings and reports. |
| **Guest** | anonymous | Browse before deciding to sign up. |

## 5. Scope

### 5.1 In scope — MVP & Planned Sprints

The Sprint 1 backlog covers `US01–US21` (`109 SP` total on the Google Sheet), where `US15` is **Online room deposit payment** (`8 SP`, `ADR-016`). English/Vietnamese in-app language switching (`BR-I18N-01..04`) is a cross-cutting usability requirement (`NFR-08`) rather than a separate `US15` story.

Per the `Project Plan` sheet (4-Sprint release roadmap), the full product scope also includes Sprint 2–4 capabilities: nearby amenities, area security information, roommate sharing, odd-job marketplace, and rideshare matching (scheduled in Sprints 2–4).

On 2026-11-29 the team also added to US05: user location on the map, a quick radius around the campus, *Search this area* and in-app directions to a room (task T05.4).

| Epic | ID | User story (short) | SP | Priority |
|---|---|---|---|---|
| E1 Discovery | **US01** | Browse verified rooms near my campus | 5 | Must |
| E1 Discovery | **US02** | View full room details | 4 | Must |
| E1 Discovery | **US03** | Photo gallery and 360° view | 3 | Must |
| E2 Search | **US04** | Search by price, area, room type, distance | 6 | Must |
| E2 Search | **US05** | Draw an area on the map and search inside it | 6 | Must |
| E3 Decide | **US06** | Save favourite rooms | 4 | Must |
| E2 Search | **US07** | Alerts for new rooms matching a saved search | 5 | Must |
| E4 Landlord | **US08** | Publish a room listing with photos | 6 | Must |
| E3 Decide | **US09** | Travel time from room to campus | 3 | Must |
| E3 Decide | **US10** | Compare up to 3 rooms side by side | 3 | Must |
| E1 Discovery | **US11** | House rules and building regulations | 3 | Must |
| E5 Trust | **US12** | Report a suspicious/inaccurate listing | 2 | Must |
| E5 Trust | **US13** | Register, sign in, role-based access | 5 | Must |
| E6 Contact | **US14** | In-app chat with the landlord | 5 | Must |
| E8 Payment | **US15** | Pay room reservation deposit online via sandbox gateway | 8 | Must |
| E3 Decide | **US16** | Rate and review rooms with sentiment map pins | 8 | Must |
| E7 Assistant | **US17** | Role-aware AI assistant inside the app | 13 | Must |
| E5 Trust | **US18** | Report suspicious listings or abusive users and track submitted reports *(extends US12)* | 5 | Must |
| E5 Trust | **US19** | Admin review/approve landlord registrations & manage user accounts | 5 | Must |
| E5 Trust | **US20** | Unified Admin moderation center for listing & user reports *(extends US12/US18)* | 5 | Must |
| E5 Trust | **US21** | Admin dashboard summary, campus master-data management & audit log viewer | 5 | Must |

> **Supporting capabilities:**
> - **Bilingual UI (EN/VI, `NFR-08`):** switchable in-app (`Account → Language`, `UC-25`, `BR-I18N-01..04`).
> - **Admin console inside the mobile app:** role-gated `Moderation` tab with **Users** and **Reports** queues (`UC-40`, `UC-42`, `UC-44`, `UC-45`).

### 5.2 Out of scope for this release (Post-MVP backlog)

Per the `Project Plan` sheet (`D11`) and operational constraints (`ADR-013`), the following are out of scope for this release — do **not** implement:
short-term rental, internet sharing, administrative-procedure assistant, contract-clause scanning, utility consumption prediction, in-app booking of viewings, voice or background navigation and live traffic, reviews/ratings of landlords, chat attachments (images/files), user blocking, web front-end, **password reset by e-mail** (pilot workaround: Admin resets via a support script), **in-app account deletion** (becomes mandatory only if published on Google Play — ADR-013), machine translation of user-written content (titles, descriptions, chat), languages other than English and Vietnamese.

> Note: US10 AC2 requires a **"security score"**. Because area-security data is out of scope, the MVP defines it as a **listing-level Safety Score (0–5)** computed from landlord-declared safety features (shown as "Not verified" on direct-published listings until confirmed by Admin; a standalone Admin safety audit is post-MVP) — see `BR-LST-08`.

Automated online refunds, wallet/escrow holding of funds and automated landlord payouts remain out of scope — deposit exceptions go through `RequiresReview` and manual `ResolveOffline` ([ADR-016](adr/adr-016-payment-architecture.md), `BR-PAY-14`).

## 6. Functional requirements (by story)

Acceptance Criteria (AC) are copied **verbatim** from the project plan. "Clarifications" are binding product decisions made by the team to remove ambiguity; each links to a business rule.

### US01 — Browse verified rooms near my campus
*As a student, I want to browse a list of verified rental rooms near my campus so that I can compare options quickly.*
- AC1: The list is sorted by distance from the selected campus by default.
- AC2: Each card shows title, monthly rent, area, distance to campus, and verification badge.
- AC3: The list loads within 3 seconds for up to 500 listings.
- AC4: Only listings with status Available and Verified are displayed.

Clarifications:
- "Selected campus" = the user's campus (profile for signed-in users; device preference for guests); default **ICTU** (`BR-CMP-01..03`).
- Distance on cards is **straight-line (Haversine)** distance to the selected campus, shown as e.g. "1,2 km" (`BR-SRCH-03`). Real travel time is US09 (detail screen only).
- Infinite scroll, page size 20 (`BR-SRCH-05`). Card also shows the cover thumbnail (Rightmove pattern) and a favourite heart (US06).
- A listing is **Verified** when published by an active verified landlord (`Users.IsVerified = true`, not locked by Admin, `VerifiedAtUtc` recorded on first publication — `BR-LST-06`). The listing verification badge reflects this verified-landlord trust gate and is distinct from Safety Score verification (`IsSafetyVerified`, `BR-LST-08`).

### US02 — View room details
*As a student, I want to view the full details of a room so that I can decide whether it suits me.*
- AC1: Details include description, rent, deposit, area, room type, amenities, address, landlord contact, and house rules.
- AC2: The screen shows the listing status and the last-updated date.
- AC3: If the listing is unavailable, the app shows a message and suggests similar rooms.
- AC4: Only signed-in users can see the landlord's phone number.

Clarifications:
- Also shows **monthly cost breakdown** (rent + electricity/water/internet/parking pricing), available-from date, furnishing, max occupants, Safety Score (`BR-LST-03`, `BR-LST-08`).
- "Landlord contact" = landlord display name + **Call**, **Zalo**, **Chat** actions. Phone/Zalo/Chat require sign-in; guests see a "Sign in to contact" prompt (`BR-CNT-01`).
- "Unavailable" = status `Rented` or `Unpublished` (shown with a banner); `Suspended` listings are hidden from the public (`BR-LST-04a`). Similar rooms algorithm: `BR-LST-10`.

### US03 — Photo gallery and 360° view
- AC1: The gallery supports at least 8 photos per listing.
- AC2: 360° photos open in an interactive viewer.
- AC3: Images are cached and load progressively.
- AC4: A placeholder is shown when a listing has no photo.

Clarifications: up to 20 standard photos + up to 3 panoramas per listing (`BR-MED-01`); server now generates distinct thumb (≤400 px/≤60 KB) and medium (≤1280 px/≤300 KB) JPEG renditions (T03.3, ADR-008 2026-12-03 amendment); the original stays available for the 360° viewer; EXIF Orientation is normalized server-side before metadata stripping. 360° = equirectangular JPEG or PNG at 2:1 (±2%) rendered with Pannellum ([ADR-008](adr/adr-008-media-storage-and-360-viewer.md), `BR-MED-02`). The gallery DTO and API (`getRoomDetail.photos[]`, static `/media/*`) are unchanged; T03.1 makes no UI change.

### US04 — Search by filters
- AC1: Filters include price range, area range, room type, and maximum distance to campus.
- AC2: Filters can be combined and results update within 2 seconds.
- AC3: The result count and active filters are always visible.
- AC4: The Clear filters action restores the full list.

Clarifications: sort options = distance (default), price ↑, price ↓, newest (`BR-SRCH-04`). Active filters shown as removable chips (Rightmove/Airbnb pattern).

### US05 — Draw an area on the map
- AC1: The app lets the user draw a polygon and search within it.
- AC2: Results are ordered by price or distance as selected.
- AC3: Each room is shown as a pin with a preview card.
- AC4: The drawn area can be saved as a named search.

Clarifications:
- The map shows OpenStreetMap tiles ([ADR-006](adr/adr-006-maps-and-spatial-search.md)) and requires sign-in; guests see a sign-in prompt (`BR-AUTH-07`).
- The map starts at the user's position when allowed, otherwise at the selected campus (`BR-LOC-01..02`).
- A polygon is drawn by tapping vertices (3–20 points, `BR-SRCH-07`); filters from US04 apply on top of it. Team additions: quick radius (`BR-SRCH-09`) and *Search this area* (`BR-SRCH-10`).
- Tapping a pin shows a preview card; tapping the card opens the room details in a sheet over the map, without leaving the screen.
- A saved area becomes a **Saved Search** (same entity as US07); the button stays locked until saved searches are available.
- Team addition: directions to a room inside the app (`BR-DIR-01..04`, [ADR-007](adr/adr-007-routing-and-travel-time.md)).

### US06 — Save favourite rooms
- AC1: A heart icon adds or removes a room from favourites.
- AC2: Favourites sync across devices through the user account.
- AC3: The favourites screen shows the current price and availability of each room.
- AC4: Removing a favourite can be undone within 5 seconds.

Clarifications: requires sign-in (`StudentPolicy`); guest tapping the heart icon is prompted to sign in and the action resumes after login (`BR-FAV-01..04`).

### US07 — New-listing alerts
- AC1: Push notifications can be enabled for any saved search.
- AC2: An alert is sent within 15 minutes of a matching listing being published.
- AC3: Users can pause or delete an alert at any time.
- AC4: No more than 3 alerts are sent per saved search per day.

Clarifications: "published" = the moment a listing first becomes `Available`: `PublishedAtUtc` is assigned on the first successful publication (verified landlord `CreateListing`, or the first `Republish` of a migrated legacy listing); later `MarkAvailable`/`Republish` operations do not send a new alert (`BR-ALR-02..03`). *(Updated: verified landlords publish directly; pre-publish Admin listing approval queue is retired — see US08 AC2 and ADR-011)*. Each alert also lands in the in-app **Notifications** inbox; when the daily cap is hit, matches are kept in the inbox only (`BR-ALR-01..06`).

### US08 — Publish a room listing (landlord)
- AC1: Required fields are title, address, rent, deposit, area, room type, and at least 3 photos.
- AC2: *(Updated — listing approval queue retired)* Verified landlords publish listings directly; post-publish moderation is handled via the Admin *Reports* queue (US12).
- AC3: The landlord can edit or unpublish the listing at any time.
- AC4: Images must be JPG or PNG and at most 10 MB each.

Clarifications: only **verified landlords** can publish (`BR-AUTH-03`); the server re-checks the account in the database at create/edit/mark-available/republish and returns `403` if verification was revoked or the account is locked (`BR-LST-06`, `BR-ADM-02`). A valid create publishes immediately as `Available` (no Admin pre-approval), records `PublishedAtUtc`/`VerifiedAtUtc` on first publication with `VerifiedByUserId = null` and `IsSafetyVerified = false`, and the success screen states the listing is published publicly, not submitted for review. First publication triggers US07 saved-search alerts; `MarkAvailable` and later `Republish` operations do not re-trigger them (first `Republish` of a migrated legacy room still does). The landlord can edit directly, switch `Available ⇄ Rented`, and `Unpublish`/`Republish`; material edits do not enter a pre-publish queue (`NeedsReReview` is deprecated and stays `false` — `BR-LST-05`). Post-publish moderation happens through user reports (`US12` → Admin Reports queue → `Suspended`; `BR-RPT-04..05`); a suspended listing is terminal for the landlord in US08 MVP (no Resubmit/self-restore; Admin unsuspend is deferred to US20). Location is set by dropping a pin on the map (no paid geocoding).

### US09 — Travel time to campus
- AC1: The detail screen shows distance and estimated travel time by motorbike, bus, and walking.
- AC2: The estimate uses the campus selected in the user profile.
- AC3: If routing is unavailable, the app shows the straight-line distance instead.

Clarifications: routing via OpenRouteService (free tier) cached per (room, campus, mode); bus time is a labelled estimate (`BR-TRV-01..04`, [ADR-007](adr/adr-007-routing-and-travel-time.md)).

### US10 — Compare up to three rooms
- AC1: Users can add up to 3 rooms to the comparison table.
- AC2: The table compares rent, deposit, area, distance, amenities, and security score.
- AC3: The comparison can be shared as an image.

Clarifications: the compare tray lives on the device (no sign-in needed) and the table highlights the best value per row (`BR-CPR-01..03`).

### US11 — House rules
- AC1: The detail screen lists quiet hours, guest policy, cooking rules, and parking rules.
- AC2: Rules are shown before the user contacts the landlord.
- AC3: The landlord can update the rules, and changes are versioned.

Clarifications: "shown before contact" = the House Rules section is placed above the contact bar content and the first contact action in a session shows a one-time rules summary sheet (`BR-HR-01..03`).

### US12 — Report a listing
- AC1: A Report action is available on every listing.
- AC2: The user chooses a reason and adds an optional note.
- AC3: The report is sent to the moderation queue and a confirmation is shown.

Clarifications: requires sign-in (anti-spam); one open report per user per listing (`BR-RPT-01..05`).

### US13 — Authentication & RBAC *(backend done on develop2)*
- AC1: Users can sign up and sign in using email/password or ICTU student SSO.
- AC2: The system issues JWT access and refresh tokens and enforces role-based permissions (Student, Landlord, Admin).
- AC3: Protected actions (publishing listings, viewing landlord phone numbers, saving favourites) require authentication.
- AC4: Passwords are encrypted and invalid login attempts return clear error messages.

Locked rules: `BR-AUTH-01..07` (originally in `.agents/plans/US13_BACKEND_PLAN.md`, consolidated in BA doc).

### US14 — In-app chat with the landlord *(team addition)*
*As a student, I want to chat with the landlord inside the app so that I can ask questions without sharing my phone number.*
- AC1: A signed-in student can start a conversation from any Available listing; the listing is pinned at the top of the conversation.
- AC2: Messages are delivered in real time while both users are online, and as a push notification when the recipient is offline.
- AC3: Both users see the conversation list with the last message, time, and unread count.
- AC4: Message history is kept and loads progressively (newest first).

Rules: `BR-CHT-01..07`, [ADR-009](adr/adr-009-in-app-chat.md). Text only in MVP.

### US16 — Rate and review rental rooms & sentiment map pins
*As a student, I want to rate and review rental rooms and see review sentiment visually on the map, so that I can quickly spot high-quality rooms and avoid problematic ones.*
- AC1: Signed-in students can submit 1 rating (1–5 stars) + optional review text (≤ 500 chars) per room and edit/delete their own review.
- AC2: Room detail displays average rating, review count, star breakdown, and paginated reviews (newest first); room cards show average rating badge.
- AC3: On the map, room pins are color-coded by rating tier (e.g., low < 2.5★: red/dark warning; medium 2.5–3.9★: amber/orange; high ≥ 4.0★: green/bright; unrated: neutral gray/blue) with a clear map legend and WCAG AA contrast.
- AC4: Landlords cannot rate their own rooms; duplicate reviews from the same student on the same room are rejected (`409`).

Clarifications: `BR-REV-01..04`, `RoomReviewsController` / `0011_room_reviews.sql`.

### US17 — Role-Aware AI Assistant *(team addition)*
*As a user (student, landlord, or admin), I want a role-aware AI assistant inside the app that can navigate screens and execute actions on my behalf, so that I can complete tasks faster through natural language.*
- AC1: The assistant is accessible from a persistent entry point and adapts its capabilities strictly to the signed-in role (`Guest` / `Student` / `Landlord` / `Admin`); it never bypasses server RBAC.
- AC2: For Students, the assistant can search/filter rooms, navigate to Map/Detail/Compare/Saved screens, explain room value comparisons, and pre-fill search filters.
- AC3: For Landlords, the assistant can navigate to listing management, draft listing info/house rules, and trigger status changes (`Available` / `Rented` / `Unpublished`).
- AC4: For Admins, the assistant can summarize pending landlords/open reports and navigate directly to review/resolution screens.
- AC5: Every mutating action requires explicit user confirmation (preview card + Confirm/Cancel) before execution; when offline or LLM quota fails, a graceful fallback message is shown (mock adapter available in Development).

Clarifications: `BR-AI-01..06`, `ADR-015`, `SCR-AI-01`. Authenticated users persist chat history and pending confirmation actions in SQLite; `Guest` runs stateless per session. Landlord drafts pre-fill `ListingEditorPage` / `HouseRulesEditorPage`; `change_listing_status` uses 2-phase confirmation (`POST /api/assistant/actions/{actionId}/confirm`) with `If-Match`. Admin tools are read/summarize + navigate only.

### US18 — Report listings & abusive users + My Reports
*As a signed-in user, I want to report both suspicious listings and abusive users and track the status of reports I submitted, so that I know my reports are being handled transparently.*
- AC1: Signed-in users can report a listing (existing flow) OR a user (landlord/student from listing detail or chat) by selecting a category reason and adding a note (required for Other).
- AC2: Users cannot report themselves and cannot have more than one Open report against the same target.
- AC3: A "My Reports" screen (under Account) lists all submitted reports with target summary, type (Listing/User), reason, submitted date, current status (Open, Dismissed, ActionTaken), and Admin resolution note when resolved.
- AC4: Reporter receives an in-app/push notification when their report status changes.

Clarifications: extends US12 (`BR-RPT-01..08`); reporting Admin accounts is rejected (`400 VALIDATION_FAILED`); Listing and User reports share the daily 10-report UTC+7 quota (`BR-RPT-02`); reporter notifications carry `targetType = Report` (`targetId = reportId`) for deep-linking to *My Reports*.

### US19 — Admin landlord verification & user account management
*As an admin, I want to review and approve or reject landlord registrations and manage user accounts, so that only legitimate landlords can publish listings on the platform.*
- AC1: Admin sees a queue of pending landlord registrations (`IsVerified = false`) with full name, email, phone number, and registration date.
- AC2: Admin can Approve (sets `IsVerified = true`, enables listing publishing immediately) or Reject (requires reason); landlord receives a notification.
- AC3: Admin can search users by role/status and Lock/Suspend or Unlock violating accounts (revoking active refresh tokens immediately).
- AC4: Every admin action writes an immutable entry to `AuditLogs` and is strictly protected by `AdminPolicy` (`403` for non-admin).

Clarifications: `BR-ADM-01..04`, `UC-40`, `UC-45`, `SCR-ADM-01` (*Users* tab). Critical Level-1 trust gate under direct publication (`ADR-011`).

### US20 — Unified Admin Moderation Center for Listing & User Reports
*As an admin, I want to review and resolve listing and user reports in a unified moderation center, so that scam listings and bad actors are removed quickly under post-moderation.*
- AC1: Admin views a filterable queue of reports by target type (`Listing` / `User`), reason, and status (`Open`, `Dismissed`, `ActionTaken`).
- AC2: Report detail displays full context: reported listing/user info, reporter note, violation history count, and related chat snippet (if reported from chat).
- AC3: Admin can Dismiss (with optional note) or take enforcement action (`SuspendListing`, `WarnUser`, or `LockUser`) with mandatory reason; concurrent resolution uses ETag/optimistic concurrency (`412`).
- AC4: Resolving a report notifies both the reporter and (when action is taken) the affected user/landlord, and logs to `AuditLogs`.

Clarifications: extends US12/US18 (`BR-RPT-04`, `BR-RPT-08`, `BR-RPT-09`, `BR-CHT-02`, `ADR-012`); target-scoped enforcement (`Listing` → `SuspendListing` or `WarnUser`; `User` → `WarnUser` or `LockUser`); `violationHistoryCount` counts prior `ActionTaken` reports across the subject account (user reports + landlord's listing reports, excluding the current report); `chatSnippet` is included only when a user report attaches a verified `conversationId` (`BR-CHT-02`).

### US15 — Pay room deposit online (T15.1)
*As a signed-in student, I want to pay a room deposit online so that I can reserve a verified room safely.*
- AC1: A signed-in student can start an online deposit for an `Available` room whose `DepositVnd > 0` owned by a verified, non-locked landlord; the server snapshots `AmountVnd = Rooms.DepositVnd` (`Currency = VND`, client never sends amount/currency), creates a single active payment order that holds the room exclusively for 15 minutes, allows one active order per student, and returns a short-lived system-browser checkout launch URL (the raw launch URL is returned once on order/attempt creation and never persisted or re-served; only its SHA-256 hash is stored, so a new launch URL requires a new payment attempt).
- AC2: The student can open the SePay Payment Gateway Sandbox checkout page in the system browser, retry with up to 3 payment attempts per order, cancel an active order only after the server verifies with SePay that it is not `CAPTURED`, and view server-authoritative payment order status/history (the browser return deep-link is only a UX signal; no offline cache is used as truth for payment status). Each new attempt returns a fresh one-time launch URL; `getMyPaymentOrder`, idempotent create replay and cancel return no launch URL; a failed attempt marks only that attempt `Failed` and the order stays active while attempts and time remain (retry allowed); the order becomes `Failed` only on a verified order-level terminal failure or when the final 3rd attempt fails and no attempts remain; timeouts never mark `Failed`.
- AC3: Payment success applies only from an authenticated SePay IPN (`X-Secret-Key`) or trusted reconciliation (amount, currency `VND`, and reference match for an active order (`Created`/`Pending`) matching any attempt's `ProviderOrderRef`): one atomic SQLite transaction marks the payment order and matched attempt `Succeeded` (other non-terminal attempts `Expired`), moves the room `Available → Rented` (ADR-016 extends ADR-011), and creates bilingual in-app/push notifications (`DepositPaymentSucceeded` for the student, `RoomDepositReceived` for the landlord, `targetType = PaymentOrder`).
- AC4: Duplicate, mismatched, late or voided payment evidence is never silently accepted: duplicate IPN is acknowledged idempotently without double effects; amount/currency mismatch, late success after `Expired`/`Cancelled`/`Failed`, `TRANSACTION_VOID` after `Succeeded`, a room no longer `Available`, or concurrent contradictory evidence for a known order moves the order to `RequiresReview`; an IPN whose reference matches no order is recorded as `UnmatchedOrder` with no order mutation; an invalid/missing `X-Secret-Key` returns `401` with no state change and is logged as `RejectedAuth` without raw JSON or PII (rejected-auth rows may store a null provider event key when no parseable event id exists). A verified terminal provider failure for one attempt marks only that attempt `Failed`; the order becomes `Failed` only on a verified order-level terminal failure or final 3rd attempt failure (hold released, other non-terminal attempts `Expired`), and timeouts never mark attempt/order `Failed`.
- AC5: A verified landlord sees only own `Succeeded` deposit receipts (no payer PII, card/provider internals or raw payloads); an Admin can list/inspect orders and resolve `RequiresReview` with `If-Match` via `ConfirmSucceeded` (only when amount/currency match, `ReviewReasonCode != TransactionVoid`, the room is still `Available`, and no other active (`Created`/`Pending`) `PaymentOrder` exists for the same `RoomId`, checked in the same `BEGIN IMMEDIATE` transaction; else `409 PAYMENT_INVALID_STATE`; a `TransactionVoid` review is rejected even if the room later becomes `Available` through normal landlord/room moderation flow) or `ResolveOffline` (trimmed note 5–500 chars; manual refund outside the system; attempts unchanged; after `TRANSACTION_VOID` following `Succeeded` the room remains `Rented` with no automatic revert and only `ResolveOffline` resolves the review), audited via `AuditLogs`; automated online refunds, wallet/escrow and landlord payouts stay out of scope.

Rules: BR-PAY-01..15; ADR-016; API contract in docs/api/openapi.yaml (promoted from the T15.1 proposed contract in T15.2); UC-53..UC-57.

### US21 — Admin Dashboard, Master-Data Management & Audit Log Viewer
*As an admin, I want an administration dashboard, master-data management, and audit log viewer, so that I can monitor platform health and trace administrative actions.*
- AC1: Admin Dashboard displays key real-time counters: total users by role, pending landlords, active/suspended listings, open reports, and low-rated (< 2.5★) flagged listings.
- AC2: Admin can view/update reference campus data (name, address, verified coordinates) without redeploying the server.
- AC3: Admin can browse and filter `AuditLogs` by actor, action type, and date range with pagination.
- AC4: All dashboard/master-data/audit endpoints enforce `AdminPolicy` and return standard `ProblemDetails` on errors.

Clarifications: `T21.1` delivers the backend APIs (`BR-ADM-05..07`, `BR-AUD-01..02`, `BR-CMP-01`, `ADR-012`): `getAdminDashboardSummary` queries real-time counts from `Users`, `Rooms`, `ListingReports`, and `RoomReviews` (`AVG(Rating) < 2.5`); campus updates persist to SQLite with strong `If-Match`/`ETag` optimistic concurrency and immediately reflect in public `listCampuses`; `getAuditLogs` extends `AuditLogsController` with `actor` filtering and validation. Admin UI screens belong to `T21.2`.

## 7. Non-functional requirements

| ID | Category | Requirement |
|---|---|---|
| NFR-01 | Performance | Listing first page visible ≤ 3 s on a mid-range Android over 4G, dataset ≤ 500 Available listings (US01 AC3). Cached page visible ≤ 1 s. |
| NFR-02 | Performance | Filter change → updated results ≤ 2 s (US04 AC2). API p95 for search ≤ 300 ms at 1,000 listings. |
| NFR-03 | Performance | Thumbnails ≤ 60 KB; medium images ≤ 300 KB; list scroll at 60 fps (no layout jank). |
| NFR-04 | Timeliness | Alerts delivered ≤ 15 min after publication (US07 AC2); chat delivery ≤ 2 s online. |
| NFR-05 | Security | OWASP ASVS L1 basics: PBKDF2 passwords, JWT 30 min + rotating refresh 7 days, HTTPS outside Development, rate limiting on auth/report/chat endpoints, no secrets in source. GUARDRAILS 1.5.x apply. |
| NFR-06 | Privacy | Store the minimum personal data: no national ID, no student GPS history; landlord phone exposed only to signed-in users; chat visible only to its two participants and Admin on report. |
| NFR-07 | Availability | Read features degrade gracefully offline: last list page, viewed details, favourites and conversations are served from the on-device cache with an "offline" banner. |
| NFR-08 | Usability | Bilingual UI: English (en-US) and Vietnamese (vi-VN), switchable in-app (`BR-I18N-01..04`, `UC-25`, `SCR-ACC-03`); strings in `.resx`; touch targets ≥ 48 dp, WCAG 2.2 AA contrast, every list has loading/empty/error states. |
| NFR-09 | Platform | Android 7.0+ (API 24) is the only tested target, demonstrated on the emulator and team phones (ADR-013; no store or APK distribution). Code stays cross-platform, but iOS is not built or tested (no Mac / Apple Developer account); Windows/MacCatalyst not supported in MVP. |
| NFR-10 | Maintainability | Hexagonal architecture rules in `.agents/GUARDRAILS.md`; ≥ 80% line coverage on Domain/Application; CI green on every PR to `develop2`. |
| NFR-11 | Cost | Only free tiers/free OSS (see [ADR index](adr/index.md)); budget sheet caps paid cloud at 11 M VND. |

## 8. Assumptions & dependencies

- A1: ICTU student SSO is **Google sign-in (OIDC)** restricted to the `ictu.edu.vn` Google Workspace domain; student e-mails look like `DTC235210045@ictu.edu.vn`. The team registers its own Google Cloud OAuth client; the mock verifier is used in Development only.
- A2: Campus coordinates are seeded in [erd.md §4.1](erd.md#41-campuses-reference-seeded) (ICTU baseline `21.5851, 105.8066` + 7 other Thái Nguyên University campuses from OpenStreetMap); the team verifies them before release (see [business-analysis.md §9](business-analysis.md#9-open-questions)).
- A3: The OpenStreetMap tile server is reachable from the demo network (no key or billing account, [ADR-006](adr/adr-006-maps-and-spatial-search.md)); directions and travel time need a free openrouteservice key ([ADR-007](adr/adr-007-routing-and-travel-time.md)).
- A4: Pilot data (100 listings) is entered by real landlords or by the team on their behalf.

## 9. Release & acceptance

- Definition of Done per story: all AC demonstrated on Android, unit tests green, guardrail checklist passed, PR reviewed and merged into `develop2`.
- Release candidate = `develop2` merged into `group-2-main` after integration testing (Project Plan week 11).
