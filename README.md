# LiveBoard

A lightweight, native Windows desktop application (**C# / WPF on .NET 8**) that watches a local folder of images (`.jpg`, `.jpeg`, `.png`, `.webp`) and displays them like a clean, distraction-free whiteboard.

Designed to publish as a portable single-file `.exe` with zero external webviews or heavy dependencies.

## Features

- **Bulletproof hybrid folder watching**: Pairs `FileSystemWatcher` (`Created`, `Renamed`, `Deleted`, `Changed`, error recovery) with a 1.5-second background reconciliation scan so virtual/cloud-synced folders (Google Drive for Desktop, OneDrive) never miss updates.
- **Zero file locking**: Reads every image and thumbnail via `FileShare.ReadWrite | FileShare.Delete` into memory (`BitmapCacheOption.OnLoad` + `Freeze()`), immediately closing the file handle so external tools can overwrite, rename, or delete files freely.
- **Safe load & temp filtering**: Ignores dotfiles, dot-folders, hidden/system files, `.tmp`, `.part`, `.crdownload`, and zero-byte files; checks structural completeness and retries with short backoff (up to ~3s) while a file is still being written.
- **Windows natural sorting**: Uses Win32 `StrCmpLogicalW` (`shlwapi.dll`) so `2.jpg` comes before `10.jpg` and numbered boards match File Explorer. Toggle to **Date Modified** anytime.
- **EXIF-aware decoding**: Automatically applies JPEG EXIF orientation and falls back cleanly on unusual color profiles.
- **Instant Auto-Jump (on by default)**: Smoothly cross-fades (~120ms) to newly arrived images with a brief toast (`New image • 5 / 5`). Toggle Auto-Follow off (`A`) to hold your place and show a clickable **New image added → Jump to latest** pill.
- **Graceful deletions & empty state**: Stepping off a deleted image moves cleanly to its neighbor; emptying a folder transitions to a calm *Watching folder — waiting for images...* state and auto-displays the next image that arrives.
- **Smooth zoom & pan (remembered per image)**: Fit-to-window by default (`BitmapScalingMode.HighQuality`), cursor-centered mouse wheel zoom (`1×–12×`), click-and-drag pan, double-click or `0` to reset, and remembers each image's zoom and pan position when you switch away and come back.
- **Auto-hiding floating HUD & filmstrip**: Hides all chrome after ~1.5s of idle time. Move the mouse to reveal a sleek translucent pill bar and edge Prev/Next arrows. Toggle a virtualized, async-loaded bottom thumbnail strip with `T`.
- **Dark & light whiteboard themes**: Matte dark canvas (`#0E0F12`) with dark Windows title bar (`DwmSetWindowAttribute`), or clean light whiteboard (`#F8F9FA`) via `L`.
- **In-app lesson / folder browser (`B`)**: Point **Default Folder** at a global directory (e.g. `Gemini Whiteboards`) and LiveBoard opens right into a live, searchable card grid of all lesson subfolders—complete with preview thumbnails, board counts, timestamps, and **Recent / Name** sorting. Switch lessons in one click without ever opening a Windows dialog or getting stuck on an empty parent folder.
- **Home shortcut to default folder**: Jump directly to your configured default folder from the floating HUD bar, Settings, Folder Browser header, welcome screen, or empty folder state via the **Home** button (`H` or `Alt+Home`).
- **Settings & default folder**: Open Settings via the gear icon (`Ctrl+,`) to configure a **Default Folder**, jump straight to it, and toggle **Show folder browser on launch** (enabled by default).
- **Persistent settings**: Saves default folder, startup picker preference, last watched folder, sort mode, theme, Always-on-Top state, Watch Subfolders toggle, and validated window bounds in `%LocalAppData%\LiveBoard\settings.json`.

## Keyboard & Mouse Shortcuts

| Input | Action |
| --- | --- |
| `Left` / `PageUp` / `XButton1` | Previous image |
| `Right` / `PageDown` / `XButton2` | Next image |
| `Home` / `End` | First / last image |
| `A` | Toggle Auto-Follow |
| `L` | Toggle Dark / Light theme |
| `S` | Toggle sort mode (Name / Date Modified) |
| `P` | Toggle Always on Top |
| `T` | Toggle bottom filmstrip |
| `F` / `F11` (`Esc` to exit) | Toggle fullscreen |
| `B` | Browse folders / switch lesson (in-app directory) |
| `H` / `Alt+Home` | Go to default folder (Home) |
| `O` / `Ctrl+O` | Open folder dialog |
| `Ctrl+,` | Open Settings (default folder & startup browser) |
| Mouse wheel / `+` / `-` | Zoom toward cursor (or horizontal scroll over filmstrip) |
| Click & drag (when zoomed) | Pan image |
| Double-click / `0` | Reset zoom |

## Opening a Folder

1. Click **Open Folder** on launch (or press `O` / `Ctrl+O`).
2. Drag and drop a folder (or a supported image file) anywhere onto the window.
3. Pass a folder path on the command line:

```powershell
.\LiveBoard.exe "C:\path\to\boards"
```

## Build, Test & Publish

> Requires the **.NET 8 SDK** on Windows.

```powershell
dotnet build LiveBoard.sln -c Release
dotnet test LiveBoard.sln -c Release
```

Publish as a portable, self-contained single-file Windows executable:

```powershell
dotnet publish src\LiveBoard\LiveBoard.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Build the **Windows installer** (per-user Inno Setup 6 installer that adds **LiveBoard** to the Start Menu, plus optional Desktop shortcut and Add/Remove Programs uninstaller):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build_installer.ps1
```

Outputs `LiveBoard-Setup-<version>-win-x64.exe`, `LiveBoard.exe`, and `SHA256SUMS.txt` into `artifacts\release\`.

> **Updating ExtManager:** See the project-level agent skill at [.agents/skills/update-extmanager/SKILL.md](.agents/skills/update-extmanager/SKILL.md).

## Project Structure

```text
src/LiveBoard/
  Assets/          Multi-resolution LiveBoard.ico
  Converters/      WPF value converters
  Models/          AppSettings, ImageItem, enums
  Services/        NativeMethods, FileFilter, SettingsService,
                   ImageLoaderService, ThumbnailCache, FolderWatcherService
  Themes/          DarkTheme, LightTheme, Controls
  ViewModels/      ObservableObject, RelayCommand, ThumbnailItemViewModel, MainViewModel
  App.xaml(.cs)    Startup, CLI args, dynamic theme switching
  MainWindow.*     Full-bleed canvas, cross-fade, zoom/pan, HUD, filmstrip, drag-and-drop

tests/LiveBoard.Tests/
  LiveBoardTests.cs   Unit & integration tests (sorting, filtering, non-locking load,
                      partial-write retry, live watching, LRU cache, settings, ViewModel flows)
```

> **Note on `.webp`:** WebP decoding uses the native Windows Imaging Component (WIC) codec, which is built into Windows 11 and available on Windows 10 via Microsoft's **WebP Image Extension**. If missing, LiveBoard handles it gracefully without crashing.

## TODO

- [ ] Build an Android version of LiveBoard — see [docs/android-plan.md](docs/android-plan.md) (#1)
- [ ] Add direct Google Drive API source for Android (Phase 2: `drive.readonly`, Changes API polling, 300 MB LRU cache)
