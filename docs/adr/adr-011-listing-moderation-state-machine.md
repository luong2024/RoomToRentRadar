# ADR-011: Listing lifecycle state machine, direct publication and post-publish moderation

- **Status:** Accepted (revised 2026-12-08)
- **Date:** 2026-11-11 (revised 2026-12-08)
- **Related:** US01 AC2/AC4, US02 AC3, US07 AC2, US08 AC1–AC4, US12, US19, BR-LST-04..08, BR-ALR-02..03, BR-AUTH-03, BR-RPT-01..05.

## Context
Trust is the product's main differentiator (Project Plan risk #6), and two open PRs modelled availability differently (`bool IsAvailable` vs a `RoomStatus` enum). One explicit lifecycle is required so that renting, unpublishing and admin takedown have unambiguous states.

The original design added a second, per-listing pre-publish review (the `UC-41` queue: `PendingReview` → Admin approve → `Available`, plus a `NeedsReReview`/`Changes` queue for material edits). In practice that queue blocked landlord UX — every new room and every material edit disappeared from the public feed until an Admin acted — and it duplicated trust gates that already exist: landlord identity verification (`UC-40`/US19) and the report queue (`UC-42`/US12, which can suspend a live listing). The revision below keeps a single pre-publish trust gate and moves moderation to after publication.

## Options considered
| Option | Pros | Cons |
|---|---|---|
| Booleans (`IsAvailable`, `IsVerified`, `IsPublished`) | Simple | Invalid combinations representable (GUARDRAILS 1.5.3 violation) |
| Two-level pre-moderation (landlord verification **plus** per-listing `PendingReview`/`Rejected` and a re-review `Changes` queue) | Maximum pre-publish control | Landlord waits on an Admin for every new room and material edit; duplicated queue work; listing hidden during routine edits |
| **Single pre-publish trust gate (verified landlord) + direct publication to `Available` + report-driven post-moderation (`Suspended`)** | Invalid states unrepresentable; landlord publishes immediately; smaller admin queue; reuses existing verification and reports | A short post-publication risk window before a report is resolved |

## Active Decision (Effective 2026-12-08)

### 1. Single pre-publish trust gate and active-account check
A listing may be created or republished only by a **verified landlord**: `Users.IsVerified = true` (set by `UC-40`, `BR-AUTH-03`, `BR-ADM-01`). That is the *only* pre-publish gate.

The server re-reads the account from the database at `CreateListing`, `UpdateListing`, `Republish` and `MarkAvailable` — never trusting the token alone. The request is denied unless the account is still verified, is not admin-locked (`IsLockedByAdmin`), and is not temporarily locked out (`LockoutEndUtc` / `IsLockedOut` per `BR-AUTH-05`). A stale 30-minute JWT therefore must not authorize a publish, an edit that changes live content, or a `Rented → Available` re-activation. A denied action returns `403` (`BR-AUTH-03`, `BR-LST-06`, `BR-ADM-02`).

### 2. Direct publication state machine
A verified landlord's new listing is published straight to `Available`. There is **no** `PendingReview` or `Rejected` state on the happy path, and **no** `Suspended → PendingReview` transition. Post-publication moderation enters via a report and moves a listing to `Suspended`.

```mermaid
stateDiagram-v2
  [*] --> Available: CreateListing (Verified Landlord)
  Available --> Rented: MarkRented (Owner)
  Rented --> Available: MarkAvailable (Owner)
  Available --> Unpublished: Unpublish (Owner)
  Rented --> Unpublished: Unpublish (Owner)
  Unpublished --> Available: Republish (Verified Owner)
  Available --> Suspended: Suspend via Report (Admin, reason)
  Rented --> Suspended: Suspend via Report (Admin, reason)
  Unpublished --> Suspended: Suspend via Report (Admin, reason)
```

### 3. State transition matrix
`CreateListing` is a **creation**, not a transition on an existing row: it has no `If-Match` precondition and returns `201` with `ETag "1"` (`Version = 1`). Every later mutation requires a strong `If-Match` header carrying the current `Version` (optimistic concurrency; missing → `428`, stale/weak → `412`, concurrent write → `409`, ADR-012).

| From | Action | To | Actor / Policy | Concurrency | Side effects |
|---|---|---|---|---|---|
| (none) | CreateListing | Available | Verified landlord (`Users.IsVerified`, server re-read) | No `If-Match`; `201` + `ETag "1"` (Version 1) | `PublishedAtUtc` set (first publication); `VerifiedAtUtc` set; `VerifiedByUserId = null`; `IsSafetyVerified = false`; publishes `ListingPublished` → US07 alerts |
| Available | MarkRented | Rented | Owner landlord (anti-IDOR) | Strong `If-Match` (Version) | `Status = Rented`; `LastUpdatedAtUtc` updated; Version++ |
| Rented | MarkAvailable | Available | Owner landlord (anti-IDOR, server account re-read) | Strong `If-Match` (Version) | `Status = Available`; `PublishedAtUtc`/`VerifiedAtUtc` unchanged; **no** `ListingPublished` re-emit |
| Available | Unpublish | Unpublished | Owner landlord (anti-IDOR) | Strong `If-Match` (Version) | `Status = Unpublished`; Version++ |
| Rented | Unpublish | Unpublished | Owner landlord (anti-IDOR) | Strong `If-Match` (Version) | `Status = Unpublished`; Version++ |
| Unpublished | Republish | Available | Verified owner landlord (server account re-read) | Strong `If-Match` (Version) | `Status = Available`; if `PublishedAtUtc == null` (migrated legacy room) set `PublishedAtUtc`/`VerifiedAtUtc` now and publish `ListingPublished` **once**; otherwise no re-emit |
| Available | Suspend via Report | Suspended | Admin via `resolveReport` with reason (UC-42) | No `If-Match`; report must still be `Open` (`409` otherwise); Room `Version` is checked on save (`409` on concurrent write) | `Status = Suspended`; audit log; public/detail `404` for non-owner/non-admin (BR-LST-04a) |
| Rented | Suspend via Report | Suspended | Admin via `resolveReport` with reason (UC-42) | No `If-Match`; report must still be `Open` (`409` otherwise); Room `Version` is checked on save (`409` on concurrent write) | `Status = Suspended`; audit log; public/detail `404` for non-owner/non-admin |
| Unpublished | Suspend via Report | Suspended | Admin via `resolveReport` with reason (UC-42) | No `If-Match`; report must still be `Open` (`409` otherwise); Room `Version` is checked on save (`409` on concurrent write) | `Status = Suspended`; audit log; public/detail `404` for non-owner/non-admin |

`UpdateListing` is not a state transition but mutates an `Available`/`Rented`/`Unpublished` listing: it requires a strong `If-Match` and a server-side account re-read (same `403` rule as above) so a revoked or locked landlord cannot edit a live listing with a stale JWT.

Legacy `PendingReview` and `Rejected` are **not** happy-path transitions; see the legacy policy in §5.

### 4. Metadata rules
- **`PublishedAtUtc`:** set once, when the room first becomes `Available` (`CreateListing`, or the first `Republish` of a migrated legacy room whose `PublishedAtUtc == null`). It is immutable afterwards. This first publication is what triggers the `ListingPublished` domain event → US07 alerts. `MarkAvailable` and any `Republish` of an already-published room do **not** re-trigger alerts.
- **`VerifiedAtUtc`:** set at that same first publication under a verified landlord; never cleared afterwards.
- **`VerifiedByUserId`:** `null` on direct publish — there is no per-listing Admin approval.
- **`IsSafetyVerified`:** `false` on direct publish. Landlord-declared safety criteria carry `IsConfirmed = false` and the UI labels them "Not verified"/"Chưa xác minh". It is never auto-set to `true` merely because the listing is `Available`. A standalone Admin safety audit is **Deferred/Post-MVP** (see handoff).
- **`NeedsReReview`:** **Deprecated.** The column and DTO field are kept for compatibility and are always `false`; `T08.11` stops setting it to `true`, and there is no `Changes` queue.

### 5. Suspended and legacy policy
- **Suspended is terminal for the landlord in the US08 MVP.** There is no Resubmit or self-restore. A suspended listing is hidden from the public (detail returns `404` for non-owner/non-admin, `BR-LST-04a`).
- **Admin-only Unsuspend** (`Suspended → Unpublished` with a reason and an audit log entry) is deferred to US20 (`T20.1`–`T20.3`).
- **Legacy DB rows** in `PendingReview`/`Rejected`: the enum values remain for compatibility. `T08.11` backfills them to `Unpublished` with `NeedsReReview = 0` and does **not** auto-publish them; a verified landlord then calls `Republish` manually.
- **`resubmitListing` is deprecated** and returns `409 INVALID_STATE_TRANSITION`. The six `UC-41` endpoints remain deprecated.
- **`/api/admin/rooms/{roomId}/suspend` is deprecated** as a `UC-41` queue endpoint, but suspend capability remains official through `resolveReport` (`UC-42`).

## Consequences
- **Positive:** landlords publish in one step (faster, clearer UX); the admin queue shrinks to landlord verification (`UC-40`) plus reports (`UC-42`); one testable state model; reuses the existing trust gates instead of adding a parallel one; alerts fire deterministically on first publication.
- **Negative — post-publication risk window:** a problematic listing is briefly visible before a report is filed and resolved. This is accepted because the report queue can suspend a live listing quickly, and the trade-off is the removal of the blocking pre-publish wait.

## Compliance
- State-transition tests cover every allowed transition in the matrix and every forbidden transition (including `PendingReview`/`Rejected` as non-happy-path and deprecated `resubmitListing` → `409`).
- Visibility tests confirm `Suspended` returns `404` to non-owner/non-admin, and search/feed shows only `Status == Available` with a verified landlord that is not admin-locked (`Users.IsLockedByAdmin = 0`).
- Migration/backfill test: existing `PendingReview`/`Rejected` rows become `Unpublished` with `NeedsReReview = 0`; already-published `Available`/`Rented` rows keep their status and timestamps.
- First-publication tests: `CreateListing` and the first `Republish` of a migrated legacy room set `PublishedAtUtc`/`VerifiedAtUtc` and emit `ListingPublished` exactly once; later `Republish`/`MarkAvailable` do not.
- Account re-check tests: `CreateListing`, `UpdateListing`, `Republish` and `MarkAvailable` return `403` when the caller is unverified, admin-locked or temporarily locked out after the JWT was issued.
- Report-driven suspend tests confirm `resolveReport` moves a listing to `Suspended` and writes the audit log; resolving an already-resolved report returns `409`.

## Handoff
| Owner | Work |
|---|---|
| **T08.11** | `Room.Create`/`UpdateDetails`/`DeclareSafetyFeatures`/`Republish`/`Resubmit`, `CreateListingUseCase`, `UpdateListingUseCase`, `RepublishListingUseCase`, `MarkListingAvailableUseCase`, SQLite migration/backfill (`PendingReview`/`Rejected` → `Unpublished`, `NeedsReReview = 0`), seed data, `SqliteRoomSearchReadModel` visibility/lock condition (`u.IsLockedByAdmin = 0`), `openapi.yaml`/`erd.md` updates, and tests for migration, first-time `Republish`, `ListingPublished` idempotency and the four account re-checks. |
| **T08.12** | `SCR-LL-01`/`SCR-LL-02` and `AppResources` (remove pending/re-review states; label safety criteria "Not verified"/"Chưa xác minh"). |
| **US20 (`T20.1`–`T20.3`)** | Admin unsuspend decision (`Suspended → Unpublished` with reason + audit log). |

**Source of truth:** this ADR and the linked rules define the required behaviour. If `T08.11` code or `openapi.yaml`/`erd.md` disagrees, the code/contract is corrected in the `T08.11` PR — the requirement is not relaxed to match an incomplete implementation. Migration must only move legacy `PendingReview`/`Rejected` rows; it must not touch already-published rows or timestamps.

## History

### Addendum (2026-12-08) — Pre-publish listing review queue (`UC-41`) retired
- **Decision:** Keep **Level 1 — landlord verification** (`Users.IsVerified`, `UC-40`) as the trust gate and retire the **Level 2 — pre-publish listing approval & re-review queues** (`Listings`/`Changes` in `SCR-ADM-01`, `SCR-ADM-02`, `UC-41`). Verified landlords publish listings directly to `Available`; post-publish moderation is handled via the Admin **Reports** queue (`UC-42`, `SCR-ADM-03`, `Suspended`).
- **Transition plan:** `SCR-ADM-01` is simplified to **Users | Reports** in US19 (`T19.2`), and the 6 `UC-41` OpenAPI endpoints are marked `deprecated: true`. Migrating `Room.Create` / `CreateListingUseCase` (and related US08 UI/tests) from `PendingReview` to direct `Available` publication is tracked as a dedicated US08 follow-up PR outside US19 scope.

### Historical Decision (2026-11-11, Superseded on 2026-12-08)
The original accepted design used **two-level verification**:
- **Level 1 — landlord verification:** Admin approves the landlord account (`Users.IsVerified`); only verified landlords can create listings.
- **Level 2 — listing verification:** each new listing started `PendingReview`; Admin approval moved it to `Available` and set `VerifiedAtUtc` (plus confirmed safety features). The lifecycle was `PendingReview → Available/Rejected`, `Rejected → PendingReview` (Resubmit), `Available ⇄ Rented`, `Available/Rented → Unpublished`, `Unpublished → Available`, and `Available/Rented/Unpublished → Suspended → PendingReview`. `Room` exposed domain methods (`Approve`, `Reject`, `Resubmit`, `MarkRented`, `MarkAvailable`, `Unpublish`, `Republish`, `Suspend`) that threw `InvalidStateTransitionException` (→ HTTP `409`), with no public `Status` setter. Material edits on `Available`/`Rented` set `NeedsReReview = true`, and an Admin `AcknowledgeChanges` cleared it or `Suspend`ed the room. Public visibility was `Status == Available` and landlord verified.

This two-level design is retained here only as history; it was superseded by the Active Decision above on 2026-12-08.
