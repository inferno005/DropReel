# DropReel

**Drop a YouTube link, get a file that goes straight into Premiere Pro.**

| Light | Dark |
|---|---|
| ![DropReel light mode](docs/screenshot-light.png) | ![DropReel dark mode](docs/screenshot-dark.png) |

DropReel is a small Windows app (about 100 KB) for video editors. Drag a link onto the window and it downloads the video as **H.264 + AAC MP4**, which Premiere Pro, After Effects, DaVinci Resolve and CapCut import without conversion.

## Download

1. Go to **[Releases](../../releases/latest)** and download **`DropReel.exe`**.
2. Double-click it. Nothing to install.
3. The first launch downloads the tools it needs (yt-dlp, ffmpeg and deno, about 150 MB) into `%LOCALAPPDATA%\DropReel`. This happens only once.

> **"Windows protected your PC"?** The exe isn't code-signed, so SmartScreen warns about it. Click **More info → Run anyway**. If you'd rather not trust a downloaded binary, build it yourself from source (see below).

Requires Windows 10 or 11 (64-bit). .NET Framework 4.8 is already part of Windows.

## How to use

- **Drag** a link from your browser's address bar (or any link on a page) onto the window. The download starts right away.
- Or **paste** it: press `Ctrl+V` anywhere in the window, use the **Paste link** button, or type into the box and press Enter.
- Drop several links and they download one after another.
- Pick a **format card** before dropping:

| Card | What you get | Notes |
|---|---|---|
| **1080p** | MP4, H.264 + AAC | Fastest, no re-encode. Best for Premiere. |
| **4K** | MP4, H.264 + AAC, highest resolution available | YouTube only serves 1440p/4K as VP9/AV1, so DropReel re-encodes. It uses your NVIDIA, Intel or AMD GPU encoder if one is available, otherwise the CPU (slow). |
| **WAV** | Uncompressed audio | Ready for Premiere or Audition. |
| **MP3** | 320 kbps audio | Small files. |

- Click the folder icon on a finished row to show the file in Explorer. Click ↻ on a failed row to retry.
- **Change folder** on the dark card sets where files are saved. The default is your Downloads folder.
- **Dark mode:** click the moon/sun button in the header (or in the sidebar). DropReel remembers your choice, and on first launch it follows your Windows light/dark setting.

### When downloads break

YouTube changes things often, and old yt-dlp versions start failing (usually with *HTTP 403*). DropReel handles this itself:
- it updates yt-dlp every 3 days,
- if a download fails in a way that looks like an outdated yt-dlp, it updates and retries once,
- the ↻ button in the header updates yt-dlp on demand.

The log of the last download is under the 📄 icon in the sidebar.

## Build from source

No Visual Studio or .NET SDK needed. Windows already includes the C# compiler.

```powershell
git clone https://github.com/inferno005/DropReel.git
cd DropReel
powershell -ExecutionPolicy Bypass -File build.ps1
# -> dist\DropReel.exe
```

The code is one C# file ([src/Program.cs](src/Program.cs)) plus the WPF layout in [src/MainWindow.xaml](src/MainWindow.xaml).

## Credits & responsibility

DropReel is a front-end for [yt-dlp](https://github.com/yt-dlp/yt-dlp) and [FFmpeg](https://ffmpeg.org/) ([yt-dlp FFmpeg builds](https://github.com/yt-dlp/FFmpeg-Builds)), with [Deno](https://deno.com/) for YouTube's JavaScript challenges. Those tools are downloaded from their official GitHub releases on first run and keep their own licenses.

Only download videos you have the right to use: your own uploads, Creative Commons or royalty-free footage, or material you have permission for. You're responsible for following YouTube's Terms of Service and copyright law where you live.

## License

MIT. See [LICENSE](LICENSE).
