# T08.9 — Listing editor Location step: emulator evidence

Device: Android emulator Pixel 7 API 36 (`pixel_7_-_api_36_0`), debug build of `feature/group2-US08-T08.9-listing-location-pickers` (commit with the review fixes), backend `RoomToRentRadar.Api` on `http://localhost:5000` (emulator reaches it via `http://10.0.2.2:5000`), signed in as `seed-landlord@roomtorentaradar.local` (verified landlord).

Screenshots are JPEG copies of `adb exec-out screencap -p`; the video is `adb shell screenrecord` (540x1200).

## Location step and AddressPickerSheet (EN/VI, Light/Dark)

| File | Screen / state |
|---|---|
| `step-location-vi-light.jpg` | Location step, vi-VN, Light: Province auto-selected (single supported province), Ward/Hamlet pickers + map |
| `picker-ward-vi-light.jpg` | AddressPickerSheet — Ward list, vi-VN, Light |
| `picker-search-vi-light.jpg` | AddressPickerSheet — search `quyet` matches `Phường Quyết Thắng` without diacritics |
| `picker-hamlet-vi-light.jpg` | AddressPickerSheet — Hamlet/Street list with `Thôn` / `Đường` badges |
| `step-location-vi-dark.jpg` | Location step, vi-VN, Dark (sheet surface check in next rows) |
| `picker-province-vi-dark.jpg` | AddressPickerSheet — Province, vi-VN, Dark (`SurfaceElevated`, selected check on `Tỉnh Thái Nguyên`) |
| `step-location-en-light.jpg` | Location step, en-US, Light |
| `picker-select-ward-en-light.jpg` | AddressPickerSheet — search `quyet`, en-US, Light, saved ward checked |
| `step-location-en-dark.jpg` | Location step, en-US, Dark |
| `picker-province-en-dark.jpg` | AddressPickerSheet — Province, en-US, Dark |

## Draft restore retry (Medium #1) and single error line (Low #1)

| File | Screen / state |
|---|---|
| `offline-draft-before-retry-vi-light.jpg` | Draft with Province/Ward/Hamlet ids restored while the API is stopped: ids kept, Ward/Hamlet pickers locked until a list loads |
| `picker-error-vi-light.jpg` | Province picker offline: one error line + `Thử lại` |
| `picker-retry-reconciled-vi-light.jpg` | API back, Retry succeeded: `Tỉnh Thái Nguyên` is checked again (reconciled from the restored form) |
| `step-location-after-retry-vi-light.jpg` | After Retry: Ward/Hamlet values kept and both pickers enabled |
| `picker-hamlet-selected-vi-light.jpg` | Hamlet picker reopened: restored `Đường Z115` is checked and `Xóa` is available |

## Android map gestures (MapTouchGuard / RoomMap PinPicker)

| File | Content |
|---|---|
| `pr335-map-gestures.mp4` | Vertical and horizontal drags that start on the map pan the map while the form stays still; tap places the pin, drag moves the "Drag to your house" pin; a swipe on the form outside the map scrolls the page; pin confirm |
| `map-pan-no-form-scroll-en-light.jpg` | Frame after a vertical drag starting on the map: `Address line` stays at the same y coordinate (`uiautomator` before/after: `[42,1034][1038,1078]`) while the map moved |
| `map-pin-confirmed.jpg` | After placing, dragging and confirming the pin: `Pin confirmed`, distance `700 m to ICTU`, tile credit visible |
