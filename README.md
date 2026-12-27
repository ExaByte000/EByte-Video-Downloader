# EByte Video Downloader

[Русский](README.ru.md)

A free, open-source Windows app for downloading video and audio from YouTube and other websites.
It is a graphical interface for [yt-dlp](https://github.com/yt-dlp/yt-dlp).

## Features
- One or many links at once, playlists and channels, choice of playlist items
- Video: MP4, MKV, MOV, WebM, AVI. Audio: MP3, M4A (AAC), FLAC, WAV, OGG (Vorbis), Opus
- Exact formats and resolutions for a single video, audio track selection for dubbed videos
- Download queue with history
- Optional YouTube sign-in for videos that require it
- English and Russian interface, updates from GitHub releases

## Install
1. Download `EByte.VideoDownloader-win-Setup.exe` from the [latest release](https://github.com/ExaByte000/EByte-Video-Downloader/releases/latest).
2. Run it. The app is not code-signed, so Windows SmartScreen may warn you: click **More info → Run anyway**.

Requires 64-bit Windows 10 (2004 or later) or Windows 11. Everything else is included.
Signing in to YouTube also needs the Microsoft Edge WebView2 Runtime, which current Windows already has.

## Privacy
- The app has no telemetry and no server of its own. It connects to the websites you download from and to GitHub to check for updates (can be turned off in the menu).
- The sign-in window is a private-mode browser limited to Google and YouTube. Only `youtube.com` cookies are kept, encrypted with Windows DPAPI for your user account. While downloading, a temporary readable copy is made for yt-dlp and deleted afterwards.
- Links, titles and folders are stored locally in the download history and logs.

## Build from source
1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Put yt-dlp, FFmpeg and Deno into `third_party` as described in [third_party/README.md](third_party/README.md).
3. Run `dotnet test EByteVideoDownloader.sln`, then `dotnet run --project src/EByteVideoDownloader`.
4. To build the installer: `.\build\release.ps1 -Version 1.0.0`.

| Folder | Contents |
|---|---|
| `src/EByteVideoDownloader.Core` | Logic without UI: downloading, formats, storage |
| `src/EByteVideoDownloader` | WPF interface (MVVM) |
| `tests` | Tests and a fake yt-dlp that works without the network |

Code comments are in Russian.

## Legal
Download only content you have the right to download, and follow the terms of the website.

## Support
[Support the developer](https://www.donationalerts.com/r/exa_byte)

## License
[MIT](LICENSE). Bundled components have their own licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
