# Image fixtures (US03 / T03.1)

Small real images used by the photo upload and metadata-stripping tests. The two base files are
committed binaries; every adversarial variant is generated deterministically in
`ImageFixtures.cs` so the repository does not store one file per edge case.

## `base-photo.jpg`

- **Content:** real interior photo, progressive JPEG (SOF2), **400 x 267 px**, 9,913 bytes.
- **Provenance:** copied from `RoomToRentRadar.Api/SeedMedia/rooms/boarding-02-thumb.jpg`, which is
  the 400 px Pexels seed rendition of
  https://www.pexels.com/photo/minimalist-modern-bedroom-with-white-decor-39338470/
  (source list: `RoomToRentRadar.Api/SeedMedia/CREDITS.md`).
- **License:** Pexels License — free to use, attribution not required
  (https://www.pexels.com/license/). It does not show a real listing.
- **SHA-256:** `17691594EFBF2C6158677BB48B6A111545B6281CE7492A8956F22AA70E008B6E`

## `base-photo.png`

- **Content:** self-generated **2 x 2 px**, 8-bit RGB (colour type 2), 77 bytes, real zlib IDAT
  and correct chunk CRC-32 values.
- **Provenance:** generated with a short Python standard-library script (`zlib` + `struct`);
  pixel data is a fixed red/green/blue/yellow 2x2 block. No third-party content.
- **License:** generated for this repository; no external rights apply.
- **SHA-256:** `A703BD0AD5455766EA9FE00989929AADC48FFE5BC9AFF665D7F66D6A3178DB89`

## Generated variants

`ImageFixtures.cs` builds these in memory from the base files:

- JPEG: `Jpeg(width, height)`, `JpegWithExif`, `JpegWithXmp`, `JpegWithIptc`,
  `JpegWithComment`, `JpegWithIcc`, `JpegWithApp0`, `JpegWithApp14`,
  `JpegWithTrailingBytes`, `JpegTruncated`, `JpegWithBadSegmentLength`,
  `JpegWithMultipleScans`.
- PNG: `Png(width, height)`, `PngWithExif`, `PngWithText` (tEXt/zTXt/iTXt), `PngWithTime`,
  `PngWithIcc`, `PngWithoutIend`, `PngWithoutIdat`, `PngWithBadCrc`, `PngWithTrailingBytes`,
  `PngUnknownCritical` (`CgBI`).

Variants keep correct segment lengths and CRCs unless their name states they are broken
(`JpegTruncated`, `JpegWithBadSegmentLength`, `PngWithoutIend`, `PngWithoutIdat`,
`PngWithBadCrc`). `ImageFixturesTests` proves the base magic bytes, the patched SOF/IHDR
dimensions, the metadata markers and the broken variants.
