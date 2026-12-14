# Tiny

Tiny is a Windows desktop utility that packs one file into a `.tiny` archive and restores it later. Normal compression is lossless: the file contents are recovered as they were packed. An optional media setting can re-encode JPEGs and supported videos to reduce their size, with a possible quality loss.
Note: If you want to share .tiny files the one that you are sharing to needs to have Tiny app.

## Download and install

The setup program is named **TinySetup.exe**. It installs the app and can add `.tiny` file association, Windows 11 and classic right-click commands, and an optional desktop shortcut. The Explorer commands are included in the setup; do not download the MSIX packages separately.

The first public GitHub release has not been published yet. When it is available, the installer will be linked from [GitHub Releases](https://github.com/KianGamePro/Tiny/releases). To make a local installer, follow [Build from source](#build-from-source).

During installation, the Explorer option registers Tiny's commands. Windows may ask for permission to trust the signing certificate used by the sparse package. This is needed for Windows 11's compact menu. The installer uses a self-signed certificate for this Explorer integration; it is not a Microsoft Store or publisher-signing certificate.

## Use Tiny

### Make a `.tiny` file

1. Open Tiny, then drop one file onto the window or choose **Choose file**.
2. Tiny writes a `.tiny` file next to the selected file. It leaves the source file in place by default.
3. The result message shows the input and archive sizes. A negative saving means the archive got larger; the default **Skip compression when it doesn't help** setting stores the data without compression in that case.

You can also right-click an ordinary file and choose **Compress to Tiny** after enabling the Explorer commands in setup. Tiny handles one file at a time; it does not archive folders or groups of files.

### Restore or open an archive

- Drop a `.tiny` file on Tiny, choose it with **Choose file**, or use **Restore original** from Explorer. Restore writes beside the archive and never overwrites an existing file; if the name is taken, Tiny adds a number such as `(1)`.
- **Open a .tiny file** restores a temporary copy and opens that copy with its associated app. It does not write the restored file beside the archive.

### Choose compression options

The default **Balanced** preset uses Brotli level 9 with a 22-bit window. In **Advanced**:

| Preset or method | What it does |
| --- | --- |
| Fast | Brotli level 4; lower compression work than Balanced |
| Balanced | Brotli level 9; default |
| Smallest | Brotli level 11; can take much longer |
| Store | Copies the file data without compressing it |
| Deflate | Zip-style lossless compression |
| Brotli | Lossless compression with adjustable level and window in Custom mode |

Other options:

- **Keep original artwork** adds a preview to the archive. This can increase its size.
- **Skip compression when it doesn't help** is on by default and stores data as-is when the compressed payload is not smaller.
- **Delete original afterwards** is off by default. When on, Tiny deletes the source only after the archive can be decoded to the recorded original byte count. Keep backups for important files.
- **Optimize JPEG photos and videos** is off by default. When enabled, Tiny can re-encode JPEG/JPEG and supported video files (`.mp4`, `.m4v`, `.mov`, `.wmv`, `.avi`, `.mkv`, `.webm`, `.3gp`). Video output is MP4, up to 1280×720. The Media quality slider changes the encoder quality/bitrate target; lower values can make smaller files with more visible quality loss. Unsupported media or files that do not get smaller stay lossless. Re-encoded videos restore as MP4.
- **Keep Tiny up to date** checks GitHub when the app opens and installs a newer release automatically. It is off by default. **Check for updates** starts a manual check.

### What a `.tiny` archive contains

Format version 2 starts with the `TINY` signature and stores the format version, compression method, original filename, original byte count, optional preview data, and the compressed or uncompressed payload. Version 1 archives are still readable and use Brotli. A `.tiny` file contains one file, not a directory tree.

The normal Store, Deflate, and Brotli modes preserve file contents losslessly. Media optimization is different: it replaces JPEG/video data with a re-encoded version and may reduce quality. The format records a byte count but does not include a cryptographic checksum or preserve filesystem attributes such as timestamps and access-control settings.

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

### Requirements

- Windows 10 version 2004 (build 19041) or later; Windows 11 is required for the compact context menu.
- .NET 8 SDK.
- Inno Setup 7 to build the installer.
- Internet access on the first build so NuGet can restore the Windows App SDK and Windows SDK Build Tools packages.

The project builds the app, the `IExplorerCommand` COM host, two sparse MSIX packages for Explorer integration, then bundles them into the setup program.

```powershell
git clone https://github.com/KianGamePro/Tiny.git
cd Tiny
.\build-installer.ps1
```

The installer is written to `Installer/Output/TinySetup.exe`. To publish only the app executable and dependencies:

```powershell
dotnet publish Tiny.csproj -c Release -r win-x64 -p:Platform=x64 -o publish
```

The installer currently targets x64 Windows. A local build creates or reuses a development signing certificate for the sparse context-menu packages. The certificate is separate from signing the installer executable. CI builds the app and runs the benchmark; release tags build and attach `TinySetup.exe` to a GitHub Release.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for compatibility and change guidelines. For bugs, include the Tiny version, Windows version, steps to reproduce, and relevant logs from `%LOCALAPPDATA%\Tiny`. Do not attach private files or personal data. Security issues should follow [SECURITY.md](SECURITY.md).

## Credits

- [Microsoft .NET](https://dotnet.microsoft.com/), [Windows App SDK / WinUI 3](https://learn.microsoft.com/windows/apps/windows-app-sdk/), and Windows SDK provide the app and Windows integration APIs.
- Brotli and Deflate implementations are provided by .NET's `System.IO.Compression` APIs.
- [Inno Setup](https://jrsoftware.org/isinfo.php) builds the Windows installer.
- GitHub Actions runs the Windows build, benchmark, and release workflows.

Tiny is maintained by Kian Azizi. The repository currently has no open-source license. Until a license is added, all rights to Tiny's original source and assets are reserved; do not assume the code can be redistributed or modified under an open-source license.
The app is builded with AI but tested but humans.
فاا=
فا
