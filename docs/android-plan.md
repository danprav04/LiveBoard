# LiveBoard Android — Implementation Plan (v1.0.0)

> Status: **Agreed design spec (no app code written yet)**
> Tracked in: GitHub Issue [#1](https://github.com/danprav04/LiveBoard/issues/1)
> Repo location: `android/` inside `danprav04/LiveBoard`
> Windows parity baseline: LiveBoard Desktop `v1.5.0`

## 1. Agreed Decisions Summary

| Area | Decision |
| --- | --- |
| **Package ID (`applicationId`)** | `me.danprav.liveboard` |
| **Repository layout** | Monorepo: `android/` directory alongside Windows `src/` & `tests/` |
| **Tech stack** | Native Android — **Kotlin + Jetpack Compose** (Material 3 base, custom LiveBoard palette) |
| **SDK targets** | `minSdk 26` (Android 8.0+), `compileSdk 36`, `targetSdk 36` |
| **Target form factors** | Adaptive layout for **tablets/foldables** (landscape-first whiteboard) and **phones** (portrait & landscape) |
| **Phase 1 image source** | Local device folders via **Android Storage Access Framework (SAF)** with `takePersistableUriPermission` |
| **Phase 2 image source (TODO)** | Direct **Google Drive API** behind a shared source abstraction (no dead Drive UI controls in v1.0) |
| **SAF watching** | `DocumentsContract` `ContentResolver` queries + `ContentObserver` wake-up (~2s active / ~4s default folder, adaptive backoff for large trees) |
| **Feature scope (v1.0)** | Full parity with Windows v1.5.0 (minus Windows-only Always-on-Top / WIC notes) |
| **UI language & Bidi** | English UI with `BidiText`-equivalent RTL/LTR path & filename formatting (mirroring Windows v1.4.1) |
| **Theme & branding** | Exact LiveBoard dark/light palette (`#0E0F12` / `#F8F9FA`, Indigo accent, Emerald live dot) + **Follow System** option; icon generated from `src/LiveBoard/Assets/icon-256.png` |
| **Touch gestures** | Horizontal swipe pager at 1× fit (locked while zoomed so drag pans), pinch-to-zoom `1×–12×`, double-tap toggle `1× ↔ 2.5×`, single-tap toggles HUD, auto-hide (~3s) |
| **Unwatched folder alerts** | In-app banner matching Windows v1.5.0 (**Jump** / **Dismiss**), no system notifications in v1.0 |
| **Display behavior** | **Keep Screen Awake** ON by default while viewing a board; edge-to-edge **immersive fullscreen** toggle |
| **External input** | Handle `ACTION_VIEW` / `ACTION_SEND` (single image or folder URI) + tablet hardware keyboard shortcuts (`Left`/`Right`/`Home`/`End`/`0`/`A`/`L`/`S`/`T`/`F`/`B`/`H`) |
| **Versioning & CI** | Independent tags (`android-v1.0.0`); GitHub Actions workflow to unit-test, lint, build, and publish signed APKs from secrets (debug fallback) |
| **Distribution & ExtManager** | Sideloaded APK via GitHub Releases **and** ExtManager (`tools.danprav.me`) `android_app` catalog tracking (`liveboard-android`) |

---

## 2. Architecture & Source Abstraction

Even though Google Drive API is deferred to Phase 2, Phase 1 introduces clean source interfaces so ViewModels and Compose UI never depend directly on `ContentResolver`, `DocumentsContract`, or Android `Uri` internals.

```mermaid
flowchart TD
    UI["Compose UI (Adaptive: Tablet / Phone)"] --> VM["MainViewModel (StateFlow)"]
    VM --> Watcher["BoardWatcher (active + default root)"]
    VM --> Browser["FolderBrowserUseCase"]
    VM --> Settings["SettingsRepository (DataStore)"]
    VM --> Loader["ImageLoader + ThumbnailCache (Coil 3)"]
    Watcher --> Source["BoardSource Interface"]
    Browser --> Source
    Loader --> Source
    Source --> SAF["SafBoardSource (Phase 1: v1.0)"]
    Source -.-> Drive["GoogleDriveBoardSource (Phase 2: TODO)"]
```

### Core Interfaces & Models (`android/app/src/main/java/me/danprav/liveboard/core/`)

- **`BoardLocation`** — sealed identifier representing a folder or image (`SafTree(treeUri, documentId)`, future `DriveFolder(accountId, folderId)`).
- **`ImageEntry`** — mirrors [`ImageItem.cs`](../src/LiveBoard/Models/ImageItem.cs): `id`, `uri`, `fileName`, `relativePath`, `fileSize`, `lastModifiedEpochMs`, `hasSameStamp(other)`.
- **`FolderEntry`** — mirrors [`FolderEntry.cs`](../src/LiveBoard/Models/FolderEntry.cs): `id`, `uri`, `name`, `directImageCount`, `totalImageCount`, `subfolderCount`, `lastActivityEpochMs`, `previewImage`, `badgeText`.
- **`BoardSource`** — `listDirectChildren(folder)`, `scanImages(folder, recursive)`, `openInputStream(image)`, `observeChanges(folder): Flow<Unit>`, `exists(location)`.
- **`FolderSnapshot`** — `kind` (`INITIAL` / `UPDATE`), `rootFolder`, `items`, `added`, `modified`, `deletedIds`, `renamedIds`.
- **`ImageZoomState`** — mirrors normalized center-point zoom capture/restore (`scale`, `centerX`, `centerY`, `minZoomedScale = 1.02f`) keyed per image ID.
- **`FolderChangeNotification`** — mirrors unwatched folder notification (`folderId`, `folderUri`, `imageId`, `folderDisplayName`, `relativeFolderPath`, `fileName`, `headline`, `changeCount`).

### Proposed Directory Structure (`android/`)

```text
android/
  build.gradle.kts
  settings.gradle.kts
  gradle.properties
  gradle/libs.versions.toml
  app/
    build.gradle.kts
    src/main/
      AndroidManifest.xml
      res/mipmap-*/ & drawable/     # Generated from src/LiveBoard/Assets/icon-256.png
      java/me/danprav/liveboard/
        LiveBoardApp.kt
        MainActivity.kt             # Edge-to-edge, Intent handling, hardware keys, FLAG_KEEP_SCREEN_ON
        core/
          model/                    # Enums, ImageEntry, FolderEntry, AppSettings, ImageZoomState, Snapshot
          filter/FileFilter.kt      # Supported extensions (.jpg/.jpeg/.png/.webp), temp/dot/0-byte filtering
          sort/NaturalComparator.kt # Case-insensitive natural numeric sort (StrCmpLogicalW parity)
          text/BidiText.kt          # Direct port of BidiText.cs (LRM/RLM marks, RTL brackets, extension tail)
          source/
            BoardSource.kt
            SafBoardSource.kt       # DocumentsContract query + ContentObserver + retry-on-partial-read
          watch/
            BoardWatcher.kt         # Coalesced snapshot diffing, adaptive polling backoff
          browser/
            FolderBrowser.kt        # Subfolder inspection, bounded nested probe (max 250 files)
          settings/
            SettingsRepository.kt   # Jetpack DataStore Preferences
          image/
            BoardImageLoader.kt     # Coil 3 + custom Fetcher (non-locking stream, EXIF, retry backoff ~3s)
        ui/
          theme/
            LiveBoardTheme.kt       # Exact DarkTheme / LightTheme hex tokens + System follow mode
          state/
            MainViewModel.kt        # StateFlow mirroring MainViewModel.cs logic
          components/
            FloatingHudBar.kt
            UnwatchedFolderBanner.kt
            NewImagePill.kt
            ToastPill.kt
            FilmstripBar.kt
            EdgeNavButtons.kt
          screens/
            BoardViewerScreen.kt    # HorizontalPager + zoom/pan canvas + cross-fade (~120ms) + empty/welcome states
            FolderBrowserScreen.kt  # Searchable adaptive card grid (Recent / Name sort, preview thumbs, counts)
            SettingsSheet.kt        # Default folder picker, startup browser, watch subfolders, theme, sort, keep awake
    src/test/java/me/danprav/liveboard/
      FileFilterTest.kt
      NaturalComparatorTest.kt
      BidiTextTest.kt
      ImageZoomStateTest.kt
      BoardWatcherTest.kt
      FolderBrowserTest.kt
      MainViewModelTest.kt
```

---

## 3. Windows v1.5.0 Feature Parity Matrix

| Windows v1.5.0 Feature | Android v1.0.0 Behavior |
| --- | --- |
| Supported formats (`.jpg`, `.jpeg`, `.png`, `.webp`) | Built-in Android `BitmapFactory` / `ImageDecoder` (API 28+) + Coil 3 EXIF auto-orientation; graceful error card on corrupt/unsupported files |
| Temp, dotfile & zero-byte filtering | Direct port of [`FileFilter.cs`](../src/LiveBoard/Services/FileFilter.cs): ignores dotfiles/dot-folders, `.tmp`, `.part`, `.crdownload`, `<= 0` bytes |
| Non-locking read & partial-write retry | Reads full stream via `ContentResolver.openInputStream` and closes immediately; retries decode/read with short backoff up to ~3s while sync apps write |
| Natural sorting (`StrCmpLogicalW`) | Pure Kotlin `NaturalComparator` (numeric chunk comparison, case-insensitive) + **Date Modified** toggle |
| Hybrid watching | `ContentObserver` wake-up + foreground polling (`2000ms` active, `4000ms` default root); adaptive backoff `max(interval, 3 * lastScanMs)` on huge SAF trees; pauses on `ON_STOP`, immediately reconciles on `ON_START` |
| Auto-Follow & transitions | On by default; `~120ms` cross-fade to newest image + brief toast (`New image • 5 / 5`); when OFF, holds slide and shows clickable **New image added → Jump to latest** pill |
| Graceful deletions & empty state | Neighbor fallback on deleted active slide; calm *Watching folder — waiting for images...* empty state that auto-displays next arrival |
| Zoom & pan memory | Pinch `1×–12×`, drag pan when zoomed, double-tap `1× ↔ 2.5×` toggle, normalized `ImageZoomState` remembered per image across slide switches |
| Floating HUD & edge arrows | Single-tap toggles visibility; auto-hides after ~3s idle; compact bottom/top bars on phone width vs floating translucent pill + edge arrows on tablet width |
| Virtualized filmstrip | Toggleable `LazyRow` bottom strip with async Coil thumbnails and active-slide indicator |
| Dark & light themes | Exact colors from [`DarkTheme.xaml`](../src/LiveBoard/Themes/DarkTheme.xaml) (`#0E0F12`, `#5E6AD2`, `#10B981`) and [`LightTheme.xaml`](../src/LiveBoard/Themes/LightTheme.xaml) (`#F8F9FA`, `#4F46E5`, `#059669`), plus **System** mode option |
| In-app folder / lesson browser | Searchable adaptive grid (`LazyVerticalGrid`, `GridCells.Adaptive(200.dp)` on tablets / 1–2 cols on phones), preview thumbnail, board/subfolder counts, **Recent / Name** sort, bounded nested probe (250 files) |
| Default folder & Home shortcut | Persisted SAF tree URI; **Home** button jumps to default folder from HUD, Settings, Browser header, Welcome, and Empty states |
| Unwatched subfolder notifications | Watches default folder tree when active folder is a strict descendant/sibling; shows **Jump** / **Dismiss** banner when images change in another subfolder; auto-dismisses if user opens/includes that folder |
| RTL/LTR path & filename display | Direct port of [`BidiText.cs`](../src/LiveBoard/Services/BidiText.cs) (Unicode LRM `\u200E` / RLM `\u200F`, Hebrew/Arabic strong-direction detection, paired brackets, LTR file extensions) |
| Settings persistence | DataStore Preferences: `defaultFolderUri`, `openPickerOnLaunch` (`true`), `lastWatchedFolderUri`, `sortMode` (`NAME`), `themeMode` (`DARK`), `watchSubfolders` (`false`), `keepScreenAwake` (`true`) |
| Always on Top (Windows) | Replaced with **Keep Screen Awake** (`FLAG_KEEP_SCREEN_ON`, on by default while viewing a board) + **Immersive Fullscreen** toggle (hides status/navigation bars) |
| Drag & drop / CLI path | Replaced with `ACTION_VIEW` & `ACTION_SEND` Intents (single external image read-only view or folder URI) |
| Keyboard shortcuts | Hardware keyboard handler: `Left`/`Right`/`PageUp`/`PageDown`, `Home`/`End`, `0`, `+`/`-`, `A`, `L`, `S`, `T`, `F`, `B`, `H`, `O` |

---

## 4. Adaptive UI & Gesture Details

- **Compact width (phones, `< 600dp`)**: Clean top bar (folder name, Home, Browser, Settings) and compact bottom bar (counter, Auto-Follow dot, Sort, Filmstrip, Theme); swipe left/right navigates slides at `1×`; double-tap zooms `1× ↔ 2.5×`; folder browser uses 1–2 columns depending on orientation.
- **Medium/Expanded width (foldables/tablets, `>= 600dp`)**: Floating translucent pill HUD bar + edge Prev/Next buttons + wider filmstrip thumbnails + multi-column folder browser card grid (`2–4+` columns), mirroring the desktop whiteboard aesthetic.
- **Pager + zoom coordination**: `HorizontalPager(userScrollEnabled = !isCurrentSlideZoomed)` prevents accidental page flips while panning zoomed images; zooming back to `<= 1.02×` re-enables horizontal swipe seamlessly.

---

## 5. Phase 2 — Google Drive API (TODO Design Record)

Deferred out of v1.0 (no UI buttons in v1.0, only `BoardSource` architecture reserved):

- **Auth**: Read-only scope (`https://www.googleapis.com/auth/drive.readonly`) via Google Identity / `AuthorizationClient` with an Android OAuth Client ID stored locally / in CI secrets (never committed).
- **Watching**: Foreground adaptive polling via Drive **Changes API** (`changes.list` using stored `startPageToken`, default `5s`, configurable `3–30s`, pauses in background, plus manual pull-to-refresh). A single lightweight changes call detects updates across both the active folder and unwatched subfolders under Default Folder.
- **Caching**: Bounded **300 MB LRU disk cache** for downloaded full images + Drive `thumbnailLink` for folder cards/filmstrip + adjacent-slide prefetch.
- **Source picker**: Add `DriveBoardSource` alongside `SafBoardSource` once implemented, allowing users to set a Drive folder or local SAF folder as Default Folder.

---

## 6. Build, CI, Signing & ExtManager Integration

### Versioning & Release Tags
- **Independent tag scheme**: `android-v<semver>` (e.g., `android-v1.0.0`), separate from Windows `v1.x.y` tags so releases never collide.
- **Release asset naming**: `LiveBoard-<VERSION>-universal-release.apk` + `SHA256SUMS.txt` (matches ExtManager's `admin-github.ts` scoring heuristic: prefers `universal` `+15` and `release` `+10`, avoids `debug`/`unsigned`).

### GitHub Actions Workflow (`.github/workflows/android.yml`)
- Trigger on PR/push touching `android/**` (runs `./gradlew testDebugUnitTest lintDebug assembleDebug`).
- Trigger on tag `android-v*` (builds release APK, signs if `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD` secrets exist — otherwise falls back cleanly to unsigned/debug artifact clearly noted, generates `SHA256SUMS.txt`, and publishes a GitHub Release).
- Compute `versionCode` monotonically (e.g., `major * 10000 + minor * 100 + patch`).

### ExtManager Catalog Integration (`tools.danprav.me`)
Verified against `danprav04/ext-manager` (`backend/migrations/0004_android_apps.sql`, `shared/src/types.ts`, `backend/src/routes/admin-github.ts`):
- ExtManager already supports `android_app` via `catalog_items` + `android_app_meta` (keeping `item_artifacts` empty).
- Register a separate catalog item alongside Windows `liveboard`:
  - `id`: `liveboard-android`
  - `type`: `android_app`
  - `name`: `LiveBoard Android`
  - `version`: `<VERSION>` (e.g., `1.0.0`)
  - `package_name`: `me.danprav.liveboard`
  - `apk_url`: `https://github.com/danprav04/LiveBoard/releases/download/android-v<VERSION>/LiveBoard-<VERSION>-universal-release.apk`
  - `apk_sha256`: lowercase 64-char hex from `SHA256SUMS.txt`
  - `apk_size_bytes`: exact byte size
  - `apk_filename`: `LiveBoard-<VERSION>-universal-release.apk`
  - `play_store_url`: `NULL`
  - `min_android_version`: `8.0`
  - `icon_url`: `https://raw.githubusercontent.com/danprav04/LiveBoard/main/src/LiveBoard/Assets/icon-256.png`
  - `homepage_url`: `https://github.com/danprav04/LiveBoard`
- **Importer caveat**: ExtManager's `admin-github.ts` currently strips only a leading `v` from `tag_name` (`/^v/i`), so `android-v1.0.0` falls back to `0.0.0` in the manual UI importer unless entered manually or imported via D1 SQL (update `.agents/skills/update-extmanager/SKILL.md` with an Android release section during implementation).

---

## 7. Implementation Milestones & Verification

1. **Scaffold & Core Logic**: Gradle project (`android/`), `FileFilter`, `NaturalComparator`, `BidiText`, `ImageZoomState`, `FolderSnapshot`, and JUnit tests mirroring `LiveBoardTests.cs`.
2. **SAF Source, Watcher & Browser**: `SafBoardSource` (`DocumentsContract` + `ContentObserver`), `BoardWatcher` (coalescing + adaptive backoff), `FolderBrowser`, `SettingsRepository` (DataStore), and unit tests with fake `BoardSource`.
3. **Image Pipeline & Theme**: Coil 3 custom fetcher with non-locking reads & ~3s retry backoff, launcher icon generation from `icon-256.png`, exact dark/light/system Compose theme tokens.
4. **MainViewModel & Screens**: `BoardViewerScreen` (pager, pinch/pan/double-tap zoom, cross-fade, HUD, filmstrip, empty/welcome, external image view), `FolderBrowserScreen`, `SettingsSheet`, `UnwatchedFolderBanner`, hardware keyboard shortcuts, `FLAG_KEEP_SCREEN_ON`, immersive fullscreen.
5. **CI, Release & ExtManager**: `.github/workflows/android.yml`, update `.agents/skills/update-extmanager/SKILL.md`, tag `android-v1.0.0`, register `liveboard-android` in `ext-manager-db`.

### Verification Plan
- **Automated (in VM / CI)**: `./gradlew testDebugUnitTest lintDebug assembleDebug` (SDK 36, JDK 21).
- **Manual on physical device/emulator**: SAF folder permission persistence across app restart, live image add/overwrite/delete via USB or FolderSync/Syncthing, partial-write tolerance, Hebrew/RTL filenames & nested paths with brackets, tablet landscape vs phone portrait layout, zoom/pan persistence + pager locking, unwatched folder Jump/Dismiss banner, external `ACTION_VIEW`/`ACTION_SEND` Intent, hardware keyboard shortcuts, APK install & SHA-256 verification against ExtManager catalog entry.
