# Contributing

1. Open an issue for a substantial change so its scope is clear.
2. Keep the `.tiny` reader compatible with files written by released versions. Add a format version when changing the archive layout.
3. Build the Windows app and Explorer handler, then run `dotnet run --project Tiny.Benchmarks -c Release` for compression changes.
4. Include benchmark input details and machine/runtime information when reporting performance.
5. Do not commit generated installers, MSIX files, certificates, test media, or personal settings.

Pull requests should describe the behavior change and how it was checked. The project currently has no selected open-source license.
