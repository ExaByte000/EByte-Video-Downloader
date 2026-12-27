# Third-party software

EByte Video Downloader itself is licensed under the MIT License (see `LICENSE`).
The installer also contains the components below. Each keeps its own license.
The app runs yt-dlp, FFmpeg and Deno as separate programs.

| Component | Version | License | Source code |
|---|---|---|---|
| yt-dlp (`yt-dlp.exe`) | 2026.12.12 | The Unlicense; the Windows executable bundles libraries and is distributed under GPL v3 or later | https://github.com/yt-dlp/yt-dlp/tree/2026.12.12 |
| FFmpeg, FFprobe | 8.0 (essentials build by gyan.dev) | GPL v3 (`ffmpeg/LICENSE.txt`) | https://ffmpeg.org/releases/ffmpeg-8.0.tar.xz, build details: https://www.gyan.dev/ffmpeg/builds/ |
| Deno | 2.9.9 | MIT (`deno/LICENSE.md`) | https://github.com/denoland/deno/tree/v2.9.9 |
| .NET runtime and WPF | 8.0 | MIT | https://github.com/dotnet/runtime |
| Microsoft.Extensions.DependencyInjection | 8.0 | MIT | https://github.com/dotnet/runtime |
| Microsoft WebView2 SDK | 1.0.4402.50 | BSD-3-Clause | https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| Velopack | 1.2.161 | MIT | https://github.com/velopack/velopack |

Licenses of the libraries inside `yt-dlp.exe`: `yt-dlp/THIRD_PARTY_LICENSES.txt`.
The text of the GNU GPL v3 is in `ffmpeg/LICENSE.txt`.
