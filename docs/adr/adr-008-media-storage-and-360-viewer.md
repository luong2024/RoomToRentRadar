# ADR-008: Photo storage behind a port, SkiaSharp renditions, Pannellum 360° viewer

- **Status:** Accepted
- **Date:** 2026-11-11
- **Related:** US03, US08, BR-MED-01..05, ERD `RoomPhotos`

## Context
Listings need 3–20 photos and up to 3 panoramas (≤ 10 MB JPG/PNG). Students browse on mobile data, so the list must load small images and the gallery must load progressively. A 360° viewer is required; MAUI has no built-in panorama control.

## Options considered
| Concern | Options | Choice |
|---|---|---|
| Storage | Azure Blob · Cloudinary free tier · **local disk on the API host behind `IPhotoStoragePort`** | Local disk now (free, zero setup); Blob later = new adapter only |
| Image processing | ImageSharp (split licence) · Magick.NET · **SkiaSharp (MIT, already in the MAUI ecosystem)** | SkiaSharp |
| Upload flow | Multipart with the whole listing · **upload each photo first, then create listing with `photoIds`** | Per-photo upload: progress per photo, retry one photo, form stays responsive |
| Client downscale | none · **`Microsoft.Maui.Graphics` `IImage.Downsize` to 2560 px (standard photos only)** | Saves upload time on 4G; panoramas uploaded as-is |
| 360° viewer | Native SDKs · **Pannellum (MIT, JS) bundled in `Resources/Raw`, hosted in `HybridWebView`** | Works offline, gyro + drag, no new NuGet |

## Decision
- `POST /api/landlord/photos` (multipart, one file) → validate magic bytes + size + panorama ratio → strip EXIF → write `original`, `medium` (1280 px), `thumb` (400 px) JPEG → return `PhotoUploadDto { id, thumbUrl, mediumUrl, kind }`. Unattached photos deleted after 24 h by a background job.
- Files served by the API at `/media/{path}` with `Cache-Control: public, max-age=31536000, immutable` (paths contain the photo id → never change).
- DTOs return absolute URLs for `thumb`/`medium`/`original`; the client shows `thumb` in lists, `thumb → medium` in the gallery, `original` only for panoramas.
- `Pages/Controls/PanoramaViewer` wraps `HybridWebView` + bundled Pannellum.

## Consequences
- Positive: free; fast lists (≤ 60 KB thumbs); progressive gallery; storage swappable.
- Negative: local disk ties media to one API host (acceptable, ADR-013); backup needed with the DB.

## Compliance
Upload tests with real JPEG/PNG headers and a fake extension (GUARDRAILS 1.5.5); size limit tests; EXIF-stripped assertion.

## Amendment - 2026-11-16 (T08.2 MVP waiver)
- **Decision:** T08.2 stores the EXIF-stripped original once and serves the same file as `mediumUrl` and `thumbUrl`. The 400 px `thumb` and 1280 px `medium` renditions above are deferred to a follow-up task (to be confirmed at the next report meeting) because the task owner approved a zero-NuGet upload pipeline for this increment.
- **Unchanged:** EXIF/GPS stripping, magic-byte validation and the 10 MB limit (BR-MED-02/04) still apply.
- **Consequence:** lists and galleries may download originals (up to 10 MB each) until the follow-up lands. `IPhotoStoragePort`/`IImageProcessorPort` stay in place, so a resizer can be added without changing the API contract.

## Amendment - 2026-12-01 (T03.1 photo pipeline hardening)
- **Decision:** the upload pipeline uses a zero-NuGet, fail-closed structure validator and metadata stripper (`ImageStructureValidator` + `ByteLevelImageProcessorAdapter`). It parses the whole JPEG marker chain (incl. entropy-coded scans) or the PNG chunk chain with CRC-32, strips private metadata by the explicit preserve/drop policy in BR-MED-04, re-validates the output, and rejects malformed, truncated or unsupported input with `415 UNSUPPORTED_MEDIA_TYPE` instead of storing the original bytes. Pixel caps (16,384 px per side, 80,000,000 total) are enforced; a violation returns `400 VALIDATION_FAILED`.
- **Orphan reconciliation:** an hourly `MediaReconciliationService` (config gate `Media:Reconciliation:Enabled`) deletes unreferenced `rooms/...` files older than a 1 h grace period and logs referenced keys whose file is missing, without deleting rows. No schema migration; `RoomPhotos` is unchanged.
- **Public media unchanged:** `/media` URLs stay public with unguessable GUID keys; this is not authorization.
- **Unchanged:** routes, DTOs, OpenAPI, ERD and the 2026-11-16 MVP waiver (one stripped original served as `thumb`/`medium`). T03.3 renditions remain deferred.
- **Limitation:** byte-level APP1 removal loses EXIF Orientation, so images may appear rotated until T03.3 or client normalization. Structural validation proves the container and marker/chunk chain, not that JPEG entropy data decodes to pixels or that PNG IDAT reconstructs exact pixels; the T03.3 decoder/re-encode closes this residual risk.

## Amendment - 2026-12-03 (T03.3 renditions implemented)
- **Decision:** T03.3 implements the deferred renditions. The 2026-11-16 waiver and the 2026-12-01 note that "T03.3 renditions remain deferred" are superseded for new uploads. Each upload writes three distinct keys `rooms/yyyy/MM/{photoId}/original{ext}`, `medium.jpg`, `thumb.jpg` and one `RoomPhotos` row; `ContentType`/`Width`/`Height`/`SizeBytes` describe the original. `IImageProcessorPort` stays an internal Infrastructure-facing contract - routes, DTOs, OpenAPI and the ERD schema are unchanged - but its method shape and result types changed: `ProcessAndStripExifAsync(Stream, string, CancellationToken)` became `ProcessAsync(ReadOnlyMemory<byte>, CancellationToken)`, and the new `ProcessedPhotoVariant`/`ProcessedPhotoSet` records return the three-variant set.
- **Adapter:** `SkiaImageProcessorAdapter` uses SkiaSharp 3.119.4 (`NativeAssets.Linux.NoDependencies` 3.119.4 on the API host). Every upload is decoded for real with `SKCodec`; container-valid but undecodable images fail closed with `415 UNSUPPORTED_MEDIA_TYPE` before anything is stored. EXIF Orientation is read before stripping: `TopLeft` (1) keeps the byte-level lossless strip (`.jpg`/`.png`, dimensions unchanged); 2..8 rotate/flip the pixels and re-encode the original upright in the same format, still ≤ 10 MiB.
- **Renditions:** `medium` = JPEG, long edge ≤ 1280 px, ≤ 300,000 bytes; `thumb` = JPEG, long edge ≤ 400 px, ≤ 60,000 bytes (NFR-03). Aspect ratio preserved, no upscaling; PNG alpha is flattened onto white `#FFFFFF`; adaptive JPEG quality with bounded downscale steps; if the byte budget cannot be met the upload fails closed with `400 VALIDATION_FAILED` (no silent success).
- **Rollback, concurrency & compatibility:** multi-save rollback deletes the already-written keys; `MaxConcurrentImageProcessing` (`Media` settings, default 4) bounds concurrent image processing. Existing photos keep working - legacy rows whose three path columns share one key still read and delete (dedupe) - and there is no backfill.
- **Known limitation:** SkiaSharp 3.119.4 does not read PNG `eXIf` orientation, so orientation normalization covers JPEG inputs (2..8) only; the `eXIf` chunk is still stripped from stored PNG originals by the byte-level policy of BR-MED-04.
