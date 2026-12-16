# Retro Mania

A fast, modern Windows 11 front end for retro game emulators: it catalogues your own legally acquired ROMs,
fetches artwork and metadata, and launches each game in the best emulator for its platform
(RetroArch, standalone MAME, Dolphin, PCSX2, Amiga Forever and C64 Forever).

Built with C# on .NET 10 and Avalonia 12. Installs and updates itself from GitHub Releases with Velopack.

## Status

Phase 1 (library and RetroArch):

- A SQLite game library with instant search, favourites, recently played and play time.
- ROM import that detects the platform from file contents, extension and folder, names games from RetroArch's libretro database, groups multi-disc sets, and can leave files in place (external disks are tracked by volume, so a new drive letter is fine) or copy or move them into a library folder.
- One-click launching in RetroArch with the right core, save states with screenshots, and optional save-on-exit and resume.
- Amiga Forever and C64 Forever RP9 packages launch in their own players.

Phase 2 (metadata, artwork and search):

- Box art, title screens and screenshots fetched in the background from libretro-thumbnails (no account needed), stored as WebP with 300 px grid thumbnails and loaded just in time as you scroll.
- Descriptions, genres, series and ratings from ScreenScraper and IGDB using each user's own account details, entered in Settings and stored encrypted with Windows DPAPI.
- Automatic categories (genre, series, decade, player count), filters above the grid, and your own tags on any game.

Phase 3 (emulators, BIOS, display and controllers) complete:

- Standalone Dolphin for GameCube and Wii and PCSX2 for PS2, with save states, falling back to RetroArch cores. Settings → Emulators finds installed copies or installs RetroArch, Dolphin and PCSX2 from their official download sites.
- A BIOS checklist built from libretro-database's System.dat. Point it at a folder and files are matched by MD5, whatever they're called, then copied where each emulator looks. BIOS files are never downloaded.
- Recommended display settings per platform (CRT shader for 240p systems, LCD grid for handhelds, whole-number scaling, run-ahead for 8 and 16-bit), changeable per game. They're passed to RetroArch for each launch only, so its own config is never changed.
- Controllers through SDL3: navigate the library with a pad, choose a controller per player, and hold Select + Start for a second to quit any emulator.

The app's own API credentials (IGDB, ScreenScraper developer) are compiled in at release time from GitHub Actions secrets (`RETROMANIA_IGDB_CLIENT_ID`, `RETROMANIA_IGDB_CLIENT_SECRET`, `RETROMANIA_SS_DEVID`, `RETROMANIA_SS_DEVPASSWORD`); see `build/AppCredentials.targets`. Local builds without them skip those sources.

Next: Phase 4, MAME and CHDs.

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

## Layout

- `src/RetroMania.App`: the Avalonia app (MVVM with CommunityToolkit.Mvvm)
  - `Styles/`: the Neon Arcade palette and control styles
  - `Services/UpdateService.cs`: Velopack update checks against GitHub Releases
  - `Views/`: main window, import wizard and settings
- `src/RetroMania.Core`: no UI code
  - `Data/`: the SQLite library (Dapper, FTS5 search, migrations)
  - `Import/`: ROM scanning, platform detection, libretro database reader, name parsing
  - `Library/`: data folder, library roots tracked by volume serial
  - `Emulators/`: RetroArch, Dolphin, PCSX2 and Amiga/C64 Forever launchers, display presets, emulator installer
  - `Bios/`: BIOS checklist and import by checksum
  - `Metadata/`: background scraper, libretro-thumbnails, ScreenScraper and IGDB clients, WebP image store
- `tests/RetroMania.Tests`: xUnit tests
- `.github/workflows`: CI on every push, Velopack release on version tags

## Licences

The Chakra Petch display font is under the SIL Open Font License (`src/RetroMania.App/Assets/Fonts/OFL.txt`).
Retro Mania ships no ROMs, BIOS files or commercial emulator software.
