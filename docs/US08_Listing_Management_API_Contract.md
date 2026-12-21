# US08 – Landlord Listing Management API Contract

This document is the authoritative API reference for **US08 (Landlord Listing Creation, Extended Metadata, Media/360° Gallery, Direct Publishing, and Management)** across the RoomToRentRadar ASP.NET Core Backend (`src/`) and .NET MAUI Client (`RoomToRentRadar/`).

---

## 1. Authentication, Authorization & Ownership

| Surface | Route Prefix | Required Auth / Role | Ownership Rule |
|---|---|---|---|
| Landlord Listing CRUD & Lifecycle | `/api/v1/landlord/listings` | Bearer JWT, Role `LANDLORD` (`AuthorizationPolicies.LandlordOnly`) | Caller `sub` / `NameIdentifier` must match `room.LandlordId`. Non-owned listings return `404 Not Found` (concealed). |
| Room Gallery Management | `/api/v1/rooms/{roomId}/gallery/*` | Bearer JWT, Role `LANDLORD` or `ADMIN` | Landlords may manage only their own rooms (`403 Forbidden` otherwise). Admins may override. |
| Public Room Detail | `GET /api/rooms/{id}` | Anonymous or Bearer JWT | Publicly visible (`Published` / `Verified`) listings only. `Unpublished`, `Rejected`, and legacy `RequiresAdminApproval` listings return `404 Not Found`. |
| Public Gallery Read | `GET /api/v1/rooms/{roomId}/gallery` | Anonymous | Returns empty gallery for non-displayable rooms; supports `ETag` / `If-None-Match` (`304 Not Modified`). |

### Security & Contact Masking Rules
- **Mass-assignment protection:** Backend controllers bind strictly to `ListingFormRequest`, `PublishListingRequest`, and `SelectListingCoverRequest`. Client-supplied privileged fields (`isVerified`, `isPublished`, `status`, `moderationStatus`, `landlordId`, `requiresAdminApproval`) are ignored.
- **Contact privacy (`GET /api/rooms/{id}`):**
  - Anonymous or unverified callers receive masked phone (`"*** (Yêu cầu xác thực để xem)"`) and `contactZalo = null` on publicly visible rooms.
  - Verified users (`is_verified = true` claim) receive the full contact phone and Zalo on publicly visible rooms.
  - Non-displayable statuses (`Rented`, `Unavailable`, etc.) return `contactInformation = null` and `administrativeAddress = null`.
  - `Unpublished`, `Rejected`, or `RequiresAdminApproval` rooms return `404 Not Found` on `GET /api/rooms/{id}`.

---

## 2. Direct Publishing Lifecycle (No Admin Approval Required)

Listings publish directly without blocking on Admin review:

- **Create Draft (`publishImmediately=false`):** Persists an `Unpublished` draft (`Status = Pending`, `IsPublished = false`, `IsVerified = false`, `IsPubliclyVisible = false`). Allows deferred photo uploads via `/api/v1/rooms/{roomId}/gallery/photos` and deferred coordinates until publish.
- **Create & Publish Immediately (`publishImmediately=true` or omitted):** Requires valid coordinates and at least 3 standard photos. Publishes immediately (`Status = Available`, `ModerationStatus = Published`, `IsPublished = true`, `IsPubliclyVisible = true`, `IsVerified = false`) and synchronizes Explore / Search / Map projections.
- **Publish / Re-publish (`POST /api/v1/landlord/listings/{listingId}/publish`):** Transitions an `Unpublished` listing (or refreshes a `Published` listing) into `Published` / `Available` once it has valid coordinates and >= 3 standard photos. Rejected listings cannot be self-published (`400 Bad Request`).
- **Unpublish / Hide (`POST /api/v1/landlord/listings/{listingId}/unpublish`):** Transitions the listing to `Unpublished` / `Pending`, hides public search/map projections, and returns `204 No Content`. Photos and metadata remain intact so the landlord can edit and re-publish later.
- **Editing a Published/Verified Listing (`PUT /api/v1/landlord/listings/{listingId}`):** Preserves live `Published` visibility on Explore/Search/Map; resets `IsVerified` badge to `false` if previously verified.
- **Deletion scope:** Hard-deleting listings via `/api/v1/landlord/listings/{id}` is intentionally not exposed; landlords hide listings using `/unpublish`.

---

## 3. Landlord Listing Endpoints

### 3.1. List My Listings
- **Endpoint:** `GET /api/v1/landlord/listings`
- **Response `200 OK`:** `LandlordListingSummaryResponse[]`
  - `listingId`, `title`, `address`, `monthlyRentVnd`, `depositVnd`, `areaM2`, `roomType`, `status`, `moderationState` (`Published` | `Verified` | `Unpublished` | `PendingReview` | `Rejected` | `Rented` | `UnderMaintenance`), `isVerified`, `isPubliclyVisible`, `canPublish` (`true` only when the landlord may directly publish/re-publish without admin approval), `thumbnailUrl`, `photoCount`, `createdAtUtc`, `lastUpdatedUtc`, `latitude`, `longitude`.

### 3.2. Get Owned Listing Detail
- **Endpoint:** `GET /api/v1/landlord/listings/{listingId}/detail`
- **Response `200 OK`:** `LandlordListingDetailResponse`
  - All summary fields plus `description`, `imageUrls`, `availableRoomCount`, `maxOccupants`, `availableFrom` (`yyyy-MM-dd` or `null`), `rentalFees`, `administrativeAddress`, `contactInformation`, `amenities`, `facilities`, `rentalRules`, `coverImageId`, `coverImageUrl`, `images` (`ListingImageDto[]`).
  - Each `ListingImageDto` contains `{ id, url, thumbnailUrl, imageType, is360, isCoverImage, displayOrder }`.

### 3.3. Get Owned Listing Coordinates
- **Endpoint:** `GET /api/v1/landlord/listings/{listingId}`
- **Response `200 OK`:** `{ listingId, latitude, longitude }`

### 3.4. Create Listing (Draft or Direct Publish)
- **Endpoint:** `POST /api/v1/landlord/listings`
- **Content-Type:** `multipart/form-data`
- **Optional Header:** `Idempotency-Key: <client-generated-token>` (produces a deterministic listing ID per `(ownerId, key)` so retries after dropped responses do not create duplicates).
- **Request Limits:** Max total payload `130 MB`; max single photo file `10 MB`.
- **Multipart Fields:**
  - Core scalars: `title`, `address` (synthesized from structured address when supplied), `monthlyRentVnd`, `depositVnd`, `areaM2`, `roomType` (`BoardingRoom` | `MiniApartment` | `WholeHouse` | `Dormitory`), `description` (optional), `campusId` (optional, default `campus-ictu`).
  - Location: `latitude`, `longitude` (required when `publishImmediately != false`).
  - Availability: `availableRoomCount` (int >= 0, required on create), `maxOccupants` (int >= 1, required on create), `availableFrom` (`yyyy-MM-dd`, optional).
  - Structured Address (required on create): `provinceCode`, `wardCode` (validated against the Vietnam 34-province / ward catalog), `streetAddress` (1..200 chars).
  - Contact JSON (required on create): `contactInformation` = `{ contactName, contactPhone, contactZalo?, landlordType }` (`Owner` | `Broker`).
  - Fees JSON (optional): `fees` = `{ electricityFee?, waterFee?, garbageFee?, internetFee?, parkingFee? }`, `otherFees` = `[{ name, amount?, billingType }]` (max 10).
  - Amenities JSON (optional): `amenities` = `string[]` (canonical amenity codes from `AmenityCatalog`).
  - Facilities JSON (required complete on create): `facilities` = `{ washingMachineType, bathroomType, kitchenType, parkingType }` (`None` | `Shared` | `Private`).
  - Rental Rules JSON (required core rules on create): `rentalRules` = `{ accessHoursType, curfewTime?, livesWithLandlord, allowsPets, allowsCooking, visitorPolicy, visitorConditions?, tenantGenderPreference, minimumLeaseMonths, paymentCycleMonths, hasRentalContract }`.
  - Publishing & Media: `publishImmediately` (`"true"` | `"false"`, defaults to `true`), `photos` (0..12 JPG/PNG files; >= 3 required when publishing immediately), `panoramaPhotos` (0..3 360° files), `coverPhotoIndex` (0-based index into `photos`).
- **Response `201 Created`:** `ListingWriteResponse` (`{ listingId, id, status, imageUrls, latitude, longitude, isPublished, isVerified, isPubliclyVisible, coverImageId, coverImageUrl, images }`).

### 3.5. Update Listing (Presence-Aware Patch)
- **Endpoint:** `PUT /api/v1/landlord/listings/{listingId}`
- **Content-Type:** `multipart/form-data`
- **Behavior:**
  - Core fields are always validated against official scalar bounds.
  - Extended fields use **presence-aware merging**: omitted extended fields preserve existing persisted values (including `null` on pre-T08.6 legacy rooms); explicitly supplied fields are validated and merged.
  - Modifying the address requires supplying valid new `latitude` and `longitude`.
  - Gallery updates: supply `imageUrlsToRetain` / `panoramaUrlsToRetain` and/or new `photos` / `panoramaPhotos`, or set `replaceGallery=true` / `replacePanoramas=true` (mutually exclusive with retain lists).
  - Cover update: supply either `coverImageId` (existing server image ID) OR `coverPhotoIndex` (0-based index into **newly uploaded** `photos` only), never both.
- **Response `200 OK`:** `ListingWriteResponse`

### 3.6. Publish / Re-publish Listing
- **Endpoint:** `POST /api/v1/landlord/listings/{listingId}/publish`
- **Body (optional JSON):** `{ "coverImageId": "<optional-standard-photo-id>" }`
- **Preconditions:** Valid coordinates, >= 3 standard photos, not `Rejected`, `coverImageId` (if supplied) must reference a non-360° photo belonging to the listing.
- **Response `200 OK`:** `ListingWriteResponse`

### 3.7. Select Cover Image
- **Endpoint:** `PATCH /api/v1/landlord/listings/{listingId}/cover`
- **Body (JSON):** `{ "coverImageId": "<standard-photo-id>" }`
- **Response `200 OK`:** `ListingWriteResponse`

### 3.8. Unpublish / Hide Listing
- **Endpoint:** `POST /api/v1/landlord/listings/{listingId}/unpublish`
- **Response `204 No Content`**

---

## 4. Room Gallery Endpoints Used by US08

| Method & Route | Auth | Purpose |
|---|---|---|
| `GET /api/v1/rooms/{roomId}/gallery` | Anonymous | Public 2D & 360° gallery with `Cache-Control` and `ETag` (`304`). |
| `GET /api/v1/rooms/{roomId}/gallery/manage` | `LANDLORD`, `ADMIN` | Owner/Admin managed gallery including `Unpublished` drafts and legacy unseeded `Room.ImageUrls`. |
| `POST /api/v1/rooms/{roomId}/gallery/photos` | `LANDLORD`, `ADMIN` | Upload one photo (`file`, `is360`, `isCover`, `caption`, optional `Idempotency-Key` / `clientUploadId`). Validates magic bytes, <= 10 MB, max 12 total, max 3 panorama. Returns `201 Created` (`RoomPhotoDto`). |
| `DELETE /api/v1/rooms/{roomId}/gallery/photos/{photoId}` | `LANDLORD`, `ADMIN` | Deletes photo from gallery & blob storage. Returns `204 No Content`. |
| `PATCH /api/v1/rooms/{roomId}/gallery/reorder` | `LANDLORD`, `ADMIN` | Reorders gallery photos and/or sets `coverPhotoId`. Returns `200 OK` (`RoomGalleryResponse`). |

---

## 5. Official Validation Rules (Synchronized Frontend & Backend)

Backend configuration sets `"Listings": { "RequireExtendedFieldsOnCreate": true }` by default (both `appsettings.json` and `ListingValidationOptions`), mirrored by MAUI `CreateListingViewModel` (`requireExtendedFieldsOnCreate: true`).

| Field | Rule (Create & Update) | Draft vs Official Publish |
|---|---|---|
| `title` | Required, trimmed length `10..100` chars | Same |
| `monthlyRentVnd` | Whole VND amount `100,000 .. 50,000,000` | Same |
| `depositVnd` | Whole VND amount `0 .. min(3 × monthlyRentVnd, 150,000,000)` | Same |
| `areaM2` | Finite number `5.0 .. 200.0` m² | Same |
| `roomType` | One of `BoardingRoom`, `MiniApartment`, `WholeHouse`, `Dormitory` | Same |
| `description` | Optional, max `2,000` chars | Same |
| `availableRoomCount` | Whole integer `>= 0` (required on Create; cannot clear to null once set on Update) | Same |
| `maxOccupants` | Whole integer `>= 1` (required on Create; cannot clear to null once set on Update) | Same |
| `provinceCode`, `wardCode`, `streetAddress` | Valid catalog province + matching ward + street `1..200` chars (required on Create; optional if untouched on Update) | Same |
| `latitude`, `longitude` | Both finite (`[-90, 90]`, `[-180, 180]`), never half-pair | Optional on Draft (`publishImmediately=false`); **Required** on immediate publish & `/publish` |
| `photos` / `panoramaPhotos` | JPG/PNG only, magic-byte verified, `<= 10 MB` each, total `<= 12`, panorama `<= 3` | Draft allows `0..12` standard photos; **>= 3 standard photos required** to publish |
| `contactInformation` | `contactName` (1..100), Vietnam mobile `contactPhone` (`0[35789]xxxxxxxx`), optional Vietnam mobile `contactZalo`, `landlordType` (`Owner`\|`Broker`). Required on Create. | Same |
| `fees` & `otherFees` | Optional; non-negative whole VND when billed; max 10 `otherFees`; `Free`/`IncludedInRent`/`NotSpecified` disallow amount | Same |
| `facilities` | All 4 (`washingMachineType`, `bathroomType`, `kitchenType`, `parkingType` in `None`\|`Shared`\|`Private`) required on Create | Same |
| `rentalRules` | All 9 core rules (`accessHoursType`, `livesWithLandlord`, `allowsPets`, `allowsCooking`, `visitorPolicy`, `tenantGenderPreference`, `minimumLeaseMonths`, `paymentCycleMonths`, `hasRentalContract`) required on Create; `curfewTime` (`HH:mm`) required iff `Curfew`; `visitorConditions` (1..500) required iff `Conditional` | Same |

---

## 6. Error Contract & Status Codes

All error responses return RFC 7807 `application/problem+json`:

| Status | Trigger | Payload Shape |
|---|---|---|
| `400 Bad Request` | Validation failure (`RequestValidationException` or `ListingDomainException`) | `{ status: 400, title: "Validation Failed", detail, errors: { "<fieldName>": ["<message>"] } }` |
| `401 Unauthorized` | Missing/expired/invalid JWT | Standard ProblemDetails / empty 401 |
| `403 Forbidden` | Authenticated user lacks `LANDLORD` role or fails gallery ownership | ProblemDetails |
| `404 Not Found` | Listing/photo does not exist, belongs to another landlord, or public detail requested for `Unpublished`/`Rejected` room | ProblemDetails |
| `409 Conflict` | Cosmos ETag optimistic concurrency mismatch, duplicate upload conflict, or idempotency key conflict | ProblemDetails |
| `500 Internal Server Error` | Unhandled server exception (redacted detail) | ProblemDetails |

---

## 7. Cosmos DB Backward Compatibility

Pre-US08 and transitional Cosmos DB `RoomDocument` records are preserved without destructive migrations or fabricated business defaults:
- **Tolerant Persistence Rehydration:** `RoomDocument.ToDomain()` uses dedicated DDD persistence `Rehydrate(...)` factories (`RentalFees`, `AdministrativeAddress`, `ContactInformation`, `RoomFacilities`, `RentalRules`) and case-insensitive enum parsing so legacy documents with missing fields, `null` collections, pre-validation landline phone formats, or legacy billing values read cleanly without HTTP 500 errors.
- **Unmapped Property Preservation:** `RoomDocument` and its nested sub-documents declare `[JsonExtensionData] AdditionalProperties`. On `CosmosRoomRepository.UpdateAsync`, non-system unmapped properties from the existing Cosmos document are copied forward (excluding Cosmos system metadata `_rid`, `_self`, `_attachments`, `_ts`, `_etag`) so legacy fields are never silently lost on update.
- **Zero Synthetic Defaults:** `EditListingViewModel` and `UpdateListingUseCase` keep legacy `null` extended fields as `null` unless the landlord explicitly supplies new values.
