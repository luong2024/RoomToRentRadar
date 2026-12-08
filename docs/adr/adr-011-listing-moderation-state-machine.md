# ADR-011: Listing lifecycle state machine and two-level verification

- **Status:** Accepted
- **Date:** 2026-11-11
- **Related:** US01 AC4, US02 AC3, US08 AC2–AC3, US12, BR-LST-04..08, BR-AUTH-03

## Context
Trust is the product's main differentiator (Project Plan risk #6). Two open PRs model availability differently (`bool IsAvailable` vs `RoomStatus`). We need one explicit lifecycle that supports pending review, rejection, rented, unpublish and admin takedown, without hiding live listings for minor edits (Rightmove agents edit live listings).

## Options considered
| Option | Pros | Cons |
|---|---|---|
| Booleans (`IsAvailable`, `IsVerified`, `IsPublished`) | Simple | Invalid combinations representable (GUARDRAILS 1.5.3 violation) |
| Pre-moderation of every edit | Maximum control | Listing disappears on every price change → bad landlord UX, admin overload |
| **Single `Status` enum + `VerifiedAtUtc` + `NeedsReReview` flag (post-moderation of material edits)** | Invalid states unrepresentable; live listings stay live; admin queue small | Small window where a material edit is live before review |

## Decision
- **Level 1 — landlord verification:** Admin approves the landlord account (`Users.IsVerified`). Only verified landlords can create listings.
- **Level 2 — listing verification:** each new listing starts `PendingReview`; Admin approves → `Available` and sets `VerifiedAtUtc` (+ confirms safety features).
- States & transitions exactly as BR-LST-04:

```mermaid
stateDiagram-v2
  [*] --> PendingReview: CreateListing
  PendingReview --> Available: Approve (Admin)
  PendingReview --> Rejected: Reject (Admin, reason)
  Rejected --> PendingReview: Resubmit (Landlord)
  Available --> Rented: MarkRented
  Rented --> Available: MarkAvailable
  Available --> Unpublished: Unpublish
  Rented --> Unpublished: Unpublish
  Unpublished --> Available: Republish
  Available --> Suspended: Suspend (Admin)
  Rented --> Suspended: Suspend (Admin)
  Unpublished --> Suspended: Suspend (Admin)
  Suspended --> PendingReview: Resubmit (Landlord)
```

- Implemented as domain methods on `Room` (`Approve`, `Reject`, `Resubmit`, `MarkRented`, `MarkAvailable`, `Unpublish`, `Republish`, `Suspend`) that throw `InvalidStateTransitionException` (→ HTTP 409) on illegal transitions. No public setter for `Status`.
- Material edits (address, pin, room type, new photos) on `Available`/`Rented` set `NeedsReReview = true`; Admin `AcknowledgeChanges` clears it or `Suspend`s.
- Public visibility = `Status == Available` and landlord verified.

## Consequences
- Positive: one model for US01, US02, US06, US08, US12; testable transitions.
- Negative: PR #6 / PR #16 must adopt this model.

## Compliance
Table-driven unit tests covering every allowed and forbidden transition.

## Addendum (2026-12-08) — Pre-publish listing review queue (`UC-41`) retired
- **Decision:** Keep **Level 1 — landlord verification** (`Users.IsVerified`, `UC-40`) as the trust gate and retire the **Level 2 — pre-publish listing approval & re-review queues** (`Listings`/`Changes` in `SCR-ADM-01`, `SCR-ADM-02`, `UC-41`). Verified landlords publish listings directly to `Available`; post-publish moderation is handled via the Admin **Reports** queue (`UC-42`, `SCR-ADM-03`, `Suspended`).
- **Transition plan:** `SCR-ADM-01` is simplified to **Users | Reports** in US19 (`T19.2`), and the 6 `UC-41` OpenAPI endpoints are marked `deprecated: true`. Migrating `Room.Create` / `CreateListingUseCase` (and related US08 UI/tests) from `PendingReview` to direct `Available` publication is tracked as a dedicated US08 follow-up PR outside US19 scope.
