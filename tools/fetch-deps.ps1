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

# TinyASR (распознавание речи, локальный self-built libtinyasr v10)
if (Test-Path "$native\tinyasr.dll") { Copy-Item "$native\tinyasr.dll" "$dist\tinyasr.dll" -Force }
else { Write-Warning "native\tinyasr.dll не найден — транскрибация речи будет недоступна" }

# TinyASR: встроенные модели (английский, русский, украинский + VAD/LID/разбивка на абзацы).
# Скачиваются один раз с Hugging Face (TelegramMessenger/TinyASR) и кладутся в установщик.
$models = Join-Path $native "models"
New-Item -ItemType Directory -Force -Path $models, "$dist\models" | Out-Null
$modelFiles = @("en-ru-uk.tzf", "silero_vad.onnx", "tinylid.bin", "tinypar.tpar")
foreach ($name in $modelFiles) {
    $dst = Join-Path $models $name
    if (-not (Test-Path $dst)) {
        $url = "https://huggingface.co/TelegramMessenger/TinyASR/resolve/main/models/$name.gz"
        Write-Host "Downloading TinyASR model $name"
        $gz = "$dst.gz"
        Invoke-WebRequest -Uri $url -OutFile $gz
        $in = [System.IO.File]::OpenRead($gz)
        $out = [System.IO.File]::Create($dst)
        $gzs = New-Object System.IO.Compression.GZipStream($in, [System.IO.Compression.CompressionMode]::Decompress)
        try { $gzs.CopyTo($out) } finally { $gzs.Dispose(); $out.Dispose(); $in.Dispose() }
        Remove-Item $gz -Force
    }
    Copy-Item $dst "$dist\models\$name" -Force
}
Write-Host "Dependencies ready: native\libmpv-2.dll, dist\Ultra\yt-dlp\yt-dlp.exe, dist\Ultra\tinyasr.dll, dist\Ultra\models\*"
