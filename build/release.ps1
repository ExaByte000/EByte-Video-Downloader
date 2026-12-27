# Собирает установщик и пакет обновления: artifacts\releases\
#   .\build\release.ps1 -Version 1.0.0
# Для обновлений «разницей» в папке Releases должен лежать предыдущий релиз.
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$PackId = 'EByte.VideoDownloader',   # имя папки установки; не должно совпадать с папкой данных
    [string]$Output,
    [string]$UpdateFeed                          # только для локальной проверки обновлений
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not $Output) { $Output = Join-Path $root 'artifacts\releases' }
$publish = Join-Path $root 'artifacts\publish'

foreach ($tool in 'yt-dlp.exe', 'ffmpeg\ffmpeg.exe', 'ffmpeg\ffprobe.exe', 'deno\deno.exe') {
    if (-not (Test-Path (Join-Path $root "third_party\$tool"))) { throw "Нет third_party\$tool — см. third_party\README.md" }
}
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

Push-Location $root
try {
    dotnet tool restore
    # Не одним файлом: тогда обновление скачивает только изменившиеся файлы
    dotnet publish src\EByteVideoDownloader -c Release -o $publish -p:PublishSingleFile=false -p:Version=$Version -p:DebugType=none -p:DebugSymbols=false "-p:UpdateFeed=$UpdateFeed"
    if ($LASTEXITCODE) { throw 'Сборка не удалась' }
    dotnet vpk pack --runtime win-x64 --packId $PackId --packVersion $Version --packDir $publish --mainExe EByteVideoDownloader.exe `
        --packTitle 'EByte Video Downloader' --packAuthors ExaByte000 --icon src\EByteVideoDownloader\Assets\download.ico --outputDir $Output
    if ($LASTEXITCODE) { throw 'Упаковка не удалась' }
}
finally { Pop-Location }
