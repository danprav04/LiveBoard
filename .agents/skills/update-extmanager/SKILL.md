---
name: update-extmanager
description: >-
  Use this skill whenever the user asks to release a new version of LiveBoard,
  publish the installer or portable executable to GitHub Releases, or update
  LiveBoard in the ExtManager catalog (tools.danprav.me / ext-manager-db).
---

# Updating LiveBoard in ExtManager

LiveBoard is registered as a `utility_app` in the self-hosted **ExtManager** catalog (`https://tools.danprav.me`). Follow this runbook to cut a release and update the live catalog cleanly.

## Fixed Identifiers & Locations

| Key | Value |
| --- | --- |
| LiveBoard GitHub Repo | `danprav04/LiveBoard` |
| ExtManager Portal | `https://tools.danprav.me` |
| ExtManager Local Repo | Sibling `..\ext-manager` (typically `C:\Users\Daniel\Documents\GitHub\ext-manager`) |
| Cloudflare D1 Database | `ext-manager-db` (`fb209857-1d82-461d-9159-df9fac5078d3`) |
| Catalog Item ID | `liveboard` (`type = 'utility_app'`) |
| Platform / Strategy | `win-x64` / `installer` (`installer_kind = 'exe'`) |
| Installer Filename | `LiveBoard-Setup-<VERSION>-win-x64.exe` |
| Icon URL | `https://raw.githubusercontent.com/danprav04/LiveBoard/main/src/LiveBoard/Assets/icon-256.png` |
| Homepage URL | `https://github.com/danprav04/LiveBoard` |
| Admin Audit Actor | `daniprav@gmail.com` |

> **Environment note (Windows):** If `dotnet --list-sdks` shows no SDK on `PATH`, `installer/build_installer.ps1` automatically falls back to `$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe`. `wrangler` is run from `ext-manager\backend`.

> **Schema invariant:** For `strategy = 'installer'` on `win-x64` (`installer_kind = 'exe'`), `archive_format`, `deb_package`, `pm_kind`, `pm_package_id`, and `pm_version` **must** be `NULL`. Never edit source files inside `ext-manager` just to update catalog data.

## Procedure

### 1. Bump the Version

Update `<Version>` (valid semver, e.g., `1.2.0`) in [LiveBoard.csproj](../../../src/LiveBoard/LiveBoard.csproj).

### 2. Build, Test, and Package Installer + Portable Exe

Run from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build_installer.ps1
```

This runs:
- `dotnet test LiveBoard.sln -c Release`
- `dotnet publish src\LiveBoard\LiveBoard.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`
- Inno Setup 6 (`installer\LiveBoard.iss`) to generate the per-user Start Menu installer (`PrivilegesRequired=lowest`, `CloseApplications=yes`, `RestartApplications=no`)
- Writes `artifacts\release\`:
  - `LiveBoard-Setup-<VERSION>-win-x64.exe`
  - `LiveBoard.exe` (portable fallback)
  - `SHA256SUMS.txt` (lowercase hex SHA-256 digests for both assets)

Verify the script reports 0 test failures and prints the exact `sha256` and byte size of `LiveBoard-Setup-<VERSION>-win-x64.exe`.

### 3. Commit, Push, and Publish GitHub Release

```powershell
git add -A
git commit -m "Release v<VERSION>"
git push

gh release create "v<VERSION>" `
  ".\artifacts\release\LiveBoard-Setup-<VERSION>-win-x64.exe" `
  ".\artifacts\release\LiveBoard.exe" `
  ".\artifacts\release\SHA256SUMS.txt" `
  --repo danprav04/LiveBoard `
  --title "LiveBoard v<VERSION>" `
  --notes "<concise changelog>" `
  --latest
```

Confirm the uploaded digest matches `SHA256SUMS.txt`:

```powershell
gh release view "v<VERSION>" --repo danprav04/LiveBoard --json tagName,url,assets
```

### 4. Update ExtManager D1 Catalog

Prefer updating the remote D1 database atomically via Wrangler (check `ext-manager\backend\src\lib\artifacts.ts` if the schema ever changed). Write a temporary SQL file, execute it, and delete the temp file immediately afterward:

```powershell
$version = "<VERSION>"
$sha256  = "<64-char-lowercase-hex-of-setup-exe>"
$size    = <exact-byte-size-of-setup-exe>
$now     = [int][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$setup   = "LiveBoard-Setup-$version-win-x64.exe"
$url     = "https://github.com/danprav04/LiveBoard/releases/download/v$version/$setup"
$sqlPath = Join-Path $env:TEMP "update_liveboard_$version.sql"
$artId   = [guid]::NewGuid().ToString()

$sql = @"
UPDATE catalog_items
SET version = '$version',
    updated_at = $now
WHERE id = 'liveboard';

INSERT INTO item_artifacts (
  id, item_id, platform, strategy, version, url, sha256, size_bytes, filename,
  archive_format, entrypoint, launch_args_json, installer_kind, deb_package,
  pm_kind, pm_package_id, pm_version, create_shortcut, cli_shim_name,
  updated_by, updated_at
) VALUES (
  '$artId', 'liveboard', 'win-x64', 'installer', '$version', '$url', '$sha256', $size, '$setup',
  NULL, NULL, '[]', 'exe', NULL,
  NULL, NULL, NULL, 0, NULL,
  'daniprav@gmail.com', $now
)
ON CONFLICT(item_id, platform) DO UPDATE SET
  strategy = excluded.strategy,
  version = excluded.version,
  url = excluded.url,
  sha256 = excluded.sha256,
  size_bytes = excluded.size_bytes,
  filename = excluded.filename,
  archive_format = excluded.archive_format,
  entrypoint = excluded.entrypoint,
  launch_args_json = excluded.launch_args_json,
  installer_kind = excluded.installer_kind,
  deb_package = excluded.deb_package,
  pm_kind = excluded.pm_kind,
  pm_package_id = excluded.pm_package_id,
  pm_version = excluded.pm_version,
  create_shortcut = excluded.create_shortcut,
  cli_shim_name = excluded.cli_shim_name,
  updated_by = excluded.updated_by,
  updated_at = excluded.updated_at;

INSERT INTO audit_logs (actor_email, action, target_type, target_id, metadata_json, ip, created_at)
VALUES (
  'daniprav@gmail.com', 'item.update', 'item', 'liveboard',
  '{"changed_fields":["version","artifacts"],"version":"$version"}', NULL, $now
);

INSERT INTO audit_logs (actor_email, action, target_type, target_id, metadata_json, ip, created_at)
VALUES (
  'daniprav@gmail.com', 'artifact.upsert', 'artifact', 'liveboard:win-x64',
  '{"item_id":"liveboard","platform":"win-x64","strategy":"installer","installer_kind":"exe","version":"$version","sha256":"$sha256"}', NULL, $now
);
"@

[System.IO.File]::WriteAllText($sqlPath, $sql, [System.Text.UTF8Encoding]::new($false))
Push-Location "..\ext-manager\backend"
try {
    wrangler d1 execute ext-manager-db --remote --file "$sqlPath" --yes
} finally {
    Pop-Location
    Remove-Item -LiteralPath $sqlPath -Force -ErrorAction SilentlyContinue
}
```

*(Note: Never lower `version` below the existing version unless `allow_downgrade` is intentionally enabled; the Companion blocks downgrades.)*

**Manual UI fallback:** Open `https://tools.danprav.me` → **Items** → **Import from GitHub Release**, enter `danprav04/LiveBoard` and tag `v<VERSION>`, review the detected `win-x64` `installer` (`exe`) artifact and SHA-256 from `SHA256SUMS.txt`, and save (requires fresh Google sign-in within 10 minutes).

### 5. Verify

1. Query remote D1 to confirm `catalog_items.version` and `item_artifacts` match `<VERSION>`, `strategy = 'installer'`, `installer_kind = 'exe'`, exact `sha256`, and `size_bytes`:
   ```powershell
   Push-Location "..\ext-manager\backend"
   wrangler d1 execute ext-manager-db --remote --command "SELECT id, version, is_active, is_public_to_team FROM catalog_items WHERE id='liveboard'; SELECT platform, strategy, installer_kind, version, filename, sha256, size_bytes, url FROM item_artifacts WHERE item_id='liveboard';"
   Pop-Location
   ```
2. Verify HTTP `200` on the installer URL and icon URL (`Invoke-WebRequest -Method Head -UseBasicParsing`).
3. Confirm `ext-manager` git working tree is untouched (`git -C ..\ext-manager status --short`).
