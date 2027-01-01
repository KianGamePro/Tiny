# Changelog

All notable changes to Tiny are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and
versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- A popup on the main screen when ffmpeg is missing, which can be hidden for good.
- An **Install ffmpeg** button that runs `winget install "FFmpeg (Essentials Build)"`.

### Changed

- Video re-encoding and GPU encoding are now on by default, also switched on once for existing users.

## [1.1.0] - 2026-12-27

### Added

- **File format v3.** Archives now store a SHA-256 checksum of the restored file, the original's modified time, the original
  and restored names and sizes, and which content-aware step was used. Restoring checks the checksum and refuses a damaged
  archive. Version 1 and 2 archives still open. The layout is documented in [FORMAT.md](FORMAT.md).
- **Smart compression.** Each step is restored and compared with the original straight away, and falls back to normal
  compression if anything is off or the saving is under 3%.
  - JPEG photos: lossless JPEG XL transcode. The identical file comes back, byte for byte (typically 15–20% smaller).
  - WAV audio: FLAC. The identical file comes back, byte for byte (typically 30–50% smaller).
  - Programs (`.exe`, `.dll` for x86/x64): the x86/x64 code filter used by xz and 7-Zip, plus Brotli's strongest setting.
    The identical file comes back (10–15% smaller than a normal archive in our tests).
  - PNG images (off by default): lossless JPEG XL. Identical pixels come back; the file's bytes can differ.
  - Big files that are already compressed (video, archives) are spot-checked and stored instantly.
- **Optional video re-encoding** (off by default, needs [ffmpeg](https://ffmpeg.org/download.html)): constant-quality H.264,
  HEVC or AV1 at the original resolution and frame rate, with quality levels from Near-lossless to Small and an encoding
  speed setting (Fast, Balanced, Thorough). A re-encode is only kept if it is at least 10% smaller and the duration matches;
  a similarity score is measured on a sample.
- **Windows 11 right-click menu.** One command in the compact menu: **Compress to Tiny** on a file, **Restore original** on
  a `.tiny` file. It uses a small shell handler (`TinyShell`) and a signed sparse package, and starts Tiny in a way that
  does not depend on package identity, with fallbacks that are checked before the next one is tried.
- **Graphics card (GPU) encoding** for video, off by default: NVIDIA NVENC, Intel Quick Sync or AMD AMF through ffmpeg. Tiny
  proves the card works with a short test encode first, and falls back to the processor if it is missing or refuses a video.
  Files come out somewhat larger than with the processor at the same quality. If a card cannot be used, the Advanced page
  says why (for example an NVIDIA driver that is older than the ffmpeg needs) and offers **Test again** and **Choose ffmpeg…**
  to pick a different ffmpeg.exe. What was tried is written to `%LOCALAPPDATA%\Tiny\gpu-check.log`.
- **Update dialog with the changelog.** When an update is available, Tiny shows what's new (from the release notes, which
  come from this changelog) with *Install update*, *Remind me later* and *Skip this version*. Nothing is installed until you
  choose to.
- **Cancel** button for long jobs, in the app and in the right-click progress window, plus progress and a hint while a
  video is being re-encoded.
- **Advanced page:** a Smart compression section with a switch for each step, plus video codec, quality and speed.
- **Setup:** a *Windows 11 right-click menu* option, a **Download .NET 8** button, and a line showing which .NET versions
  were found. The option is turned off while no .NET 8 runtime is found (with an **I have .NET 8: turn it on** button).
- **Helper programs** shipped in a `Tools` folder: JPEG XL (libjxl 0.13.0) and FLAC 1.5.0, downloaded at build time and
  checked against pinned SHA-256 values. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
- **Diagnostics:** `Shell\Diagnose-ShellMenu.ps1` gathers package state, certificate, .NET versions, logs, the classic menu
  entries found, and related Windows event-log errors into one report (`-TestLaunch` also tries three ways of starting
  Tiny). New logs: `C:\ProgramData\Tiny\launch.log` and `C:\ProgramData\Tiny\shell-handler.log`.
- **Tests:** a `Tiny.Tests` project (round trips, damaged and truncated archives, older versions, and every smart step),
  run in CI.
- Documentation: a rewritten README, [FORMAT.md](FORMAT.md) and this changelog.

### Changed

- **Automatic update checks are now on by default** (once, also for existing settings), at most every 6 hours, and never
  install anything without asking. Before, an automatic check installed the update silently.
- **Tiny now ships its own .NET runtime** (self-contained) and is precompiled (ReadyToRun). Before, `Tiny.exe` needed the
  .NET 8 runtime installed. Only the Windows 11 menu handler still needs it.
- **Faster right-click and double-click start:** the clean-up of old temporary files runs after the window is shown, the
  minimum display time dropped from 450 ms to 100 ms, and the "done" message stays 0.7 s instead of 1.2 s.
- **Delete original afterwards** never deletes the original when the archive holds a re-encoded video.
- The older built-in lossy optimizer (Windows encoders, up to 1280×720) is kept as a fallback and labelled as such.
- Restored files keep the original's modified time.
- The installer is built with Inno Setup 7 (64-bit, light wizard style). The build also downloads the helper programs,
  builds the Windows 11 menu add-on, and ships `resources.pri` next to `Tiny.pri`.
- When the Windows 11 menu is set up, setup removes the classic right-click entries, because Windows 11 shows the package's
  command in both menus. They stay on Windows 10, when the Windows 11 option is not used, and when no .NET 8 runtime is found.
- The About page reads the app version and the file format version (now 3; it said 2) from the build.

### Fixed

- Two **Tiny** entries in the classic right-click menu (Show more options) on Windows 11: the package's command and the
  classic entry both appeared. Old machine-wide entries from earlier installs are cleaned up too (administrator permission
  is asked only if they exist).
- Setup reported that .NET 8 was missing when it was installed: it now uses the same detection as the install step.
- Reinstalling the Windows 11 menu failed with error `0x80073CFB` when the package was rebuilt with the same version.
- Right-click jobs that were cancelled or failed with a message could make the menu handler start a second copy.
- Tiny failing with *"Cannot locate resource from ms-appx:///Microsoft.UI.Xaml/Themes/themeresources.xaml"* when started
  from the Windows 11 menu was addressed (resources lookup under package identity, file virtualization turned off, and a
  start path without package identity). Please report it if it still happens.

### Known limitations

- Video re-encoding is CPU-heavy and often takes longer than the video itself; HEVC and AV1 playback needs a player (or
  Windows codec extension) that supports them.
- The Windows 11 menu needs the .NET 8 runtime and asks for administrator permission once to trust its certificate. Each
  release signs with a new one-off certificate, so an update asks again unless `TINY_SHELL_PFX` is set (see the README).
- Tiny packs one file at a time; folders and multi-file selections are not supported.

## [1.0.1] - 2026-12-14

### Removed

- The experimental Windows 11 compact-menu packages and shell extension. Setup now cleans up their registrations.

### Changed

- Small installer, UI text, documentation and CI adjustments.

## [1.0.0] - 2026-12-14

Initial release.

- WinUI 3 app for Windows 10 (build 19041) and 11 that packs one file into a `.tiny` file and opens it again.
- Store, Deflate and Brotli with presets (Fast, Balanced, Smallest) and custom settings.
- Double-click a `.tiny` file: a small progress window opens the original in its default app.
- Classic right-click entries, file association and installer.
- Optional lossy media optimization with Windows' encoders, optional automatic updates, benchmark harness and CI.
