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

# Public CI cannot compile the plugin (it needs game-generated interop
# assemblies), so the built DLL and its provenance are committed here.
$artifactDir = Join-Path $root "dist\BepInEx\plugins\NatsunoAtoZh"
New-Item -ItemType Directory -Force -Path $artifactDir | Out-Null
$built = Join-Path $root "src\NatsunoAtoZh\bin\Release\net6.0\NatsunoAtoZh.dll"
Copy-Item -LiteralPath $built -Destination (Join-Path $artifactDir "NatsunoAtoZh.dll") -Force

Write-Host "==> update build-info"
python (Join-Path $root "build\package.py") --write-build-info
if ($LASTEXITCODE -ne 0) {
    throw "build-info update failed"
}

Write-Host "==> artifact: $artifactDir"

if ($Pack) {
    $packageArgs = @(
        (Join-Path $root "build\package.py"),
        "--out", (Join-Path $root "dist")
    )
    if (-not [string]::IsNullOrWhiteSpace($BepInExZip)) {
        $packageArgs += @("--bepinex-zip", $BepInExZip)
    }
    if ($NoDownload) {
        $packageArgs += "--offline"
    }
    & python @packageArgs
    if ($LASTEXITCODE -ne 0) {
        throw "package failed"
    }
}
