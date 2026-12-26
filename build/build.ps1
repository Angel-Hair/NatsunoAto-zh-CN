param(
    [string]$GameDir = "",
    [string]$BepInExZip = "",
    [switch]$NoDownload,
    [switch]$Pack
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($GameDir)) {
    $GameDir = Join-Path $root "game"
}
$game = (Resolve-Path $GameDir).Path
if (-not (Test-Path (Join-Path $game "BepInEx\core\BepInEx.Unity.IL2CPP.dll"))) {
    throw "BepInEx 6 IL2CPP was not found under $game. Install BepInEx and launch the game once (see docs/development.md)."
}

# Plugin version is defined once in Plugin.cs; package names follow it.
$pluginSource = Get-Content -LiteralPath (Join-Path $root "src\NatsunoAtoZh\Plugin.cs") -Raw
$versionMatch = [regex]::Match($pluginSource, 'PluginVersion\s*=\s*"([^"]+)"')
if (-not $versionMatch.Success) {
    throw "Cannot read PluginVersion from src\NatsunoAtoZh\Plugin.cs"
}
$version = $versionMatch.Groups[1].Value

# BepInEx runtime metadata (version, download URL, SHA256) lives in manifest.json.
$manifestPath = Join-Path $root "vendor\bepinex\manifest.json"
if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw "Missing BepInEx manifest: $manifestPath"
}
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$bepInExVersion = [string]$manifest.version
$bepInExCfg = Join-Path $root "vendor\bepinex\$([string]$manifest.config)"
if (-not (Test-Path -LiteralPath $bepInExCfg)) {
    throw "Missing preset config: $bepInExCfg"
}

$archiveName = [string]$manifest.archive
if ([string]::IsNullOrWhiteSpace($archiveName)) {
    $archiveName = [IO.Path]::GetFileName(([string]$manifest.url).Replace("%2B", "+"))
}
if ([IO.Path]::GetFileName($archiveName) -ne $archiveName) {
    throw "BepInEx manifest archive must be a file name: $archiveName"
}

$cacheDir = Join-Path $root "vendor\bepinex\downloads"
if (-not [string]::IsNullOrWhiteSpace($BepInExZip)) {
    if (-not [IO.Path]::IsPathRooted($BepInExZip)) {
        $BepInExZip = Join-Path $root $BepInExZip
    }
    $archivePath = $BepInExZip
} else {
    $archivePath = Join-Path $cacheDir $archiveName
}

if ([string]::IsNullOrWhiteSpace($BepInExZip) -and -not (Test-Path -LiteralPath $archivePath)) {
    if ($NoDownload) {
        throw "Missing BepInEx archive: $archivePath. Download it or pass -BepInExZip."
    }
    Write-Host "==> download BepInEx $bepInExVersion"
    New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
    Invoke-WebRequest -Uri ([string]$manifest.url) -OutFile $archivePath -UseBasicParsing
}
if (-not (Test-Path -LiteralPath $archivePath)) {
    throw "Missing BepInEx archive: $archivePath"
}

$expected = ([string]$manifest.sha256).Trim().ToLowerInvariant()
$actual = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expected -ne $actual) {
    throw "BepInEx archive SHA256 mismatch: expected $expected, got $actual ($archivePath)"
}

$font = Join-Path $root "vendor\fonts\NotoSansSC-Regular.ttf"
$fontLicense = Join-Path $root "vendor\fonts\OFL.txt"
$fontHashFile = Join-Path $root "vendor\fonts\SHA256.txt"
if (-not (Test-Path -LiteralPath $font)) {
    throw "Missing bundled Chinese font: $font"
}
if (-not (Test-Path -LiteralPath $fontLicense)) {
    throw "Missing bundled font license: $fontLicense"
}
if (Test-Path -LiteralPath $fontHashFile) {
    $expectedFont = (Get-Content -LiteralPath $fontHashFile -Raw).Trim().ToLowerInvariant()
    $actualFont = (Get-FileHash -LiteralPath $font -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expectedFont -ne $actualFont) {
        throw "Bundled font SHA256 mismatch: expected $expectedFont, got $actualFont"
    }
}

Write-Host "==> verify bundled font coverage"
python (Join-Path $root "tools\fonts.py") check
if ($LASTEXITCODE -ne 0) {
    throw "Bundled font does not cover the current corpus"
}

$proj = Join-Path $root "src\NatsunoAtoZh\NatsunoAtoZh.csproj"
Write-Host "==> dotnet build (plugin $version)"
dotnet build $proj -c Release -p:GameDir="$game" -p:Version="$version"
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed"
}

$stage = Join-Path $root "dist\NatsunoAtoZh"
if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stage | Out-Null

Write-Host "==> embed BepInEx $bepInExVersion"
Expand-Archive -LiteralPath $archivePath -DestinationPath $stage -Force
New-Item -ItemType Directory -Force -Path (Join-Path $stage "BepInEx\config") | Out-Null
Copy-Item -LiteralPath $bepInExCfg -Destination (Join-Path $stage "BepInEx\config\BepInEx.cfg")

$plugin = Join-Path $stage "BepInEx\plugins\NatsunoAtoZh"
New-Item -ItemType Directory -Force -Path (Join-Path $plugin "translations\zh-CN") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $plugin "fonts") | Out-Null

$built = Join-Path $root "src\NatsunoAtoZh\bin\Release\net6.0\NatsunoAtoZh.dll"
Copy-Item -LiteralPath $built -Destination (Join-Path $plugin "NatsunoAtoZh.dll")
Copy-Item -LiteralPath $font -Destination (Join-Path $plugin "fonts\NotoSansSC-Regular.ttf")

$translations = Join-Path $root "translations\zh-CN"
if (Test-Path -LiteralPath $translations) {
    $jsonl = Get-ChildItem -LiteralPath $translations -Filter "*.jsonl" -File -Recurse
    if ($jsonl.Count -eq 0) {
        Write-Warning "No translation JSONL found in $translations"
    }
    $translationsRoot = (Resolve-Path -LiteralPath $translations).Path
    foreach ($f in $jsonl) {
        $relative = $f.FullName.Substring($translationsRoot.Length).TrimStart('\', '/')
        $dest = Join-Path $plugin "translations\zh-CN\$relative"
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
        Copy-Item -LiteralPath $f.FullName -Destination $dest
    }
    Write-Host "    translations: $($jsonl.Count) files"
}

foreach ($name in @("INSTALL.txt", "THIRD-PARTY-NOTICES.md", "LICENSE")) {
    $src = Join-Path $root "build\$name"
    if (-not (Test-Path -LiteralPath $src)) {
        $src = Join-Path $root $name
    }
    if (Test-Path -LiteralPath $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $stage $name)
    }
}
$licenses = Join-Path $root "vendor\bepinex\licenses"
if (Test-Path -LiteralPath $licenses) {
    Copy-Item -LiteralPath $licenses -Destination (Join-Path $stage "LICENSES") -Recurse
}
New-Item -ItemType Directory -Force -Path (Join-Path $stage "LICENSES") | Out-Null
Copy-Item -LiteralPath $fontLicense -Destination (Join-Path $stage "LICENSES\NotoSansSC-OFL.txt")

$required = @(
    ".doorstop_version",
    "doorstop_config.ini",
    "winhttp.dll",
    "dotnet\coreclr.dll",
    "BepInEx\core\BepInEx.Unity.IL2CPP.dll",
    "BepInEx\config\BepInEx.cfg",
    "BepInEx\plugins\NatsunoAtoZh\NatsunoAtoZh.dll",
    "BepInEx\plugins\NatsunoAtoZh\fonts\NotoSansSC-Regular.ttf",
    "LICENSES\NotoSansSC-OFL.txt"
)
foreach ($rel in $required) {
    if (-not (Test-Path (Join-Path $stage $rel))) {
        throw "Staged package is missing $rel"
    }
}

Write-Host "==> staged to $stage"
if ($Pack) {
    $zip = Join-Path $root "dist\NatsunoAtoZh-$version.zip"
    if (Test-Path -LiteralPath $zip) {
        Remove-Item -LiteralPath $zip -Force
    }
    Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip
    Write-Host "==> packed $zip"
}
