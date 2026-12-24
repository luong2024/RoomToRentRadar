# Business Analysis — RoomToRentRadar

<!--
CONTEXT NOTE (2026-11-12): BR IDs are permanent — never renumber or reuse. New areas get a new prefix; BR-I18N was inserted
as §7.2a so existing section numbers and links stay valid. §10 is the shared list of external services for the whole team.
BR-PAY was added as §7.16 on 2026-12-15 (US15) without renumbering existing sections.
-->

| Field | Value |
|---|---|
| Status | Draft v1.0 — 2026-11-11 |
| Owner | Group 2 |
| Scope | MVP (US01–US21) as defined in [prd.md](prd.md) |

> **For AI agents:** §7 *Business Rules Catalog* is the authoritative list of domain rules. Every rule has a stable ID (`BR-<AREA>-NN`). Code comments, tests and specs must reference these IDs (e.g. `// BR-LST-04`). Never invent a rule that is not here — add it to this file first (via PR) and reference it.

---

## 1. Business context

ICTU (University of Information and Communication Technology, Thái Nguyên University) has ~5,000 students who mostly rent rooms in the surrounding wards (Quyết Thắng, Tân Thịnh, Thịnh Đán, Phan Đình Phùng). The rental market is informal: individual landlords post on Facebook groups ("Phòng trọ Thái Nguyên", "Tìm trọ ICTU") and Zalo; there is no verification and no structured data.

RoomToRentRadar introduces a **two-sided marketplace with a trust layer**:

```
 Verified Landlords ──publish directly to Available──▶ Students
   ▲ (Admin verifies accounts, UC-40)                        │
   └────────── contact (call / Zalo / in-app chat) ◀─────────┘
        Students ──reports (US12)──▶ [ Reports queue (Admin, UC-42) ] ──suspend──▶ Suspended
```

## 2. Reference & competitor analysis

| Product | What we take | What we do differently |
|---|---|---|
| **Rightmove** (UK, primary reference) | Location-first search; radius + filters + sort; **Draw-a-search**; list ⇄ map toggle; rich listing page (gallery, virtual tour, key features, letting details: deposit, available date, furnishing); ♥ save; **saved search + instant/daily alerts**; "Contact agent"; report listing; agent portal (Rightmove Plus) with listing management. | Distance is to the **student's campus**, not a city; prices in VND incl. utilities; motorbike commute; Zalo + in-app chat instead of e-mail enquiry; **side-by-side compare** (Rightmove has none). |
| **UniHomes / StuRents** (UK student lettings) | "Search near my university" as the first-class entry point; bills-inclusive pricing; student-specific badges. | Campus is a profile setting with a quick switcher chip. |
| **Phongtro123, Chợ Tốt Nhà (nhatot.com)** (VN) | Vietnamese vocabulary and room types (phòng trọ, chung cư mini, nhà nguyên căn); price shown as "2,5 triệu/tháng"; Zalo button. | Mandatory verification; no unverified posts in the feed; structured utilities and house rules. |
| **Facebook / Zalo groups** (status quo) | Social proof, speed. | Structure, trust, alerts, comparison. |

## 3. Stakeholders

| Stakeholder | Interest | Involvement |
|---|---|---|
| Product Owner (Vũ Huy Lượng) | Product vision, backlog priority, acceptance | Sprint Review, backlog refinement |
| Group 2 Scrum Team | Deliver MVP | Daily work |
| ICTU Student Affairs / Academic Affairs Office | Student safety, accommodation policy, campus data | Requirements interviews, UAT |
| University IT staff | SSO integration, campus map data | Integration support |
| Students (end users) | Find rooms fast & safely | Interviews, usability tests, UAT |
| Landlords (end users) | Fill rooms quickly | Interviews, UAT |

## 4. Personas

**P1 — Minh, 2nd-year ICTU student (Student).** Budget 1.5–2.5 M VND/month, rides a motorbike, phone-only, mobile data. Wants: ≤ 2 km from campus, private bathroom, air-conditioning, no curfew. Pain: fake photos, hidden electricity prices (some landlords charge 4,000 ₫/kWh vs. state price ~3,000 ₫), rooms already taken.

**P2 — Lan, freshman (Student), new to Thái Nguyên.** Cannot visit many rooms; relies on photos/360° and safety information; parents worry about safety (CCTV, gated entrance, owner on site). Will share comparisons with parents (US10 AC3).

**P3 — Cô Hoa, landlord with 12 rooms (Landlord).** 50+, uses Zalo daily, not tech-savvy. Wants: post quickly from her phone, get calls/Zalo from serious students, mark rooms as rented. Pain: long forms, typing on phone.

**P4 — Anh Tuấn, admin/moderator (Admin).** Student-affairs staff or team member. Wants a short queue: approve landlords, manage accounts, resolve listing and user reports — each in < 1 minute.

## 5. As-is vs to-be process

### 5.1 Student finds a room

| Step | As-is | To-be (RoomToRentRadar) |
|---|---|---|
| 1 | Join several Facebook/Zalo groups | Open app → feed of verified rooms sorted by distance to campus (US01) |
| 2 | Scroll, read unstructured posts | Filter by price/area/type/distance, or draw an area (US04, US05) |
| 3 | Comment "ib" / call blindly | Read full details, utilities, house rules, 360° photos, travel time (US02, US03, US09, US11) |
| 4 | Screenshot posts to compare | Save (heart) and compare up to 3 rooms; share image to parents (US06, US10) |
| 5 | Miss new posts | Saved search alerts within 15 min (US07) |
| 6 | Give phone number publicly | Call / Zalo / in-app chat after signing in (US02 AC4, US14) |
| 7 | Get scammed, no recourse | Report → moderation queue (US12) |

### 5.2 Landlord publishes a room

As-is: write a Facebook post, repost daily, answer the same questions repeatedly.
To-be: register as Landlord (phone required) → Admin verifies the landlord account (`UC-40`) → create listing (form + ≥ 3 photos + pin on map) → immediately `Available` → saved-search alerts fire → landlord receives calls/Zalo/chat → marks `Rented` (post-publish violations are reported by users and suspended by Admin via Reports, `UC-42`).

## 6. Domain glossary (EN ↔ VI)

| Term (English UI) | Vietnamese UI term (use in `AppResources.vi.resx`) | Definition |
|---|---|---|
| Listing / Room | Tin đăng / Phòng | A rentable unit advertised by a landlord. In code: `Room` aggregate. |
| Room type | Loại phòng | `BoardingRoom` — UI "Boarding room" (phòng trọ), `MiniApartment` — "Mini apartment" (chung cư mini), `WholeHouse` — "Whole house" (nhà nguyên căn), `Dormitory` — "Dormitory" (ký túc xá / KTX tư nhân). |
| Monthly rent | Giá thuê / tháng | Integer VND. |
| Deposit | Tiền cọc | Integer VND. |
| Area | Diện tích | m², decimal(1). |
| Utilities | Chi phí dịch vụ | Electricity (₫/kWh), water (₫/m³ or ₫/person), internet, parking, other fees. |
| Verified listing | Tin đã xác minh | Listing published by a verified, active landlord (`Users.IsVerified = true`, `VerifiedAtUtc` recorded on first publication — `BR-LST-06`); distinct from safety verification (`IsSafetyVerified`, `BR-LST-08`). |
| Verified landlord | Chủ trọ đã xác minh | Landlord account approved by Admin (`IsVerified = true`). |
| Campus | Cơ sở / Trường | Reference point for distance and travel time. |
| Saved search | Tìm kiếm đã lưu | Named set of filters and/or polygon area; may have alerts. |
| Alert | Thông báo tin mới | Push + inbox notification for a new matching listing. |
| Safety Score | Điểm an ninh | 0–5 score from the listing's 5 landlord-declared safety criteria (`BR-LST-08`); explicitly labelled as verified or self-declared ("Not verified" / "Chưa xác minh"). |
| House rules | Nội quy | Quiet hours, guests, cooking, parking, other rules; versioned. |
| Moderation queue | Hàng chờ kiểm duyệt | Admin work list: landlord verification and account management (Users, `UC-40`/`UC-45`) and listing/user reports (Reports, `UC-42`, US18). |
| Conversation | Cuộc trò chuyện | Chat thread between one student and one landlord about one listing. |

## 7. Business Rules Catalog

### 7.1 Authentication & accounts (`BR-AUTH`) — *implemented on develop2*
| ID | Rule |
|---|---|
| BR-AUTH-01 | Email is trimmed and lower-cased; it must be unique. Duplicate → `409 Conflict`. |
| BR-AUTH-02 | Public registration allows only `Student` and `Landlord`. Self-registering as `Admin` → `403`. Admin accounts are seeded by configuration. |
| BR-AUTH-03 | `Landlord` registration requires a Vietnamese phone `^(0|\+84)[0-9]{9}$`. New landlords are `IsVerified = false`; they can sign in and edit their profile but cannot upload photos or create listings until approved; publishing requires `VerifiedLandlordPolicy` (Admin, or Landlord with `is_verified = true`). |
| BR-AUTH-04 | **Unified Google Sign-In (`POST /api/auth/google`, T13.6):** any Google account with a cryptographically valid Google OIDC `id_token` (Google JWKS signature, `aud`, `iss`, `exp`) and `email_verified = true` may sign in. Existing `Student` or `Landlord` accounts matching `SsoSubjectId` or `NormalizedEmail` are linked (preserving existing `Role` and `IsVerified`; a pending `Landlord` is never auto-verified) and signed in (`200`). Existing `Admin` accounts and `role = Admin` requests are strictly blocked (`403 FORBIDDEN_ROLE`). New users complete a stateless 2-step flow: Step 1 returns `requiresRegistration = true` with verified Google identity (when `hd = ictu.edu.vn` and email ends with `@ictu.edu.vn`, `isIctuEmail = true` and `suggestedStudentCode` is derived from the email local part upper-cased); Step 2 supplies `role` (`Student` or `Landlord`), optional `fullName`/`studentCode`, and required Vietnamese phone for `Landlord` (`BR-AUTH-03`) to provision with `AuthProvider = Google` (`201`). |
| BR-AUTH-05 | Password 8–128 chars with ≥ 1 upper, ≥ 1 lower, ≥ 1 digit; PBKDF2-HMAC-SHA256, 100,000 iterations, 16-byte salt. 5 consecutive failures lock the account for 15 min. Error messages never reveal whether the e-mail exists. |
| BR-AUTH-06 | Access token JWT (30 min) with claims `sub`, `email`, `role`, `is_verified`, `jti`. Refresh token (7 days) stored as SHA-256 hash, rotated on every refresh; reuse of a revoked token revokes all sessions of that user. |
| BR-AUTH-07 | Protected actions require sign-in: the map screen (SCR-MAP-01; gated in the app, while `searchRoomsInArea` stays public because it returns the same cards as the public list), viewing landlord phone/Zalo, favourites, saved searches, reports, chat, publishing. Anonymous responses carry `landlordPhoneNumber = null`. |
| BR-AUTH-08 | **Terms of Service & Privacy Policy acceptance (T13.7, T13.8):** public self-registration (`registerUser` and Google Step 2 `loginWithGoogle`) requires explicit acceptance (`acceptedTerms = true`) of the current Terms & Privacy version (`1.0`). Missing/false acceptance or mismatched/blank `termsVersion` returns `400 VALIDATION_FAILED`. The server records `TermsAcceptedAtUtc` (server UTC clock, never client-supplied) and `TermsVersion` on `Users` and exposes them (nullable for legacy/seeded accounts) in `UserProfileDto`. Existing Google users signing in at Step 1 are not blocked. |
| BR-AUTH-09 | **Email verification via OTP with deferred account creation (T13.10, T13.11):** Local self-registration (`registerUser`) validates all inputs, checks `Users` for duplicate email (`409 EMAIL_TAKEN`), enforces a **60-second cooldown** per `NormalizedEmail` (`429 VERIFICATION_COOLDOWN`), sends a 6-digit crypto-random OTP via real SMTP (no runtime mock), and persists a temporary `PendingEmailRegistration` record storing only `PasswordHash` (PBKDF2) and `CodeHash` (SHA-256) — **no `Users` row or JWT is created before OTP confirmation**. OTP expires after **10 minutes** (600 s) and allows at most **5 wrong attempts** before revocation (`400 VERIFICATION_TOO_MANY_ATTEMPTS`). Issuing/resending a new OTP revokes prior unused pending records for the same email. Only upon successful `verifyEmail` does the server atomically create the `Users` row (`EmailVerifiedAtUtc` set, `Version = 1`, Landlord still `IsVerified = false` per `BR-AUTH-03`), mark the pending registration completed, and return `200 AuthTokensDto` (concurrent duplicate verification returns `409 EMAIL_TAKEN`). Real SMTP delivery failure returns `503 EMAIL_DELIVERY_FAILED` without revoking prior codes or consuming cooldown. |

### 7.2 Campus (`BR-CMP`)
| ID | Rule |
|---|---|
| BR-CMP-01 | Campuses are reference data seeded from [erd.md §4.1](erd.md#41-campuses-reference-seeded) (8 Thái Nguyên University campuses). Default campus is **ICTU** (`21.5851, 105.8066`). Adding a campus = adding one seed row; no code change. |
| BR-CMP-02 | A signed-in user's selected campus is stored in the profile (`Users.SelectedCampusId`) and syncs across devices; a guest's selection is stored on the device only. |
| BR-CMP-03 | Every distance, distance filter, distance sort and travel time is relative to the *selected* campus at request time; it is never stored on the listing. |
| BR-CMP-04 | Running a saved search uses that search's campus for the current list and map without changing the user's selected campus; clearing filters or choosing a campus returns the search to the selected campus. |

### 7.2a Language (`BR-I18N`) — NFR-08
| ID | Rule |
|---|---|
| BR-I18N-01 | Supported UI languages: **English (`en`, en-US)** and **Vietnamese (`vi`, vi-VN)**. First launch: Vietnamese when the device UI language is Vietnamese, otherwise English. English is the fallback for any missing string. |
| BR-I18N-02 | The language can be changed at any time in *Account → Language* by guests and signed-in users; it applies immediately to every screen without restarting the app. It is stored on the device; for signed-in users it is also saved to `Users.PreferredLanguage`. On sign-in, a device that has never had an explicit choice adopts the profile language; otherwise the device choice is uploaded. |
| BR-I18N-03 | Translated: all app text, validation and `errorCode` messages, enum/reference labels (room types, amenities, safety features, listing/report statuses), and number/date/price formats (§6 of ui-ux-spec). **Not** translated: user-written content (titles, descriptions, house rules, report notes, chat) and proper nouns (campus names, addresses, people). |
| BR-I18N-04 | Server-generated text (push notifications and inbox `Notifications.Title/Body`) is rendered in the recipient's `PreferredLanguage` when it is created; existing inbox items are not re-translated after a language change. API `ProblemDetails.title/detail` stay English (for developers) — the client shows only its own text for `errorCode`. |

### 7.2b Address catalog (`BR-ADDR`) — US08
| ID | Rule |
|---|---|
| BR-ADDR-01 | Vietnam 2-level administrative catalog effective 2025-07-01 (QĐ 19/2025/QĐ-TTg, NQ 202/2025/QH15, NQ 1683/NQ-UBTVQH15): Province (2-digit GSO code) → Ward (5-digit GSO code) → optional Hamlet/Street (system slug tied to WardId, Kind Hamlet\|Street). Read-only reference data, idempotently seeded with CatalogVersion. |
| BR-ADDR-02 | The catalog holds all 34 provinces; only `AddressProvinces.IsListingSupported = true` (currently only "19" Thái Nguyên) may be used by create/update listing, else `400 UNSUPPORTED_LISTING_PROVINCE`. Thái Nguyên pin bounding box BR-LST-01 stays independently required. |
| BR-ADDR-03 | Zero-trust ID validation: if any of ProvinceId/WardId/HamletId is supplied, ProvinceId+WardId are mandatory; records must exist and be active; `Ward.ProvinceId` must equal `ProvinceId`; `Hamlet.WardId` must equal `WardId`; else `400 INVALID_ADDRESS_SELECTION`. Client-sent display names are ignored; server fills canonical names from the catalog (the legacy District label stores the province name, since the 2-level catalog has no district level). |
| BR-ADDR-04 | Transitional compatibility: from T08.9 the app's listing-editor create flow sends catalog IDs (the editor does not yet update existing listings); the server still accepts the legacy AddressLine/Ward/District mode only when all three catalog ids are absent (pre-T08.9 drafts and non-app API clients); legacy rooms with NULL catalog ids remain readable; backfill maps only verified 1-1 pairs and never overwrites legacy Ward/District; a legacy edit that keeps Ward/District unchanged preserves the backfilled catalog ids (a changed Ward/District clears them). |

### 7.3 Listings (`BR-LST`)
| ID | Rule |
|---|---|
| BR-LST-01 | Required on create: title (10–100 chars), address line (≤ 200), ward, district (default "TP. Thái Nguyên"), pin location (lat/lng inside Thái Nguyên province bounding box), monthly rent (100,000–50,000,000 ₫), deposit (0–3× rent), area (5–200 m²), room type, ≥ 3 standard photos. (US08 AC1) Catalog mode requires ProvinceId+WardId (BR-ADDR-02/03) and syncs the legacy Ward/District labels (District = province name); the default "TP. Thái Nguyên" remains for legacy mode (BR-ADDR-04). |
| BR-LST-02 | Optional: description (≤ 2,000), max occupants (1–10), furnishing (`Unfurnished`, `Basic`, `Full`), available-from date, amenities (catalog codes), safety features (catalog codes), house rules. |
| BR-LST-03 | Utilities: electricity price ₫/kWh (0–10,000), water price with unit (`PerCubicMeter`, `PerPerson`, `Included`), internet fee ₫/month (0 = included), parking fee ₫/month, other fees note (≤ 200). Displayed as a monthly cost breakdown with an **estimated monthly total** = rent + 100 kWh × electricity price + water (4 m³ × price, or 1 × per-person price, or 0 if included) + internet + parking; labelled "est." (estimate). |
| BR-LST-04 | **State machine** (direct status assignment forbidden): Verified landlords publish directly to `Available`. Transitions: `CreateListing → Available`; `Available ⇄ Rented`; `Available`/`Rented → Unpublished`; `Unpublished → Available`; Admin `Available`/`Rented`/`Unpublished → Suspended` via report resolution (`UC-42`). `Suspended` does not allow a landlord `Resubmit` or self-restore; Admin-only restoration is deferred to US20. Legacy `PendingReview`/`Rejected` records are backfilled to `Unpublished` by `T08.11`, not auto-published. Diagram: [ADR-011](adr/adr-011-listing-moderation-state-machine.md). |
| BR-LST-04a | Public visibility of the detail page: `Available`/`Rented`/`Unpublished` are viewable by anyone (the last two with an "unavailable" banner, US02 AC3); `Suspended` and any not-yet-migrated legacy `PendingReview`/`Rejected` return 404 to everyone except the owner and Admin (a hidden listing may be a scam — never expose its contact). Favourites show hidden rooms as "Ngừng hiển thị" without opening them. |
| BR-LST-05 | Edits to an `Available`/`Rented`/`Unpublished` listing apply immediately after full validation (`BR-LST-01..03`, `BR-MED-01..04`); there is no pre-publish re-review queue. `NeedsReReview` is deprecated: the column/DTO field is kept for compatibility and always `false`, and `T08.11` stops setting it `true`. Post-publish content issues are handled through user reports (`US12`, `UC-42`). |
| BR-LST-06 | `Users.IsVerified = true` is the landlord trust gate; `Room.PublishedAtUtc` is assigned on the first publication and immutable afterwards; `Room.VerifiedAtUtc` is recorded at that first publication under a verified landlord; `Room.VerifiedByUserId = null` for direct publish (no per-listing Admin approval). `CreateListing`, `UpdateListing`, `Republish` and `MarkAvailable` must re-read the DB and require `Users.IsVerified = true`, `IsLockedByAdmin = 0` and not temporarily locked out (`LockoutEndUtc`/`IsLockedOut`), so a stale 30-minute JWT cannot publish, edit live content or re-activate a room; denial is `403`. Public feed/search shows only rooms with `r.Status = 'Available'`, `u.IsVerified = 1`, `u.IsLockedByAdmin = 0`, `r.VerifiedAtUtc IS NOT NULL`. (US01 AC4) |
| BR-LST-07 | Only the owning landlord can edit/unpublish/republish/mark rented/mark available (anti-IDOR, GUARDRAILS 1.5.6); Admin resolves reports and suspends violating listings (`UC-42`). `CreateListing` creates a new row (no `If-Match`, Version 1), while every later mutation requires strong `If-Match` (`Version`, optimistic concurrency). |
| BR-LST-08 | **Safety Score** = number of landlord-declared safety criteria met, 0–5: (1) CCTV, (2) secure entrance (gate/smart or fingerprint lock), (3) fire safety (extinguisher **and** emergency exit), (4) owner or guard on site, (5) well-lit access path. `IsSafetyVerified` is separate from the listing `IsVerified` badge. Landlord declares all criteria; direct publish sets `IsSafetyVerified = false` and every landlord-declared criterion `IsConfirmed = false`, and the UI labels them "Not verified" / "Chưa xác minh". Read compatibility is kept for existing rows that already have `IsSafetyVerified = true`. Standalone Admin safety confirmation is Deferred/Post-MVP. |
| BR-LST-09 | `LastUpdatedAtUtc` changes on any landlord-visible content edit; shown on detail (US02 AC2). |
| BR-LST-10 | **Similar rooms** for an unavailable listing: `Available`, rent within ±20%, within 2 km of the original pin, same room type preferred, ordered by distance to the original, max 5. If fewer than 2 found, relax room type. (US02 AC3) |
| BR-LST-11 | A landlord may have at most 50 non-archived listings (abuse guard). |

### 7.4 Media (`BR-MED`)
| ID | Rule |
|---|---|
| BR-MED-01 | Per listing: 3–20 standard photos, 0–3 panoramas (360°). Gallery supports ≥ 8 (US03 AC1). |
| BR-MED-02 | Accepted: JPEG or PNG (magic bytes, not file extension), ≤ 10 MB each; JPEG **and** PNG are allowed for panoramas, which must have aspect ratio 2:1 (±2%). The complete structure is validated, not just the header: the full JPEG marker chain (incl. entropy-coded scans) or the full PNG chunk chain with CRC-32 must parse. Pixel caps: ≤ 16,384 px per side and ≤ 80,000,000 total pixels. (US08 AC4) Errors: > 10 MB → `413 FILE_TOO_LARGE`; not JPEG/PNG by magic bytes, or malformed/truncated/unsupported structure → `415 UNSUPPORTED_MEDIA_TYPE`; empty file, missing `kind`, panorama ratio, declared-length mismatch or pixel-cap violation → `400 VALIDATION_FAILED`. |
| BR-MED-03 | Uploaded photos belong to the uploading landlord; unattached uploads expire after 24 h. A photo can be attached only to the uploader's own listing. The database is the source of truth: the file is written before the row and the row is deleted before best-effort file cleanup, whose failures are now logged instead of swallowed. An hourly media reconciliation job deletes unreferenced `rooms/...` files older than a 1 h grace period (by file last-write time) and logs, without deleting any row, referenced keys whose file is missing (ADR-008). No schema migration. |
| BR-MED-04 | Server strips private metadata before storing (fail-closed; the output is re-validated). JPEG keeps SOI, APP0 (JFIF), ICC APP2, APP14 (Adobe), DQT, DHT, DRI, DNL, SOF0/1/2, SOS + entropy data and EOI; it drops APP1 (EXIF/XMP), APP13 (IPTC/Photoshop), COM, non-ICC APP2 and other APPn, plus trailing bytes after EOI. PNG keeps the signature, IHDR, PLTE, IDAT, IEND, iCCP, sRGB, gAMA, cHRM, pHYs, tRNS, bKGD, sBIT and hIST; it drops eXIf, tEXt/zTXt/iTXt, tIME, APNG animation and unknown ancillary chunks, plus trailing bytes after IEND. Display/colour chunks are preserved so the image still renders. Client loads `thumb` first then `medium` (progressive, US03 AC3). Uploads now generate metadata-free `medium` (≤ 1280 px long edge, ≤ 300 KB JPEG) and `thumb` (≤ 400 px long edge, ≤ 60 KB JPEG) renditions served at distinct URLs (T03.3; ADR-008 2026-12-03 amendment). EXIF Orientation is read before stripping and normalized on all three variants (the `original` is re-encoded only when normalization is required). Budgets are enforced fail-closed (`400 VALIDATION_FAILED`) with bounded adaptive compression. |
| BR-MED-05 | First photo by `SortOrder` is the cover. Listing with no photo (legacy/edge) shows a placeholder (US03 AC4). |

### 7.5 Search (`BR-SRCH`)
| ID | Rule |
|---|---|
| BR-SRCH-01 | Filters: rent range, area range, room types (multi), max distance to campus (km), and polygon (US05). All combinable with AND. (US04 AC1-2) |
| BR-SRCH-02 | Invalid ranges (min > max, negative) → `400`. Unknown room type/sort → `400` (whitelist, GUARDRAILS 1.5.1). |
| BR-SRCH-03 | Distance = Haversine straight-line km from the selected campus, rounded to 0.1 km. |
| BR-SRCH-04 | Sort: `distance` (default), `price_asc`, `price_desc`, `newest` (by `PublishedAtUtc`). Ties broken by `Id`. In polygon search only `distance` and `price_*` (US05 AC2). |
| BR-SRCH-05 | Pagination: page size default 20, max 50; response always includes `totalCount` (US04 AC3). |
| BR-SRCH-06 | "Clear filters" resets to: selected campus, no filters, sort `distance` (US04 AC4). |
| BR-SRCH-07 | Polygon: 3–20 vertices, simple (non-self-intersecting), area ≤ 100 km². Map search returns at most 200 rooms as `RoomCardDto` (the same card powers the pin preview, so no extra request on pin tap), with `truncated = true` when more matched. |
| BR-SRCH-08 | Saved searches: max 10 per user; name 1–50 chars, unique per user. |
| BR-SRCH-09 | Quick radius on the map: 300 m, 500 m, 1 km, 2 km or 3 km around the selected campus. The app sends the circle as a 20-vertex polygon, so BR-SRCH-07 applies. |
| BR-SRCH-10 | *Search this area* sends the visible map rectangle as a 4-vertex polygon. It is disabled while that rectangle is larger than 100 km². |

### 7.5a Map location and directions (`BR-LOC`, `BR-DIR`) — US05
| ID | Rule |
|---|---|
| BR-LOC-01 | Location permission (only while the app is in use) is asked when a signed-in user first opens the map, after a screen that explains why; it is not asked again automatically. Without it the map starts at the selected campus and the other map functions work; the locate button asks again or opens the system settings. |
| BR-LOC-02 | The position is used only while the app is in the foreground. Neither the app nor the server stores or logs a position history (NFR-06). A search around the user and a directions request send coordinates only to answer that request; directions requests are passed on to the routing service. |
| BR-DIR-01 | Directions are shown inside the app: route line, distance, duration, remaining distance and text turn instructions in the app language, for motorbike (estimated from the car route) and walking. No live traffic, voice or background guidance. |
| BR-DIR-02 | A route starts at the user's position; without it, at the selected campus (preview only). If routing is unavailable the app shows the straight-line distance. |
| BR-DIR-03 | Directions rate limit is 10 requests/min per user (`429 RATE_LIMITED`). If the origin is more than 50 km straight-line distance from the room, the server skips the routing service and returns the straight-line fallback (`isFallback = true`). |
| BR-DIR-04 | Live guidance rules: off-route when distance from the route exceeds 50 m for 3 consecutive readings; reroute at most once every 15 s (keeping the previous route if rerouting fails); arrived within 30 m of the room; discard readings with accuracy worse than 50 m; while navigating, poll high-accuracy location every 2 s and keep the screen awake. |

### 7.6 Favourites (`BR-FAV`)
| ID | Rule |
|---|---|
| BR-FAV-01 | Favourites are server-side per user (sync across devices, US06 AC2). Max 200. |
| BR-FAV-02 | Add/remove are idempotent (`PUT`/`DELETE`). |
| BR-FAV-03 | Removing shows an Undo snackbar for 5 s; the API call is sent after the snackbar closes (or immediately if the user leaves the screen) — undo within 5 s means no API call (US06 AC4). |
| BR-FAV-04 | Favourites list shows current rent and availability, including unavailable rooms (greyed, "Rented"/"Unpublished") (US06 AC3). |

### 7.7 Alerts & notifications (`BR-ALR`)
| ID | Rule |
|---|---|
| BR-ALR-01 | Alerts can be toggled per saved search (US07 AC1); states: `Off`, `Active`, `Paused` (US07 AC3). Deleting the saved search deletes its alert. |
| BR-ALR-02 | Trigger: a listing becomes `Available` for the **first time** — `CreateListing` by a verified landlord, or the first `Republish` of a migrated legacy room whose `PublishedAtUtc` is still null (`PublishedAtUtc`/`VerifiedAtUtc` are assigned then; `ListingPublished` fires once). `MarkAvailable` and any later `Republish` of an already-published room do not trigger. |
| BR-ALR-03 | Matching runs immediately on the `ListingPublished` event (first publication) and a safety sweep runs every 5 minutes → delivery ≤ 15 min (US07 AC2). |
| BR-ALR-04 | Max 3 push alerts per saved search per calendar day (Asia/Ho_Chi_Minh) (US07 AC4). Matches beyond the cap go to the inbox only. |
| BR-ALR-05 | A listing is alerted at most once per saved search (idempotency key `(SavedSearchId, RoomId)`). |
| BR-ALR-06 | Push requires the user's device token; if none, inbox only. Invalid tokens reported by FCM are deleted. |

### 7.8 Travel time (`BR-TRV`)
| ID | Rule |
|---|---|
| BR-TRV-01 | Modes: `Motorbike`, `Bus`, `Walking` (US09 AC1); campus = profile campus (US09 AC2). |
| BR-TRV-02 | Motorbike = routing "driving" profile; Walking = "foot" profile; Bus = estimate `driving duration × 1.6 + 10 min` labelled "est." (estimate). |
| BR-TRV-03 | Results cached per (room, campus, mode) for 30 days; invalidated when the pin moves. |
| BR-TRV-04 | If routing fails/times out (3 s), return straight-line distance with `isFallback = true`; UI shows "Straight-line distance" (US09 AC3). |

### 7.9 Compare (`BR-CPR`)
| ID | Rule |
|---|---|
| BR-CPR-01 | Compare tray holds max 3 rooms, stored on device; adding a 4th asks to replace one (US10 AC1). |
| BR-CPR-02 | Rows: rent, deposit, area, distance, room type, amenities (✓/✗ per amenity), Safety Score, estimated monthly cost (US10 AC2). Best value per numeric row is highlighted. |
| BR-CPR-03 | Share produces a PNG of the table with app name and date via the OS share sheet (US10 AC3). |
| BR-CPR-04 | **Value-based comparison metrics (US10, T10.3):** Each compared room exposes `valueMetrics`: (1) `rentPerM2Vnd = round(monthlyRentVnd / areaM2)` (integer VND/m²/month, `MidpointRounding.AwayFromZero`, `null` if area ≤ 0); (2) `estimatedMonthlyCostPerM2Vnd = round(estimatedMonthlyTotalVnd / areaM2)` (integer VND/m²/month, labelled estimate per `BR-LST-03`); (3) `estimatedMoveInCostVnd = monthlyRentVnd + depositVnd` (first month's rent + deposit, labelled upfront estimate excluding unpriced contract/moving fees); and (4) `monthlyCostBreakdown` derived from the single `BR-LST-03` formula, preserving `null` for undeclared utility fees vs `0` for free/`Included` utilities, `isUtilityPricingComplete` (`true` iff electricity, water [`Included` or priced], internet, and parking are all declared), and `hasOtherFeesNote` (`otherFeesNote` non-empty). For Best Value highlighting (`BR-CPR-02`), lower wins on all three value metrics among `Available` rooms (`>= 2` eligible candidates; all-tie highlights none; partial tie highlights all tied winners), and on `estimatedMonthlyCostPerM2Vnd` only `Available` rooms with `isUtilityPricingComplete = true` are eligible to win. |

### 7.10 House rules (`BR-HR`)
| ID | Rule |
|---|---|
| BR-HR-01 | Fields: quiet hours (start–end), curfew (optional time), guest policy (`Allowed`, `DaytimeOnly`, `NotAllowed` + note), cooking (`Allowed`, `SharedKitchenOnly`, `NotAllowed`), parking (free text ≤ 300 + `ParkingAvailable`), pets/smoking flags, other rules (≤ 1,000). (US11 AC1) |
| BR-HR-02 | Every update creates a new immutable version (`VersionNumber` +1); detail shows the latest, landlord can see history (US11 AC3). |
| BR-HR-03 | Rules are displayed on detail above the contact area, and a rules summary sheet appears on the first contact attempt per listing per device (US11 AC2). |

### 7.11 Reports & moderation (`BR-RPT`)
| ID | Rule |
|---|---|
| BR-RPT-01 | Reasons (whitelist): Listing reports accept `Scam`, `IncorrectInformation`, `AlreadyRented`, `Duplicate`, `InappropriateContent`, `Other`; User reports accept `Scam`, `Harassment`, `Spam`, `FakeProfile`, `InappropriateContent`, `Other` (US12 AC2, US18 AC1). Note optional (≤ 500), **required** for `Other`. |
| BR-RPT-02 | Signed-in users only; at most one `Open` report per `(user, listing)` or `(user, targetUser)` (`409 ALREADY_REPORTED`); shared max 10 reports per user per Vietnam calendar day (`UTC+7`) across both listing and user reports (`429 RATE_LIMITED`). |
| BR-RPT-03 | Report enters the moderation queue with status `Open`; reporter sees confirmation (US12 AC3, US18 AC1). |
| BR-RPT-04 | Admin resolution (US12, US20 AC3): `Dismissed` (optional note ≤ 500 chars; `action` must be `null`) or `ActionTaken` with an explicit target-scoped `ReportEnforcementAction` (`SuspendListing`, `WarnUser`, `LockUser`) and mandatory trimmed reason (1–500 chars; `SuspendListing` enforces `Room.Suspend`'s 5–500 chars per `BR-LST-04`). |
| BR-RPT-05 | 3 distinct open reports with reason `Scam` against the same listing or the same user auto-flag those open reports as high priority in the queue (not auto-suspend / not auto-lock). |
| BR-RPT-06 | User reporting (US18 AC1–AC2): any signed-in user may report an existing `Student` or `Landlord` (`404 NOT_FOUND` if missing). Self-reporting (`targetUserId == reporterUserId`) and reporting `Admin` accounts are rejected (`400 VALIDATION_FAILED`). When reported from chat, an optional `conversationId` may be attached only if both `reporterUserId` and `targetUserId` are participants of that conversation (`BR-CHT-02`; otherwise `400 VALIDATION_FAILED`); attaching `conversationId` to a Listing report is rejected (`400 VALIDATION_FAILED`). |
| BR-RPT-07 | My Reports history (US18 AC3): `GET /api/me/reports` returns only reports submitted by the authenticated user (anti-IDOR), newest first (`CreatedAtUtc DESC, Id DESC`), with optional `status` and `targetType` filters, target summary (`Room.Title` or `User.FullName`), and Admin `resolutionNote` when resolved (`null` while `Open`). |
| BR-RPT-08 | Admin enforcement, notifications & audit (US18 AC4, US20 AC3–AC4, UC-42): `Listing` reports accept `SuspendListing` (suspends listing atomically; idempotent if already `Suspended`) or `WarnUser` (warns landlord); `User` reports accept `WarnUser` (warns user) or `LockUser` (locks user via `User.LockByAdmin` and revokes refresh tokens atomically; idempotent if already admin-locked). Cross-target actions (`LockUser` on Listing, `SuspendListing` on User), non-null `action` on `Dismissed`, or missing `action` on `ActionTaken` → `400 VALIDATION_FAILED`. On every resolution, the reporter receives a localized `ReportResolved` in-app + push notification (`BR-I18N-04`, `targetType = Report`, `targetId = reportId`). On `ActionTaken`, the affected user/landlord also receives a localized notification: `ListingSuspended` on `didSuspendRoom`, warning `ReportResolved` on `WarnUser`, and account-locked `ReportResolved` on `didLockUser`. `AuditLogs` always records `REPORT_RESOLVED` on `ListingReport` plus symmetric entity audit action (`LISTING_SUSPENDED` on `Room`, `USER_WARNED` on `User`, or `USER_LOCKED` on `User`). |
| BR-RPT-09 | Unified Admin moderation queue, contextual detail & ETag concurrency (US20 AC1–AC3, UC-42, ADR-012): `GET /api/admin/reports` filters by optional `targetType`, `reason`, and `status` (invalid/empty filter → `400 VALIDATION_FAILED`; valid mismatched `targetType` + `reason` pair → `200 OK` empty page). `GET /api/admin/reports/{reportId}` (`getReportDetail`) returns full listing or user context (never `PasswordHash`/`RefreshTokens`/`SsoSubjectId`), reporter summary, `openReportsCount`, account-wide `violationHistoryCount` (count of `ActionTaken` reports with `Id != reportId` against the subject user or any listing owned by that landlord), and `chatSnippet` (up to 10 most recent messages with `SentAtUtc <= report.CreatedAtUtc` in chronological order when `ConversationId` is attached, else `null`), plus strong `ETag: "<version>"`. `POST /api/admin/reports/{reportId}/resolve` requires strong `If-Match: "<version>"` (`428 IF_MATCH_REQUIRED` if missing; `412 ETAG_MISMATCH` if weak/malformed/stale, checked before `Status != Open`; `409 CONCURRENCY_CONFLICT` on concurrent DB write) and returns updated `ETag`. |

### 7.12 Contact & chat (`BR-CNT`, `BR-CHT`)
| ID | Rule |
|---|---|
| BR-CNT-01 | Call (`tel:`), Zalo (`https://zalo.me/<phone>`) and Chat are visible only to signed-in users (US02 AC4). |
| BR-CNT-02 | Landlord can set whether Zalo uses the same phone (default) — no separate Zalo ID in MVP. |
| BR-CHT-01 | Only a `Student` can start a conversation, only on an `Available` listing; one conversation per (listing, student); landlord = listing owner. |
| BR-CHT-02 | Only the two participants can read/write a conversation (anti-IDOR); Admin can read a conversation only when it is attached to a report (post-MVP: chat reporting). |
| BR-CHT-03 | Message: text 1–2,000 chars, trimmed; no attachments in MVP. |
| BR-CHT-04 | Sending is idempotent by `(SenderId, ClientMessageId)` (retry-safe). |
| BR-CHT-05 | Rate limit 30 messages/min per user. |
| BR-CHT-06 | Offline recipient gets a push "New message from …"; read state per participant (`LastReadAtUtc`) drives unread counts. |
| BR-CHT-07 | Conversations remain readable after the listing becomes unavailable; new messages remain allowed for 30 days after. |

### 7.13 Audit (`BR-AUD`) — *implemented on develop2*
| ID | Rule |
|---|---|
| BR-AUD-01 | All mutating HTTP requests and security events are audited; audit failure never breaks the business operation; no secrets/passwords in `DetailsJson`. |
| BR-AUD-02 | Only Admin can query audit logs. |

### 7.14 Admin landlord verification & user management (`BR-ADM`) — US19
| ID | Rule |
|---|---|
| BR-ADM-01 | Only accounts with `Role = Landlord` and `LandlordVerificationStatus = Pending` can be approved or rejected by Admin. Approving sets `LandlordVerificationStatus = Approved`, `IsVerified = true`, clears `LandlordRejectionReason`, and notifies the landlord (`LandlordApproved`). Rejecting requires a trimmed reason (1–500 chars), sets `LandlordVerificationStatus = Rejected`, `IsVerified = false`, records `LandlordRejectionReason`, and notifies the landlord (`LandlordRejected`) in their `PreferredLanguage` (`BR-I18N-04`). Non-landlord target → `400 VALIDATION_FAILED`; already approved/rejected → `409 INVALID_STATE_TRANSITION`. |
| BR-ADM-02 | Admin can manually lock any non-Admin user account with a required trimmed reason (1–500 chars). Locking sets `IsLockedByAdmin = true`, records `AdminLockReason` and `AdminLockedAtUtc`, and immediately revokes all active refresh tokens of that user. Locked users are blocked from password login, Google login, and token refresh (`403 ACCOUNT_LOCKED`). Self-lock (`adminUserId == targetUserId`) and locking any `Admin` account are forbidden (`403 FORBIDDEN_ROLE`); locking an already admin-locked account → `409 INVALID_STATE_TRANSITION`. |
| BR-ADM-03 | Admin can unlock any currently locked account (admin-locked or temporarily auto-locked under `BR-AUTH-05`). Unlocking clears `IsLockedByAdmin`, `AdminLockReason`, `AdminLockedAtUtc`, `FailedLoginCount = 0`, and `LockoutEndUtc = null`. Unlocking an account that is not locked → `409 INVALID_STATE_TRANSITION`. |
| BR-ADM-04 | All Admin landlord verification and user lock/unlock endpoints require `AdminPolicy`. Every state-mutating endpoint requires a strong `If-Match: "<version>"` header (`428 IF_MATCH_REQUIRED` if missing, `412 ETAG_MISMATCH` if weak/malformed/stale, `409 CONCURRENCY_CONFLICT` on concurrent DB write — ADR-012), returns the updated `ETag` header, and persists a resilient post-commit entry to `AuditLogs` (`LANDLORD_APPROVED`, `LANDLORD_REJECTED`, `USER_LOCKED`, `USER_UNLOCKED`) without secrets (`BR-AUD-01`). |
| BR-ADM-05 | Admin Dashboard (`getAdminDashboardSummary`) requires `AdminPolicy` and returns real-time operational counters: total users by role (`Student`, `Landlord`, `Admin`), pending landlords (`Role = Landlord` and `LandlordVerificationStatus = Pending`), active (`Available`) and `Suspended` listings, `Open` reports (Listing + User), and active listings flagged as low-rated (`AVG(Rating) < 2.5`, matching `RatingTier.Low`). |
| BR-ADM-06 | Admin Campus Master-Data endpoints (`listAdminCampuses`, `getAdminCampus`, `updateAdminCampus`) require `AdminPolicy`. Updating a campus (`name`, `shortName`, `address`, `latitude`, `longitude`, `isCoordinatesVerified`) validates coordinates (`[-90, 90]` / `[-180, 180]`), requires a strong `If-Match: "<version>"` header (ADR-012), returns the updated `ETag`, persists a resilient post-commit `CAMPUS_UPDATED` audit log (`BR-AUD-01`), and takes effect immediately in `listCampuses` without redeploying the server. |
| BR-ADM-07 | Admin Audit Log Explorer (`getAuditLogs`) requires `AdminPolicy` (`BR-AUD-02`), supports filtering by `actor` (user ID or email), `userId`, `action`, `entityType`, and UTC date range (`fromUtc`..`toUtc`) with pagination (`pageNumber >= 1`, `pageSize` in `1..200`). Invalid date ranges (`fromUtc > toUtc`) or paging bounds return `400 VALIDATION_FAILED` (`ProblemDetails`). |

### 7.15 Role-aware AI assistant (`BR-AI`) — US17
| ID | Rule |
|---|---|
| BR-AI-01 | **Strict server RBAC:** `EffectiveRole` (`Guest` / `Student` / `Landlord` / `Admin`), `UserId`, and `IsVerifiedLandlord` are derived exclusively from the verified JWT `ClaimsPrincipal` on the server — never from request fields or LLM arguments. Only tools allowed for that role are exposed to the LLM, and every tool call is re-validated before execution; unauthorized tool attempts fail with `403 AI_TOOL_FORBIDDEN` and are logged to `AuditLogs`. |
| BR-AI-02 | **2-phase confirm-before-write:** Mutating tools (e.g. `change_listing_status`) never mutate data during `sendAssistantMessage`. Phase 1 validates invariants and persists a single-use `AssistantPendingAction` (5-minute TTL, bound to `UserId`) returned for the client Confirmation Card. Phase 2 (`confirmAssistantAction`) re-checks `UserId`, role, expiry (`410 AI_ACTION_EXPIRED`), and `Pending` state (`409 AI_ACTION_ALREADY_RESOLVED`) before invoking the real Inbound UseCase. |
| BR-AI-03 | **Ownership & optimistic concurrency:** Landlord tools always scope queries and mutations by `ownerId = currentUserId` (anti-IDOR) and carry the listing's `ConcurrencyToken` (`If-Match`) from Phase 1 into Phase 2 (`412 ETAG_MISMATCH` / `409 CONCURRENCY_CONFLICT` if modified concurrently). Unverified landlords cannot invoke `Available` transitions (`403 LANDLORD_NOT_APPROVED`). |
| BR-AI-04 | **Offline & LLM fallback:** When the client is offline (`IConnectivity`) or the LLM provider fails/throttles (`503 AI_PROVIDER_UNAVAILABLE`, `429 AI_QUOTA_EXCEEDED`), the app displays a localized graceful fallback message (`en-US` / `vi-VN`) instead of crashing. |
| BR-AI-05 | **Mock provider guardrail:** `MockAiAssistantProviderAdapter` is permitted only in `Development` (and unit tests); configuring `AiAssistant:Provider = "Mock"` outside `Development` must fail fast on API startup. |
| BR-AI-06 | **Prompt-injection & payload limits:** User message length is capped at 1,000 characters; at most 10 recent messages are sent to the LLM; at most 3 tool-calling rounds per turn; tool outputs are truncated (max 8 items) and wrapped as untrusted data so embedded text in listings/reports cannot hijack tool calls. |

### 7.16 Online deposit payment (BR-PAY) — US15
| ID | Rule |
|---|---|
| BR-PAY-01 | Purpose is `RoomDeposit` only; payer eligibility uses future `PaymentPayerPolicy` (authenticated JWT, role-agnostic — equivalent to `RequireAuthenticatedUser`, not role-filtering `StudentPolicy`) plus use-case payer eligibility: active `Student` or `Admin` allowed; `Landlord` → `403 PAYMENT_NOT_ALLOWED`; anonymous → `401 UNAUTHORIZED`; admin-locked or temporarily locked → `403 ACCOUNT_LOCKED`. `CreatePaymentOrderRequest.purposeType` is bound as a raw string and explicitly whitelisted via `Enum.IsDefined` against `PaymentPurposeType` before enum mapping (GUARDRAILS 1.5.1); unknown/unsupported value → `400 PAYMENT_INVALID_PURPOSE` (not generic `VALIDATION_FAILED`). Server snapshots `AmountVnd = Rooms.DepositVnd` (`Currency = VND`) for an `Available` room with `DepositVnd > 0` owned by a verified, non-locked landlord; request DTOs never carry amount, currency, status or payer; ineligible room → `409 ROOM_NOT_DEPOSITABLE`. |
| BR-PAY-02 | Creating a valid order (`Created`/`Pending`) holds the room exclusively for 15 minutes (`ExpiresAtUtc = CreatedAtUtc + 15 min`); at most one active (`Created`/`Pending`) order per `RoomId` (partial unique index); another student trying the same room → `409 ROOM_DEPOSIT_IN_PROGRESS`. Launcher token expiry only invalidates the launcher URL and does not expire an already-launched attempt or release the hold while the order is active. |
| BR-PAY-03 | A payer may hold at most one active (`Created`/`Pending`) order (partial unique index); trying to create another → `409 ACTIVE_PAYMENT_ORDER_EXISTS` (repeating the same idempotency key + same request returns the existing order `200`). |
| BR-PAY-04 | Order creation requires header `Idempotency-Key` (1–64 chars, opaque, scoped per `PayerUserId`); request fingerprint = canonical hash of `purposeType` + `roomId`; first creation `201` returns the new order, attempt and a fresh `checkoutAction` (raw launch URL once); same payer + same key + same fingerprint → `200` existing order with `checkoutAction: null` and no new attempt/hold/charge (only SHA-256 `LaunchTokenHash` is stored, so the raw launch URL cannot be reconstructed or re-served; a client needing a new launcher calls `createPaymentAttempt` while the order is active/unexpired and `AttemptCount < 3`; the old raw token cannot be reissued); same key + different fingerprint → `409 PAYMENT_IDEMPOTENCY_CONFLICT`; unique `(PayerUserId, IdempotencyKey)`. |
| BR-PAY-05 | Checkout uses a short-lived launcher: `launchUrl` points to `GET /api/payments/checkout/{launchToken}` returning minimal HTML that auto-submits an HMAC-SHA256-signed POST form to SePay Payment Gateway Sandbox (`POST https://pay-sandbox.sepay.vn/v1/checkout/init`); `launchToken` is 256-bit random base64url (43 chars), DB stores only `LaunchTokenHash` (SHA-256); the raw launch URL (`checkoutAction`) is returned once only in the direct responses that mint a new raw token — `201 createPaymentOrder` (attempt #1) and `200 createPaymentAttempt` (new attempt) — and is never persisted or re-served: `200` create replay, `getMyPaymentOrder`, and `cancelPaymentOrder` always return `checkoutAction: null`, and recovery after a lost response/expired launcher uses `createPaymentAttempt` (old raw token cannot be reissued). TTL `min(5 min, Order.ExpiresAtUtc)` expires only the launcher URL (it does not mark an already-launched attempt `Expired` while the order is active; an already-opened provider checkout page remains valid while the order is active), headers `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, CSP `form-action`; MAUI opens via system browser; invalid/expired token → `404 PAYMENT_LAUNCH_TOKEN_INVALID` (`application/problem+json` with the same no-store/referrer/CSP headers). Merchant/checkout/IPN secrets never reach client/git/logs. |
| BR-PAY-06 | `GET /api/payments/return` only renders/redirects to deep-link `roomtorentradar://payments/return?orderId=...` as a UX SIGNAL; browser redirect never changes payment state. MAUI always calls `GET /api/me/payment-orders/{paymentOrderId}` for server-authoritative status (this response's `checkoutAction` is always `null`; raw launch URL is never stored or re-served); payment state is never served from offline cache as truth (ADR-004); only verified IPN or trusted reconciliation can mark `Succeeded`. |
| BR-PAY-07 | Each `PaymentOrder` allows at most 3 `PaymentAttempts` (`AttemptNumber` 1..3) inside the 15-min window, each with unique `ProviderOrderRef = RTR-{first 12 chars of PaymentOrder.Id}-A{attemptNumber}`; 4th attempt → `409 PAYMENT_ATTEMPT_LIMIT_REACHED`; client state-changing attempt/cancel/review endpoints require strong `If-Match` (`428 IF_MATCH_REQUIRED` missing, `412 ETAG_MISMATCH` weak/stale, `409 CONCURRENCY_CONFLICT` concurrent write); invalid state/expired → `409 PAYMENT_INVALID_STATE`. Explicit attempt-vs-order failure model: a verified terminal provider failure for a matched attempt marks only that attempt `Failed` (other attempts unchanged); the order stays active (`Created`/`Pending`) while `AttemptCount < 3` and before `ExpiresAtUtc`, the hold continues, and the student may retry via `createPaymentAttempt`. The order itself becomes `Failed` ONLY when (a) the provider reports a verified terminal failure for the order itself (order-level failure event/lookup), OR (b) the final allowed attempt (`AttemptNumber = 3`) fails and no attempts remain; on order `Failed` set `FailedAtUtc`, mark the failed attempt `Failed`, mark other non-terminal attempts (`Initiated`/`Launched`) `Expired`, release the hold, retain history, and allow no further attempts. Timeouts never mark an attempt or the order `Failed`. `createPaymentAttempt` is DB-only plus local HMAC-SHA256 form signing/token creation (no outbound provider call, no 503), allowed on `Created`/`Pending` while `AttemptCount < 3` and before `ExpiresAtUtc` (advances `Created` → `Pending` or keeps `Pending`, `AttemptCount++`, new attempt `Initiated`, `Version++`, new ETag), returns a fresh `checkoutAction` (raw launch URL once, never stored/re-served), and does not invalidate earlier provider checkout pages. Attempt lifecycle: `Initiated → Launched` when the form is served; `Initiated/Launched → Succeeded` on verified success; `Initiated/Launched → Failed` on verified terminal provider failure for that attempt; non-terminal attempts (`Initiated`/`Launched`) `→ Expired` when the order transitions to `Expired`/`Cancelled`/`Failed` without success, or when another attempt/ConfirmSucceeded succeeds; `Succeeded` is terminal (never `→ Failed`); on `RequiresReview` attempts are frozen unchanged; on Admin `ConfirmSucceeded` matched attempt `Succeeded` (including from `Expired`/`Failed` when review was triggered by late/contradictory evidence) and other non-terminal attempts `Expired`; on `ResolveOffline` attempts stay unchanged; `TRANSACTION_VOID` after `Succeeded` keeps the attempt `Succeeded`. |
| BR-PAY-08 | Provider is `SepayGateway` (SePay Payment Gateway Sandbox / production) or `Mock` (Development/CI only; `Payments:UseMockProvider = false` by default; startup fails fast outside Development if `MerchantId`, `CheckoutSecretKey`, `IpnSecretKey`, `CheckoutInitUrl`, `OrderApiBaseUrl`, `PublicBaseUrl` are missing). `createPaymentOrder` and `createPaymentAttempt` perform DB-only work plus local HMAC-SHA256 form signing/token creation, make no outbound provider call and never return 503; checkout init is the browser auto-submitting the signed form to SePay, and browser checkout/init failure stays on the provider page, never marks `Failed` and never changes server state. `cancelPaymentOrder` looks up provider order detail and returns `503 PAYMENT_PROVIDER_UNAVAILABLE` when the provider is unavailable; `PaymentReconciliationService` handles lookup timeouts/5xx with up to +5 min grace; provider lookup timeout/5xx (cancel/reconciliation) never marks `Failed` and the order stays `Created`/`Pending` (order `Failed` follows only the BR-PAY-07 order-level terminal failure or final 3rd attempt failure rule). Distinguish SePay Payment Gateway Sandbox from SePay Bank Webhook Test Mode (not used). |
| BR-PAY-09 | `POST /api/webhooks/payments/sepay` reads the raw request body and never model-binds it to a validated camelCase DTO, then authenticates header `X-Secret-Key` (`IpnSecretKey`, distinct from checkout secret) against the raw body using `CryptographicOperations.FixedTimeEquals` before any JSON parsing or normalization; missing/invalid → `401` (even for empty, malformed or snake_case bodies; no framework `400 VALIDATION_FAILED` may pre-empt auth), log `AuthenticationResult = 'Rejected'`, `ProcessingStatus = 'RejectedAuth'` and `PayloadSha256`, no state change; `ProviderEventKey` may be `NULL` on `Rejected`/`RejectedAuth` rows when an unauthenticated payload has no parseable event id (still no raw payload/headers stored). Only after authentication does the adapter parse SePay's snake_case wire payload (`notification_type`, `order.order_invoice_number`, `order.order_amount`, `order.order_currency`, `order.order_status`, `transaction.transaction_id`, `transaction.transaction_status`, `transaction.transaction_amount`, `transaction.transaction_currency`) and normalize whitelisted fields into the internal camelCase `SepayIpnRequest`, deriving `notificationId`/`ProviderEventKey` as a SHA-256 fingerprint of the notification type, invoice, transaction ID and normalized order/transaction evidence (amounts, currencies, statuses; no top-level wire event id exists, timestamps and non-whitelisted fields are excluded) so an identical semantic replay is idempotent while changed amount/currency/status produces a distinct event key and cannot be hidden as a duplicate; `card_number`, `card_holder_name` and other non-whitelisted wire fields are discarded immediately. Accepted events stored append-only in `PaymentWebhookEvents` with whitelisted normalized fields + `PayloadSha256` only (never raw JSON, HTTP headers, secrets, `card_number`, `card_holder_name`); dedupe partial unique `(Provider, ProviderEventKey) WHERE AuthenticationResult = 'Accepted'` (applies only to accepted rows); duplicate → `200` ack, `DuplicateIgnored`, no effect. |
| BR-PAY-10 | Verified success (authenticated IPN or trusted reconciliation matching any attempt's `ProviderOrderRef` of an active order (`Created`/`Pending`), `AmountVnd`, `Currency = VND`, transaction reference for an active order (`Created`/`Pending`)) executes one `BEGIN IMMEDIATE` SQLite transaction: `PaymentOrders → Succeeded` (`SucceededAtUtc`), matched `PaymentAttempts → Succeeded` (from `Initiated`/`Launched`) and other non-terminal attempts `→ Expired`, `Rooms.Status Available → Rented` with `Version++` (ADR-016 extends ADR-011), `Notifications` (`DepositPaymentSucceeded` to Student, `RoomDepositReceived` to Landlord, `targetType = PaymentOrder`), then post-commit FCM pushes; fully idempotent (no double rent/notification/charge). If the room is no longer `Available`, order → `RequiresReview` instead of `Succeeded`. |
| BR-PAY-11 | For a correlated known order, authenticated evidence that mismatches amount/currency, conflicts with known order/attempt references (or conflicting transaction reference), arrives late after `Expired`/`Cancelled`/`Failed`, is `TRANSACTION_VOID` after `Succeeded`, is contradictory, or finds the room unavailable moves the order to `RequiresReview` with `ReviewReasonCode` in (`AmountMismatch`, `CurrencyMismatch`, `LatePayment`, `RoomUnavailable`, `TransactionVoid`, `UnmatchedReference`, `ContradictoryEvidence`); never silently `Succeeded`, never lose evidence; Admin is notified (`DepositPaymentRequiresReview`); repeated identical event for an already `Succeeded` order is an idempotent no-op. Evidence referencing an UNKNOWN order (no `PaymentOrder`/`PaymentAttempt` matches `ProviderOrderRef`/transaction) has no order to transition: record an accepted append-only `PaymentWebhookEvents` row with `PaymentOrderId = NULL`, `PaymentAttemptId = NULL`, `ProcessingStatus = 'UnmatchedOrder'`, normalized fields + `PayloadSha256` only, `NoteCode = 'UnmatchedReference'`; return `200 SepayIpnAckDto` with `received: true`, `processingStatus: UnmatchedOrder`, `paymentOrderId: null`; make no order/room/notification mutation and retain the evidence. `RequiresReview` + `UnmatchedReference` is reserved for a correlated known order whose evidence conflicts with its known references. For `TRANSACTION_VOID` after `Succeeded` the room remains `Rented` (no automatic revert). |
| BR-PAY-12 | Student `POST /api/me/payment-orders/{paymentOrderId}/cancel` requires strong `If-Match`; server first looks up provider order detail and moves to `Cancelled` (`CancelledAtUtc`) only when provider confirms not `CAPTURED`; if captured or invalid state → `409 PAYMENT_INVALID_STATE` and reconciliation continues; provider lookup unavailable → `503 PAYMENT_PROVIDER_UNAVAILABLE`. The `200` response returns `PaymentOrderDetailDto` with `checkoutAction: null` (raw launch URL is never stored/re-served). Active orders past `ExpiresAtUtc` are moved to `Expired` (`ExpiredAtUtc`) when provider is healthy (with up to +5 min grace on provider 5xx/timeout); cancellation/expiry/order `Failed` without success moves open attempts (`Initiated`/`Launched`) to `Expired` (order `Failed` only per BR-PAY-07; an attempt failure alone leaves the order active and open attempts unchanged); late provider success after `Expired`/`Cancelled`/`Failed` → `RequiresReview` (BR-PAY-11). |
| BR-PAY-13 | `PaymentReconciliationService` (`BackgroundService`) runs every 60 s: queries `GET https://pgapi-sandbox.sepay.vn/v1/order/detail/{order_invoice_number}` (Basic Auth) for active/unverified orders whose snapshotted `Provider` matches the currently configured provider (orders of another provider are not looked up or mutated), recovers `CAPTURED` payments missed when the Microsoft Dev Tunnel was down (matching any attempt of the active order), expires stale active orders and marks non-terminal attempts `Expired` when provider is healthy, gives up to +5 min grace on provider 5xx/timeout, never marks `Failed` purely from timeout, moves the order to `Failed` only per BR-PAY-07 (verified order-level terminal failure or final 3rd attempt failure; an attempt-only failure marks only that attempt `Failed` while the order stays active), records unknown-order evidence as `UnmatchedOrder` without order mutation, and logs structured per-order outcomes with `paymentOrderId`, `correlationId`, provider event key and outcome/review reason without secrets/PII/raw payload. |
| BR-PAY-14 | Admin-only (`AdminPolicy`) `POST /api/admin/payment-orders/{paymentOrderId}/resolve-review` requires strong `If-Match` and `ResolvePaymentReviewRequest { action, note }` where action ∈ `PaymentReviewResolutionAction` (`ConfirmSucceeded`, `ResolveOffline`): `ConfirmSucceeded` only when amount/currency match, `ReviewReasonCode != TransactionVoid`, room is still `Available`, AND no other active (`Created`/`Pending`) `PaymentOrder` exists for the same `RoomId` (enforced inside the same `BEGIN IMMEDIATE` transaction; else `409 PAYMENT_INVALID_STATE`) and applies the same atomic effect as BR-PAY-10: matched attempt `Succeeded` (including from `Expired`/`Failed` when review was triggered by late/contradictory evidence), other non-terminal attempts `Expired`, room `Available → Rented`, notifications; `ResolveOffline` requires trimmed note 5–500 chars → `ResolvedOffline` (manual refund handled outside system; attempts stay unchanged; no Refunds table/automated online refund/wallet/escrow/payout); after `TRANSACTION_VOID` following `Succeeded` the room remains `Rented` (no automatic revert; room can only change through normal landlord/room moderation flow), `SucceededAtUtc`/history retained, `ConfirmSucceeded` is never allowed for `TransactionVoid` review evidence (`ReviewReasonCode != TransactionVoid` is a mandatory eligibility predicate; `409 PAYMENT_INVALID_STATE` even if the room later becomes `Available` through normal landlord/room moderation flow) and only `ResolveOffline` resolves it; records `ReviewedByUserId`, `ReviewedAtUtc`, `ReviewResolutionNote`, increments `Version`, writes resilient post-commit `AuditLogs` + `DepositReviewResolved` notification; invalid state/action → `409 PAYMENT_INVALID_STATE` / `400 VALIDATION_FAILED`. |
| BR-PAY-15 | Least-privilege API surfaces & data minimization: Student endpoints scoped to JWT `sub` (`listMyPaymentOrders`, `getMyPaymentOrder`, `createPaymentOrder`, `createPaymentAttempt`, `cancelPaymentOrder`); another user's order → `404 NOT_FOUND` (anti-IDOR). Landlord `listLandlordDepositReceipts` returns only `Succeeded` orders of caller-owned rooms through `LandlordDepositReceiptDto`, omitting payer PII, card/provider internals and raw payloads. Admin uses `listAdminPaymentOrders`, `getAdminPaymentOrder`, `resolvePaymentOrderReview`. Financial history is never hard-deleted (FKs `ON DELETE RESTRICT`); `PaymentWebhookEvents` is append-only zero-PII. Lists use offset paging (`pageNumber`, `pageSize` max 50). Contract promoted into `docs/api/openapi.yaml` (T15.2). |

## 8. Risks (from Project Plan, with MVP-specific mitigations)

| Risk | Mitigation in product/design |
|---|---|
| Scope creep (20+ ideas) | §Out-of-scope list in PRD is binding; new ideas → Post-MVP backlog. US14 (chat) is the only addition to the 13 plan stories and is part of the MVP. |
| Academic workload | Contract-first specs (this doc set) enable parallel work; feature PRs ≤ 1 task. |
| Cloud cost | SQLite single datastore ([ADR-002](adr/adr-002-sqlite-single-datastore.md)); free tiers only. |
| Map/geolocation API limits | Mapsui with OpenStreetMap tiles (no key or billing), tile usage policy followed, no paid geocoding (pin-drop), routing cache ([ADR-006](adr/adr-006-maps-and-spatial-search.md), [ADR-007](adr/adr-007-routing-and-travel-time.md)). |
| Fake listings & privacy | Mandatory landlord account verification (`BR-AUTH-03`), post-publish report moderation with high-priority scam flagging (`BR-RPT-04..05`), transparent "Not verified" labelling on self-declared safety features (`BR-LST-08`), EXIF stripping, phone gating, minimal data. |
| Older, non-technical landlords (persona P3) do not read English | Vietnamese UI with in-app switch (NFR-08, BR-I18N-01..04); short labels, icons with text, landlord wizard with examples; Admin can help landlords publish during the pilot. |
| ICTU Google Workspace may block unknown third-party OAuth apps | Test early with one real `DTC…@ictu.edu.vn` account; only if it shows *Access blocked*, ask ICTU IT to trust the team's client ID; email/password sign-in stays the fallback (ADR-005). |
| Free public map and routing services change or have no guarantee (OpenStreetMap tiles, openrouteservice) | Tile address in one client setting so the provider can change (ADR-006); straight-line fallback for routing; every server-side external service sits behind a port with a Development mock (§10). |

## 9. Open questions

| # | Question | Owner | Default if unanswered |
|---|---|---|---|
| OQ-1 | Story points for US14–US21 (synced with Google Sheet `Sprint` tab: US14=5, US15=8, US16=8, US17=13, US18=5, US19=5, US20=5, US21=5). | Scrum Team | Resolved in `docs/prd.md` §5.1. |
| OQ-2 | Verify the 7 non-ICTU campus coordinates (seed in [erd.md §4.1](erd.md#41-campuses-reference-seeded)) before the pilot. | Team | Seed as listed; fix the seed file if a pin is off. |

Resolved decisions (2026-11-11):
- **Campuses:** ICTU plus the other Thái Nguyên University member schools in the city (8 campuses). Coordinates were looked up once from OpenStreetMap (free, no API key) — a one-time seed list, not a runtime dependency.
- **SSO provider:** Google (OIDC), domain `ictu.edu.vn`; student e-mail format `DTC<digits>@ictu.edu.vn` (see BR-AUTH-04).
- **Admin during the pilot:** one team member signs in with a seeded Admin account (`Admin:SeedAccounts` configuration) and performs all approvals/moderation.

## 10. External services (course scope)

Decided 2026-11-12. This is a course project: the app is demonstrated by the team on a laptop, emulator and team phones. There is **no public server, no domain, no store release and no APK distribution** (ADR-013). Everything below is free. Each service sits behind an outbound port with a mock that works only in Development, so nobody is blocked while keys are missing.

| Service | Used for (story) | Account / setup | Cost | Key stored in | Fallback |
|---|---|---|---|---|---|
| **Google Cloud: OAuth client** | Unified Google Sign-In for all Student/Landlord users incl. `@ictu.edu.vn` (US13, BR-AUTH-04) | One team Cloud project; consent screen *External*, scopes `openid email profile`; one Android client per developer debug-keystore SHA-1; custom URI scheme enabled ([ADR-005](adr/adr-005-authentication-and-session.md)) | Free, no card | user-secrets / env / git-ignored local config | e-mail + password sign-in; `MockGoogleIdTokenVerifierAdapter` (Development) |
| **OpenStreetMap tile server** | Map display, pins, polygon, pin-drop (US05, US08) | None; follow the tile usage policy ([ADR-006](adr/adr-006-maps-and-spatial-search.md)) | Free, no account, no key | — (tile address in a client setting) | change the tile address to another provider; cached tiles offline |
| **OpenRouteService** | Travel time by motorbike/walk/bus (US09); in-app directions (US05) | Free sign-up at account.heigit.org; host `api.heigit.org/openrouteservice` ([ADR-007](adr/adr-007-routing-and-travel-time.md)) | Free daily quota, no card | user-secrets / env / git-ignored `appsettings.Development.local.json` | straight-line distance (`isFallback`), `MockTravelTimeAdapter` |
| **Firebase Cloud Messaging** | Push for saved-search alerts and chat (US07, US14) | One Firebase project (Spark plan); `google-services.json` and the server service-account JSON stay out of git ([ADR-010](adr/adr-010-push-notifications-and-alerts.md)) | Free, no card | local file / env | in-app Notifications inbox; `MockPushNotificationAdapter` |
| **SMTP Mail (e.g. Gmail App Password)** | Email verification OTP for Local registration (US13, BR-AUTH-09, T13.10) | Any SMTP account (e.g. Gmail with 2FA + 16-char App Password, `smtp.gmail.com:587` STARTTLS); no runtime mock adapter | Free | user-secrets / env / git-ignored `appsettings.Development.local.json` | fail-fast outside Development; `503 EMAIL_DELIVERY_FAILED` if unconfigured or unreachable |
| **Microsoft Dev Tunnels** | HTTPS URL so physical team phones reach the API on the demo laptop | Sign in to Visual Studio or the `devtunnel` CLI with a Microsoft/GitHub account | Free | — | emulator only (`10.0.2.2`) |
| **SePay Payment Gateway Sandbox** | Online room deposit checkout form, IPN webhook and order-detail lookup (US15, ADR-016) | One shared team sandbox account: MerchantId, CheckoutSecretKey, IpnSecretKey, CheckoutInitUrl (https://pay-sandbox.sepay.vn/v1/checkout/init), OrderApiBaseUrl (https://pgapi-sandbox.sepay.vn), PublicBaseUrl (Dev Tunnels HTTPS for IPN/return) | Free sandbox | user-secrets / env / git-ignored appsettings.Development.local.json | MockPaymentProviderAdapter only in Development/CI; startup fails fast outside Development if required config is missing; 503 PAYMENT_PROVIDER_UNAVAILABLE only when provider order-detail lookup (cancel/reconciliation) is unavailable (create order/attempt make no provider call) |
| **GitHub + GitHub Actions** | Repo, PRs, CI | existing | Free | — | — |

Not used (removed from scope): public VM/hosting, Vercel/Render, domain/DuckDNS, Firebase App Distribution, Google Play, Apple Developer account, paid geocoding (pin-drop instead, ADR-006), Google Maps SDK (needs a billing account).
