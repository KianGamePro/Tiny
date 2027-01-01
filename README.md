<p align="center">
  <img src="Assets/Logo.png" alt="Tiny logo" width="112">
</p>

<h1 align="center">Tiny</h1>

<p align="center">
  Pack a file into one small <code>.tiny</code> file. Open it straight from Explorer and the original opens in its normal app.
</p>

<p align="center">
  <a href="https://github.com/KianGamePro/Tiny/actions/workflows/ci.yml"><img alt="Build status" src="https://github.com/KianGamePro/Tiny/actions/workflows/ci.yml/badge.svg"></a>
  <img alt="Platform: Windows 10 and 11, x64" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D4">
  <img alt=".NET 8" src="https://img.shields.io/badge/.NET-8-512BD4">
</p>

Tiny turns one file into one `.tiny` file, a bit like a zip that holds a single file. There is no folder and no extraction step: double-click a `.tiny` file, a small progress window appears, and the original file opens in whatever app you normally use for it.

- **Lossless by default.** Restoring gives back the file you packed, and every archive is checked against a SHA-256 checksum.
- **Smarter for common files.** JPEG photos, WAV audio and Windows programs shrink further than a general-purpose compressor can manage, and still restore byte for byte.
- **Fits into Windows.** A Windows 11 style app, a file association, and right-click commands in both the classic and the Windows 11 menus.
- **Optional lossy video.** Re-encode videos at constant quality when you want much smaller files and accept a different video back.

> To open a `.tiny` file, the other person needs Tiny installed.

## Contents

[Install](#install) · [Using Tiny](#using-tiny) · [Smart compression](#smart-compression) · [Options](#options) · [Windows 11 right-click menu](#windows-11-right-click-menu) · [File format](#file-format) · [Benchmarks](#benchmarks) · [Build from source](#build-from-source) · [Troubleshooting](#troubleshooting) · [Privacy and security](#privacy-and-security) · [Contributing](#contributing) · [Changelog](CHANGELOG.md) · [Credits and license](#credits-and-license)

## Install

**Requirements:** Windows 10 version 2004 (build 19041) or later, 64-bit. Windows 11 is recommended.

The setup program is **TinySetup.exe**. It installs Tiny for you (no administrator permission needed for the app itself) and offers these options:

| Option | What it adds |
| --- | --- |
| Open `.tiny` files with Tiny | The file association, icon and the double-click behaviour |
| Right-click menu entries | **Compress to Tiny** and **Restore original** in the classic menu (on Windows 11: **Show more options**) |
| Windows 11 right-click menu | The same two commands in the compact Windows 11 menu (see [below](#windows-11-right-click-menu)) |
| Desktop shortcut | An optional shortcut |

The first public release has not been published yet. When it is, the installer will be on [GitHub Releases](https://github.com/KianGamePro/Tiny/releases). Until then, [build the installer yourself](#build-from-source).

## Using Tiny

### Make a `.tiny` file

1. Open Tiny and drop a file onto the window, or choose **Choose file**.
2. Tiny writes a `.tiny` file next to it and shows how much smaller it is. The original stays in place unless you turn on **Delete original afterwards**.

Or right-click a file in Explorer and choose **Compress to Tiny**. Tiny handles one file at a time; it does not pack folders or groups of files.

### Open or restore a `.tiny` file

- **Double-click it.** Tiny restores a temporary copy and opens it with the app you normally use for that file type.
- **Restore original** (right-click, or drop it on Tiny) writes the file beside the archive. It never overwrites: if the name is taken, Tiny adds a number such as `(1)`.

Restored files keep the original's modified time. If an archive is damaged, Tiny refuses to restore it instead of giving you a broken file.

## Smart compression

Before the normal codec runs, Tiny repacks some file types with open tools. Every step is restored and compared with the original straight away; if anything is off, or the saving is under 3%, Tiny uses normal compression for that file.

| File type | What Tiny does | Restoring gives | Typical saving |
| --- | --- | --- | --- |
| JPEG photos | Lossless JPEG XL transcode (`cjxl` / `djxl`) | The identical file, byte for byte | 15–20% |
| WAV audio | FLAC (`flac`) | The identical file, byte for byte | 30–50% |
| Programs (`.exe`, `.dll` for x86/x64) | x86/x64 code filter (as in xz and 7-Zip) plus Brotli's strongest setting | The identical file, byte for byte | 10–15% on top of normal compression |
| PNG images (off by default) | Lossless JPEG XL | Identical pixels; the file's bytes can differ | 30–50% |
| Video (on by default) | Re-encode with ffmpeg at constant quality (H.264, HEVC or AV1), same resolution and frame rate | **The re-encoded video, not the original** | 30–50% |
| Everything else | Store, Deflate or Brotli | The identical file | Depends on the file |

Savings are typical figures and depend heavily on the file. Large files that are already compressed (video, archives) are spot-checked and stored right away instead of spending minutes on them.

**Video re-encoding** is CPU-heavy and often takes longer than the video itself, so the default encoding speed is Fast; choose Balanced or Thorough for smaller files. A **Cancel** button stops a job at any time. It needs [ffmpeg](https://ffmpeg.org/download.html), which Tiny does not include (for example: `winget install "FFmpeg (Essentials Build)"`). A re-encoded video is kept only if it is at least 10% smaller and its duration matches, and Tiny measures a similarity score on a sample from the middle. HEVC and AV1 need a player that supports them; H.264 plays everywhere. Because the archive holds a different video, Tiny never deletes the original automatically in this case.

The JPEG XL and FLAC programs ship in the `Tools` folder next to `Tiny.exe` (see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)).

## Options

Open **Advanced** in the app.

**Compression presets**

| Preset | Method | Use it for |
| --- | --- | --- |
| Fast | Brotli level 4 | Quick results |
| Balanced (default) | Brotli level 9, 22-bit window | Everyday use |
| Smallest | Brotli level 11, 24-bit window | Maximum size reduction; can be much slower |
| Custom | Store, Deflate or Brotli, with level and window | Full control |

**Switches**

- **Smart compression:** photos, audio and programs and video (on by default); PNG images (off by default).
- **Use the graphics card (GPU) for video** (off): if you have a good graphics card (NVIDIA, or Intel or AMD with a hardware encoder), turn this on and encoding can be several times faster. Files are somewhat larger than with the processor at the same quality. Tiny tests the card first and uses the processor if it cannot be used; the page says why a card is not usable, with **Test again** and **Choose ffmpeg…** (to pick a different `ffmpeg.exe`). A common cause on NVIDIA cards is a driver that is older than the ffmpeg build needs: update the driver, or choose an ffmpeg built for an older NVENC API.
- **Video quality, codec and encoding speed:** quality from Near-lossless to Small, H.264, HEVC or AV1, and Fast, Balanced or Thorough.
- **Skip files that are already compressed** (on): stores video, archives and similar files instantly.
- **Skip compression when it doesn't help** (on): stores the data as is when compressing would make it bigger.
- **Keep original artwork** (on): stores a small preview of the original file in the archive.
- **Delete original afterwards** (off): deletes the source only after the archive has been checked and restores to the exact recorded size and checksum. It never deletes the original when the archive holds a re-encoded video. Keep backups of important files.
- **Built-in lossy optimizer** (off): an older option that re-encodes JPEGs and videos with Windows' own encoders (MP4, up to 1280×720). It lowers quality; the smart options above keep much more of it.
- **Check for updates automatically** (on): checks GitHub when the app opens (at most every few hours) and shows what is new from the release notes, with *Install update*, *Remind me later* and *Skip this version*. Nothing is installed until you choose it.

## Windows 11 right-click menu

On Windows 11, setup can add one entry to the compact menu you get with a normal right-click: **Compress to Tiny** on a regular file and **Restore original** on a `.tiny` file. It is a single menu command that renames itself, because Windows 11 puts a package with two or more commands into a flyout named after the app. It works through a small shell handler (`TinyShell`) and a signed sparse package, so it has a few requirements:

- Windows 11, and the **.NET 8 runtime (x64)** or newer. Tiny itself does not need the runtime. Setup shows whether it found one and has a **Download .NET 8** button.
- In setup the option is turned off while no .NET 8 runtime is found (a button turns it on anyway if detection is wrong).
- When the package is set up, setup removes the classic right-click entries: Windows 11 also lists the package's command under **Show more options**, so keeping both would show Tiny twice. On Windows 10, without this option, or without .NET 8, the classic entries stay.
- Setup asks for administrator permission once, to trust the package's certificate. Each build is signed with a one-off certificate whose private key is discarded after signing, and uninstalling removes the certificate again.
- If the entry does not appear straight away, sign out and back in, or restart Explorer.

The classic menu keeps working either way. See [Troubleshooting](#troubleshooting) if an entry does nothing.

## File format

A `.tiny` file holds one file, not a directory tree. Format version 3 stores the compression method, an optional content-aware step, the original and restored names and sizes, the modified time, a SHA-256 checksum of the restored file, an optional preview image, and the payload. Versions 1 and 2 are still readable. The complete layout is in [FORMAT.md](FORMAT.md).

## Benchmarks

The included harness exercises the production archive writer on three deterministic 1 MiB inputs. Here is a fresh Release run on Windows 11 build 10.0.26300, .NET 8.0.28, and a 13th Gen Intel Core i5-13400F (16 logical CPUs). Values are archive sizes, including the `.tiny` header; percentages are savings relative to the 1 MiB input.

| Input sample | Store | Deflate | Brotli 4 (Fast) | Brotli 9 (Balanced) | Brotli 11 (Smallest) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Repeated text | 1,048,603 B | 7,788 B (99.26%) | 129 B (99.99%) | 125 B (99.99%) | 115 B (99.99%) |
| Repeated byte | 1,048,607 B | 1,071 B (99.90%) | 44 B (about 100%) | 44 B (about 100%) | 45 B (about 100%) |
| Deterministic random bytes | 1,048,605 B | 1,048,931 B (355 B larger) | 1,048,610 B (34 B larger) | 1,048,610 B (34 B larger) | 1,048,610 B (34 B larger) |

The harness disables **Skip compression when it doesn't help** to show each codec's raw result. In normal use, the default fallback stores the random sample without compression instead of keeping a slightly larger payload. These are synthetic inputs, not a standardized image/video comparison. Already-compressed JPEG and video files usually have little room for lossless compression; the optional lossy media optimizer is not measured here. Results vary by computer and system load. See [`benchmarks/results.csv`](benchmarks/results.csv) and [`benchmarks/README.md`](benchmarks/README.md) for all measurements and the method.

Run the benchmark on your own Windows PC:

```powershell
dotnet run --project Tiny.Benchmarks -c Release
```

## Build from source

**Requirements:** Windows 10 (build 19041) or later, the .NET 8 SDK or newer, [Inno Setup 7](https://jrsoftware.org/isdl.php) for the installer, and internet access on the first build (NuGet packages, and the helper tools described below).

```powershell
git clone https://github.com/KianGamePro/Tiny.git
cd Tiny
.\build-installer.ps1
```

The installer is written to `Installer\Output\TinySetup.exe`. The script builds the app, downloads the JPEG XL and FLAC helper programs (checked against pinned SHA-256 values), builds the Windows 11 menu add-on, and packages everything. If a helper or the add-on cannot be built, the installer is still produced without it.

To publish only the app:

```powershell
dotnet publish Tiny.csproj -c Release -r win-x64 -p:Platform=x64 -o publish
```

To keep one signing certificate across releases (so updates do not ask for administrator permission again), set `TINY_SHELL_PFX` and `TINY_SHELL_PFX_PASSWORD`; the certificate subject must be `CN=Tiny Shell Menu`.

**Tests**

```powershell
dotnet run --project Tiny.Tests -c Release
```

The tests cover round trips, damaged and truncated archives, older format versions, and the JPEG, PNG, WAV, program and video steps. Steps that need a helper program (`cjxl`/`djxl`, `flac`, `ffmpeg`) are skipped when it is not installed.

**Project layout**

| Path | What it is |
| --- | --- |
| `Tiny.csproj`, `*.xaml`, `*.xaml.cs` | The WinUI 3 app |
| `TinyFile.cs` | The `.tiny` format: writing, reading, verification |
| `TinyTransforms.cs`, `X86Filter.cs`, `VideoOptimizer.cs` | The smart compression steps |
| `TinyCompression.cs`, `TinySettings.cs` | Packing orchestration and saved settings |
| `TinyShell/` | The Windows 11 right-click menu handler |
| `Installer/` | Inno Setup script and the install, tool and packaging scripts |
| `Tiny.Tests/`, `Tiny.Benchmarks/` | Tests and the benchmark harness |
| `FORMAT.md` | The file format specification |

CI builds the app, builds the menu handler, runs the tests and the benchmark. Release tags build `TinySetup.exe` and attach it to a GitHub Release.

## Troubleshooting

| Where to look | What it tells you |
| --- | --- |
| `%LOCALAPPDATA%\Tiny\startup-errors.log` | Errors when the app fails to start |
| `%LOCALAPPDATA%\Tiny\shell-menu-setup.log` | Problems while setting up the Windows 11 menu |
| `C:\ProgramData\Tiny\launch.log` | How Tiny was started (arguments, package identity) and whether a right-click job finished |
| `C:\ProgramData\Tiny\shell-handler.log` | Every click on the Windows 11 menu entry |
| `%LOCALAPPDATA%\Tiny\gpu-check.log` | What the graphics-card check tried, with ffmpeg's exact messages |

If the Windows 11 menu entry does nothing, run `Shell\Diagnose-ShellMenu.ps1` from the install folder (add `-TestLaunch` to try starting Tiny three ways). It gathers the package state, certificate, .NET versions, the logs above and related Windows event-log errors into one report on your Desktop and clipboard.

## Privacy and security

- Tiny works on your files locally. Nothing is uploaded.
- The only network use is the optional update check (off by default), which talks to GitHub, and links you choose to open. Downloaded updates are verified against the SHA-256 that GitHub publishes for the release asset.
- The helper programs are downloaded at build time from their official GitHub releases and verified against pinned SHA-256 values.
- Report security issues as described in [SECURITY.md](SECURITY.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for compatibility and change guidelines. For bugs, include the Tiny version, your Windows version, the steps to reproduce, and the relevant logs from the table above. Do not attach private files or personal data.

## Credits and license

Tiny is maintained by Kian Azizi, and was built with AI assistance and tested by people.

- [.NET](https://dotnet.microsoft.com/), [Windows App SDK and WinUI 3](https://learn.microsoft.com/windows/apps/windows-app-sdk/) for the app and Windows integration. Brotli and Deflate come from .NET's `System.IO.Compression`.
- [libjxl](https://github.com/libjxl/libjxl) (JPEG XL) and [FLAC](https://github.com/xiph/flac) for the smart compression steps, and the x86 branch filter from xz and 7-Zip. Licence texts and sources are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
- [ffmpeg](https://ffmpeg.org/) (not included) for optional video re-encoding.
- [Inno Setup](https://jrsoftware.org/isinfo.php) for the installer, and GitHub Actions for builds and releases.

Tiny's own source code and assets are covered by the terms in [LICENSE](LICENSE).
