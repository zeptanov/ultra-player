# Загрузить зависимости для сборки (native\libmpv-2.dll и dist\Ultra\yt-dlp\yt-dlp.exe)
# Запускать из корня репозитория:  pwsh -File tools\fetch-deps.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$native = Join-Path $root "native"
$dist = Join-Path $root "dist\Ultra"
New-Item -ItemType Directory -Force -Path $native, "$dist\yt-dlp" | Out-Null

# libmpv (shared build, x86_64)
if (-not (Test-Path "$native\libmpv-2.dll")) {
    $tmp = Join-Path $env:TEMP "ultra-deps"
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    $zip = Join-Path $tmp "mpv-dev-x86_64.7z"
    $url = "https://github.com/shinchiro/mpv-winbuild-cmake/releases/latest/download/mpv-dev-x86_64-v3.7z"
    Write-Host "Downloading libmpv from $url"
    Invoke-WebRequest -Uri $url -OutFile $zip
    $sevenZip = "C:\Program Files\7-Zip\7z.exe"
    if (-not (Test-Path $sevenZip)) { $sevenZip = "D:\7-Zip\7z.exe" }
    & $sevenZip x $zip "-onative" "libmpv-2.dll" -y | Out-Null
}
if (-not (Test-Path "$native\libmpv-2.dll")) { throw "libmpv-2.dll not found in native\" }

# yt-dlp
if (-not (Test-Path "$dist\yt-dlp\yt-dlp.exe")) {
    Write-Host "Downloading yt-dlp"
    Invoke-WebRequest -Uri "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe" -OutFile "$dist\yt-dlp\yt-dlp.exe"
}

Copy-Item "$native\libmpv-2.dll" "$dist\libmpv-2.dll" -Force
Write-Host "Dependencies ready: native\libmpv-2.dll, dist\Ultra\yt-dlp\yt-dlp.exe"
