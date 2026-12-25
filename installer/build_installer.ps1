param(
    [string]$Version = "",
    [string]$OutputDir = "",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$csprojPath = Join-Path $repoRoot "src\LiveBoard\LiveBoard.csproj"
$slnPath = Join-Path $repoRoot "LiveBoard.sln"
$issPath = Join-Path $PSScriptRoot "LiveBoard.iss"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csproj = Get-Content -LiteralPath $csprojPath -Raw
    $Version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Could not read <Version> from $csprojPath"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\release"
}

# Locate .NET 8 SDK (supports per-user install under LocalAppData if global dotnet lacks SDK)
$dotnetExe = "dotnet"
$globalSdks = & dotnet --list-sdks 2>$null
if (-not $globalSdks) {
    $localDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
    if (Test-Path -LiteralPath $localDotnet) {
        $dotnetExe = $localDotnet
        $env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
        $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    } else {
        throw ".NET 8 SDK not found. Install .NET 8 SDK to build LiveBoard."
    }
}

# Locate Inno Setup 6 compiler (ISCC.exe)
$isccCandidates = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) }

$isccExe = $isccCandidates | Select-Object -First 1
if (-not $isccExe) {
    throw "Inno Setup 6 (ISCC.exe) not found. Install Inno Setup 6 to build the Windows installer."
}

if (-not $SkipTests) {
    Write-Host "==> Building and running tests..." -ForegroundColor Cyan
    & $dotnetExe test $slnPath -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

Write-Host "==> Publishing self-contained single-file LiveBoard.exe (v$Version)..." -ForegroundColor Cyan
& $dotnetExe publish $csprojPath -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$publishDir = Join-Path $repoRoot "src\LiveBoard\bin\Release\net8.0-windows\win-x64\publish"
$portableExe = Join-Path $publishDir "LiveBoard.exe"
if (-not (Test-Path -LiteralPath $portableExe)) {
    throw "Expected published binary not found: $portableExe"
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

Write-Host "==> Compiling Inno Setup installer..." -ForegroundColor Cyan
& $isccExe `
    "/DMyAppVersion=$Version" `
    "/DPublishDir=$publishDir" `
    "/DOutputDir=$OutputDir" `
    $issPath
if ($LASTEXITCODE -ne 0) { throw "ISCC failed." }

$setupName = "LiveBoard-Setup-$Version-win-x64.exe"
$setupPath = Join-Path $OutputDir $setupName
$portableOut = Join-Path $OutputDir "LiveBoard.exe"
Copy-Item -LiteralPath $portableExe -Destination $portableOut -Force

$setupSha = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$portableSha = (Get-FileHash -LiteralPath $portableOut -Algorithm SHA256).Hash.ToLowerInvariant()
$setupSize = (Get-Item -LiteralPath $setupPath).Length
$portableSize = (Get-Item -LiteralPath $portableOut).Length

$sumsPath = Join-Path $OutputDir "SHA256SUMS.txt"
$sumsContent = "$setupSha  $setupName`n$portableSha  LiveBoard.exe`n"
[System.IO.File]::WriteAllText($sumsPath, $sumsContent, [System.Text.UTF8Encoding]::new($false))

Write-Host ""
Write-Host "Release artifacts ready in $OutputDir" -ForegroundColor Green
Write-Host "  Installer : $setupName ($setupSize bytes) sha256=$setupSha"
Write-Host "  Portable  : LiveBoard.exe ($portableSize bytes) sha256=$portableSha"
Write-Host "  Checksums : SHA256SUMS.txt"
