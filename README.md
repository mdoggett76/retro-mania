# Retro Mania

A fast, modern Windows 11 front end for retro game emulators: it catalogues your own legally acquired ROMs,
fetches artwork and metadata, and launches each game in the best emulator for its platform
(RetroArch, standalone MAME, Dolphin, PCSX2, Amiga Forever and C64 Forever).

Built with C# on .NET 10 and Avalonia 12. Installs and updates itself from GitHub Releases with Velopack.

## Status

Phase 0 (foundations) complete: the Neon Arcade main window with sample data, a one-click installer, and background auto-update from GitHub Releases. Next: Phase 1, the library and RetroArch.

## Build and run

Requires the .NET 10 SDK (pinned in `global.json`) and, optionally, Visual Studio 2026 Community.

```powershell
dotnet run --project src/RetroMania.App
dotnet test RetroMania.slnx
```

Or open `RetroMania.slnx` in Visual Studio and press F5.

## Releases

Push a version tag (for example `git tag v0.0.2; git push origin v0.0.2`). GitHub Actions tests the app,
packages it with Velopack and publishes a GitHub Release with `RetroMania-win-Setup.exe` and delta update packages.
Installed copies check for updates in the background after the window opens.

While this repository is private, the in-app updater needs a GitHub token with read access to it,
supplied in the `RETROMANIA_GITHUB_TOKEN` environment variable.

## Layout

- `src/RetroMania.App`: the Avalonia app (MVVM with CommunityToolkit.Mvvm)
  - `Styles/`: the Neon Arcade palette and control styles
  - `Services/UpdateService.cs`: Velopack update checks against GitHub Releases
- `tests/RetroMania.Tests`: xUnit tests
- `.github/workflows`: CI on every push, Velopack release on version tags

## Licences

The Chakra Petch display font is under the SIL Open Font License (`src/RetroMania.App/Assets/Fonts/OFL.txt`).
Retro Mania ships no ROMs, BIOS files or commercial emulator software.
