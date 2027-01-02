# Retro Mania

A fast, modern Windows 11 front end for retro game emulators: it catalogues your own legally acquired ROMs,
fetches artwork and metadata, and launches each game in the best emulator for its platform
(RetroArch, standalone MAME, Dolphin, PCSX2, Amiga Forever and C64 Forever).

Built with C# on .NET 10 and Avalonia 12. Installs and updates itself from GitHub Releases with Velopack.

The code shared with the other Mania programs is a git submodule in `common`: run `git submodule update --init` after
cloning. Theme Mania's themes are read from the list it keeps for the Mania programs, so new ones appear by themselves.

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

Phase 3 (emulators, BIOS, display and controllers):

- Standalone Dolphin for GameCube and Wii and PCSX2 for PS2, with save states, falling back to RetroArch cores. Settings → Emulators finds installed copies or installs RetroArch, Dolphin and PCSX2 from their official download sites.
- A BIOS checklist built from libretro-database's System.dat. Point it at a folder and files are matched by MD5, whatever they're called, then copied where each emulator looks. BIOS files are never downloaded.
- Recommended display settings per platform (CRT shader for 240p systems, LCD grid for handhelds, whole-number scaling, run-ahead for 8 and 16-bit), changeable per game. They're passed to RetroArch for each launch only, so its own config is never changed.
- Controllers through SDL3: navigate the library with a pad, choose a controller per player, and hold Select + Start for a second to quit any emulator.

The app's own API credentials (IGDB, ScreenScraper developer) are compiled in at release time from GitHub Actions secrets (`RETROMANIA_IGDB_CLIENT_ID`, `RETROMANIA_IGDB_CLIENT_SECRET`, `RETROMANIA_SS_DEVID`, `RETROMANIA_SS_DEVPASSWORD`); see `build/AppCredentials.targets`. Local builds without them skip those sources.

Phase 4 (MAME and CHDs) complete:

- Arcade games run in standalone MAME on the monitor Retro Mania is on, with a CRT shader (MAME's BGFX chains), cabinet artwork, rotation and save states, all set per launch so `mame.ini` is never changed. Settings → Emulators can also install MAME from mamedev's GitHub releases.
- Import Games → Arcade (MAME) finds folders of MAME sets, reads MAME's own machine list (`mame -listxml`) and catver.ini (from AntoPISA/MAME_SupportFiles), checks every set by CRC across parent, BIOS and device sets (merged, split and non-merged all work) and CHDs by folder, then adds the arcade games to the library.
- Filters hide what isn't an arcade game (consoles, computers, devices), fruit machines, mechanical games, mahjong, adult games, games that don't work and incomplete sets, and show one version of each game, preferring a working World or US release.
- When MAME is updated, or a newer MAME is out, the status bar and Settings say so, and checking the sets again refreshes the library. Retro Mania never downloads ROM sets or CHDs.

Phase 5 (version 1.0):

- Big Screen: a full-screen view for playing on a TV with a controller. The selected game's artwork fills the top of the screen with shelves of games below (Continue playing, Favourites, Best rated, Recently added, then a shelf per platform or genre). LB and RB change tab, A plays, X shows details and save states, Y adds a favourite, Start opens the menu. Open it with F11, the pad's View button or the sidebar, start in it with Settings → Emulators → "Start in Big Screen", or run `RetroMania.exe --bigscreen`.
- A list view next to the covers: a table of title, platform, year, publisher, genre, players, play time and last played, sorted by clicking a column. Handy for thousands of arcade games.
- Settings → Emulators has "Check for a new version" for MAME, so you can check again at any time as well as the daily check.
- The published app is precompiled (ReadyToRun), so it opens about 40% faster.

Version 1.1:

- Only one copy of Retro Mania runs at a time: opening it again brings the open window to the front.
- The Desktop and Start menu shortcuts are checked after every update, and put back or repaired if an update lost them.
- `RetroMania-Install.exe` on each release asks where to install the app (built with Inno Setup from `build/installer/RetroMania.iss`, wrapping Velopack's Setup.exe). Program Files is refused because Velopack can't update there. `RetroMania-win-Setup.exe` still installs straight to the default folder.

Version 1.2:

- The library can live inside the install folder: if the install folder has a `Library` folder, Retro Mania keeps everything there (database, artwork, BIOS, save states, emulators it installed). Updates leave it alone, and uninstalling moves it out beside the install folder as `Retro Mania Library` rather than deleting it.

Version 1.3:

- Settings > Administration has a "Destructive, Use with Caution" section with **Reset Retro Mania**. After a confirmation it empties the library and puts every setting back to its default, then restarts and lists what is still on the PC and where: copied games, downloaded artwork and videos, BIOS files, save states, emulators Retro Mania installed, and the user's own game folders. None of those are deleted.

Version 1.4:

- Settings > Administration has **Back up library** and **Restore library** for moving to a new PC. A backup is a small zip with the games list, favourites, play history, categories and settings (no passwords), plus "How to restore" instructions that list the game folders and library folders (artwork, BIOS, save states, emulators) to copy by hand. A restore asks first, restarts, fixes paths for the new PC, matches game folders to the new PC's drives (also for files copied later), and lists anything still missing.

Version 1.5:

- An animated splash screen (a small software 3D scene: neon grid, striped sun, starfield and a spinning lit cube) shows while Retro Mania starts. Its status line shows the version and the update check ("Latest version already installed", or "Updating to version x.y.z" with a percentage, after which it restarts into the new version), then each loading step. With no internet the check gives up after 10 seconds and loading carries on.

Version 1.6:

- Start-up checks on the splash screen: the library database (SQLite integrity check, search index, leftover rows), Retro Mania's updater, an emulator and RetroArch core for every platform that has games, required BIOS files, game folder drives and free disk space. A damaged database offers the daily safety copy (or an empty library) and keeps the damaged file. Results are listed in Settings > Administration with "Run the checks again"; anything needing attention is flagged in the status bar.

Version 1.7:

- Bezels from [The Bezel Project](https://github.com/thebezelproject/BezelProject) around RetroArch games on 26 platforms. Settings > Bezels chooses game artwork or console artwork, and whether a game without its own bezel uses the console's. A game's bezel is downloaded the first time it is played (matched by No-Intro/Redump name, file name, then title and region) and kept in the library's `bezels` folder; each game's settings can turn its bezel off. Nothing is bundled with Retro Mania.

Version 1.8:

- Pictures of each console and computer beside its name in the sidebar. Picking a machine shows a panel above its games with the years it was made, who created it, how many games were released, how many are in your library, and a short description, with a link to read more. The photos come from Wikimedia Commons (mostly Evan Amos's public-domain photos) and the descriptions from Wikipedia; both download once into the library's `machines` folder. "Hide machine info" folds the panel away.

Version 1.9:

- Your own artwork and video collection is used before any website. Copy it into the `Media Library` folder inside the library (one folder per machine, then one per kind, such as `SNES\Box - Front` or `Videos\SNES`), or add the folders where it already lives in Settings > Artwork and info. Files match games by No-Intro/Redump name, ROM file name, then title. Pictures are copied into Retro Mania's artwork; videos play from where they are ("Watch video" on a game). ScreenScraper is only asked for what is still missing, which saves its daily quota.
- Choose which kinds of artwork and video to fetch (box art front and back, title screens, screenshots, logos, fan art, video snaps) when importing ROMs or in Settings.
- "Use my folders now" fills in artwork and videos for games already in the library, without going online.

Version 1.10:

- ScreenScraper's developer access is built in. It adds descriptions, genres, box backs, logos, fan art and video snaps (MP4, kept in the library's `media` folder) for what your own folders and libretro-thumbnails don't have. Games looked up before now are queued again once for the kinds they're missing; ScreenScraper's daily quota spreads big libraries over several days.

Version 1.11:

- Video snaps play inside Retro Mania, in the game panel and in Big Screen: half a second after a game is picked, on a loop, muted until "Video sound on" is pressed. They stop while a game is being played. Playback uses the VLC engine (LibVLCSharp, LGPL), trimmed to the parts video snaps need.

Version 1.12:

- Reads LaunchBox's image folders as they are: `<Machine>\<Kind>\<Region>\Title-01.png`, with "Box - Front", "Box - Back", "Clear Logo", "Screenshot - Game Title", "Screenshot - Gameplay" and "Fanart - Background". The region folder counts towards the preferred region, and real box scans are preferred over LaunchBox's reconstructed ones.

Version 1.13:

- Import C64 Dreams from the Import window: choose the folder it was downloaded to (the .7z files as published, or an unpacked copy). Retro Mania unpacks the games, the collection's own RetroArch and its tools into `Library\Collections\C64 Dreams`, applies any hotfix, and adds the games under Commodore 64 with the collection's info, artwork and a "C64 Dreams" tag. Games start with the collection's own scripts, so its per-game joystick, drive and cropping settings, manuals and music all work. Unpacking the .7z files needs 7-Zip.

Version 1.13.1:

- The machine's picture and information sit in a column on the right, beside the game list, instead of above the game panel. The column scrolls, so the whole description shows.

Version 1.13.2:

- Retro Mania opens on the first machine in the library, with its details beside the games.
- The list view has a small cover at the start of each row, no taller than the row. Long titles are cut short instead of running into the next column.

Version 1.14:

- eXoDOS import: Import ROMs > Import eXoDOS… sets up the eXo project's DOS collection (about 7,700 games) in the library under a new MS-DOS machine, with its info, artwork, videos and the DOSBox build and settings chosen for each game.
- Works with the full download (the game files can be copied or moved into the library, or left where they are) and with eXoDOS Lite, where each game is downloaded from the eXoDOS torrent the first time it is played, with progress in the status line.
- Games are unpacked the first time they are played, without eXoDOS's questions.

Version 1.14.1:

- Ctrl+Shift+Q closes the running game from the keyboard in any emulator, as holding Select and Start does on a controller.
- C64 Dreams: the collection's Antimicro folder is now unpacked too, so games no longer show a Controller.exe error. Importing C64 Dreams again adds it to an existing install.

Version 1.15:

- PC game stores: games from Steam, the Xbox app (PC Game Pass included), Epic Games, the EA app and Ubisoft Connect appear in their own Stores section in the sidebar, below the machines. A store shows once it has a game.
- Retro Mania looks at the stores each time it starts, and from Settings > Stores. Games are never removed: one that is uninstalled is tagged "Not installed", and Play then opens the store to install it.
- Play starts a game through its store's app, so sign-in, updates and cloud saves work as usual. Play time is recorded and Ctrl+Shift+Q closes the game.
- Steam: with your own free Steam Web API key (Settings > Stores) every game you own is listed, with Steam's play time, using Steam's published Web API. Details and artwork come from Steam itself.
- Xbox, Epic, EA and Ubisoft publish no way to read an account's games, so the games installed on the PC are listed. Their details and artwork come from IGDB.

Version 1.15.1:

- Settings > Stores has a row for each store with a switch to use it or not. A store that isn't installed says so and has a button that opens its download page.

Version 1.16:

- The sidebar can be made wider or narrower by dragging its right-hand edge, and remembers its width.
- Platforms and Stores fold away with the arrow beside their heading. Under Platforms, machines are grouped by maker (Nintendo, Sega, Sony, Atari, Commodore, Microsoft and so on), and each maker folds away too. Only makers with games show. Folded groups stay folded.
- Home is now called All, and sits first under Platforms, beside Arcade.
- The sort order and the covers or list choice sit at the right of the filters row, above the games.
- Settings > Artwork and info: a Test login button for ScreenScraper; the IGDB card is gone.
- Cancel downloads stops looking up artwork and info. Nothing more is downloaded until you scan, press "Look up artwork and info again" on a game, or import new games (only those are looked up).
- Scan for artwork covers the whole library or one machine or store, such as Steam or Nintendo 64, and can also look again at games that already have artwork.

Version 1.17:

- RetroAchievements: add your RetroAchievements username and web API key in Settings > Achievements and press Test. A game that has achievements then shows a RetroAchievements box beside the games, with the achievements and their badges, which ones you've earned and when, your progress and award (beaten, mastered), how many people play it and how rare each achievement is, and the game's developer, publisher, genre and release date. Details your library is missing are filled in.
- Games are found on RetroAchievements by the same file fingerprint RetroArch uses (copier headers left out, Nintendo 64 byte orders evened out), so the box says whether your copy is a version that unlocks achievements. Disc games and computers are found by name.
- When both are there, tabs switch the right-hand column between the game's achievements and the machine.
- Optional: Retro Mania can sign RetroArch in to your account when it starts a game, so achievements pop up as you play, with or without hardcore mode.

Version 1.18:

- Intelligent Game Lists, under Recently played: describe the games you want, such as "driving games where I get to shoot people, but not on the Sega Genesis", and an AI turns it into a list. Make as many lists as you like and switch between them; each shows what it looks for (machines, genres, words, years, players) and can be edited or deleted.
- Lists stay up to date: the AI is asked once, and Retro Mania checks the list's rules against your library itself, so games you add later appear in every list they match.
- Choose the AI in Settings > Game lists: Ollama, free and running on your own PC (Settings can download its model), or Claude, signing in with a Claude Console account or using an API key.

Version 1.19:

- Duplicate games, in Settings > Library: finds copies of the same game on the same machine (other regions, revisions, alternate and bad dumps, betas, hacks) and keeps the best one, a verified dump in your preferred region. Choose to keep one copy per region or one in total, look across the whole library or one machine, and see what would go before removing anything. Favourites and games you've played always stay.
- Removed copies leave the library but stay on your drive; later imports skip them, and one button brings them all back.
- Optionally, duplicates are removed automatically after every import.
- GoodTools names are read properly: "DuckTales (U) [Hack (2009)]" is DuckTales from the USA, not "DuckTales]" from "U". Games already in the library are fixed once when Retro Mania starts.

Version 1.19.1:

- Intelligent Game Lists with Claude: fixed "property 'maxItems' is not supported", which stopped every Claude list.
- The AI is told which machines "8-bit", "16-bit" and "32-bit" mean.

Version 1.20:

- Retro Remakes, a new section under Intelligent Game Lists: search about 1,100 free remakes and clones of old games that run on Windows, by their own name or the game they remake ("Transport Tycoon" finds OpenTTD). The list comes from Open Source Game Clones (osgameclones.com, CC BY 4.0) and is fetched again each week.
- Install: where a remake has a Windows download as a zip or 7z, Retro Mania says where it comes from, downloads it, checks it against its published fingerprint when there is one, and unpacks it into the library's Remakes folder. Install recipes come from the Scoop games collection, and otherwise from the project's own GitHub releases. Installers and scripts are never run.
- Installed remakes are games like any other: they play, time their play, take favourites and tags, get artwork, and appear in searches and Intelligent Game Lists. Uninstall removes them again.
- For remakes with no ready download, Project page opens the project's site, and "Add a remake I downloaded" takes a zip, a 7z or the game's own program.
- Remakes that need files from the original game say so.

Version 1.21:

- Search Retro Remakes (the page's new name) fills the screen and lists every remake from A to Z, with All, A to Z and 0-9 filters above the list. A search keeps its best matches first.
- Installed remakes have their own Retro Remakes group in the sidebar, between Platforms and Stores, and open like a machine or a store.
- Import ROMs, Settings and Big Screen moved to a menu at the top right, beside the window buttons.
- The sidebar can be unpinned with the pin at the top left: it slides away to give the games the whole window, and comes back when the pointer reaches the left edge. Pinned is the default.
- The Platforms, Retro Remakes and Stores headings stand out more.
- Fixed: long "Remake of" lines ran under the Install button, web markup showed in some notes, and Clear filters sat under the sort order in a narrow window.

Version 1.22:

- Import Games, at the top right, is now a menu with a screen for each job: Import ROMs (ROM files, and remakes you downloaded yourself), Import MAME, Import C64 Dreams and Import eXoDOS.
- The makers under Platforms (Nintendo, Sega and the rest) each have a panel with the maker's logo, downloaded once from Wikimedia Commons.
- The All row shows how many games are in the library.
- Settings lists its sections down the left instead of along the top.

Version 1.22.1:

- Settings, the import screens and the other windows have a dark title bar that matches the app, instead of the Windows accent colour.
- The Import Games button no longer has a plus sign.

Version 1.23:

- The Import Games drop-down menu is in the app's colours.
- Search Retro Remakes can browse itch.io: free Windows games tagged remake, demake, fan game or retro, by popular, top rated or newest. itch.io doesn't let other apps search it or download from it, so a game opens on its own page; download it there and add it with Import ROMs.
- An installed remake has a Check for update button. A newer version is put over the one installed, so saves kept in the game's folder stay.
- Import C64 Dreams and Import eXoDOS can also import the magazines and books that come with them (C64 Dreams' Magazine Module; eXoDOS's catalogue and manual, and its Media Pack if you have it). They appear in a new Magazines & Books section above Stores.
- Scanned magazines (.cbz) open in Retro Mania's own reader, which remembers the page you were on. PDFs open in your PC's PDF reader.

Version 1.23.1:

- Import eXoDOS reads the eXoDOS Media Pack. Tick the magazines and books and choose the folder that holds the pack (or the eXoDOS folder with the Media Pack folder inside): its books, catalogues and magazines, about 117 GB of PDFs, are unpacked into the library with their titles, dates, notes and covers. The pack's disk magazines, soundtracks and videos are not imported.

Version 1.24:

- Import eXoDOS has a tick for each part of the Media Pack: Magazines, Books, Catalogs and Soundtracks. Only the ticked parts are unpacked, and a later import adds any part left out before. The pack's zips are found in eXoDOS's own Content folder, where its setup expects them, or wherever the pack was downloaded.
- Soundtracks: the Media Pack's 126 albums are unpacked and appear on a Soundtracks shelf. Play opens Retro Mania's music player, with the track list, cover, pause, previous and next.
- The sidebar group for magazines, books and soundtracks is called Extras.

Version 1.25:

- Groundwork for custom themes. Nothing looks different yet. A theme is a folder with one settings file: colours, fonts, where each pane sits and each pane's options. Every screen now reads its colours and fonts live, so a theme can change them while the app runs, and the main window is built from five panes (navigation, featured game, games, info, title bar) docked in the order the theme gives. Three themes are built in (Neon Arcade, Deep Sea, Ember); choosing and editing themes comes next.

Version 1.25.1:

- Soundtracks play with sound. Windows keeps one mute switch for the whole app, and the muted video previews left it on, so albums played silently. The music player now turns it off as each track starts, and video previews pause while an album plays.
- Themes groundwork: a theme can place each pane freely on a grid over the window. Nothing to see yet.

Version 1.26:

- Themes tab in Settings: pick a theme, see a preview, use it, export it to a file, import one, or delete your own. Three themes come built in. `--default-theme` on the command line brings the default look back.
- Theme editor: it works on the main window itself. Drag a pane to move it and drag its edge to resize it; change colours, single shades and fonts and see them at once; undo and redo the last 10 steps. A new theme starts from a blank canvas or from an existing theme.
- Describe a design to the AI inside the editor ("a warm 1980s arcade look with the navigation along the top"), then keep asking to adjust it. It uses the AI chosen in Settings, Game lists.
- Panes come in shapes to suit where they are put: navigation as a row along the top or bottom, the featured game stacked when narrow, machine info side by side when wide and short.
- Any pane along an edge of the window has a pin, and slides away when unpinned. Its neighbours take the space.
- Big Screen can have colours, fonts and a layout of its own in a theme, edited on a preview in the editor.
- The featured game pane can show the screenshot alone or the box art alone, and can leave out save states. A theme can have a background picture.

Version 1.27:

- Theme editor in one window: the editor is a panel down the right of the main window, with a bar across the top to move the window by. The window widens to make room and goes back afterwards.
- New splash screen: a chequered plain rushing past under a bright sky with bushes on the horizon, and a bigger cube that tumbles both ways with a picture on each of its six faces.
- New app icon, and a pixel-art Retro Mania logo on the splash screen, the navigation pane and Big Screen.

Version 1.28:

- Search covers the whole library: every machine's games, store games and installed remakes, whichever page is open. A filter button beside the box picks what to look in (retro games, store games, remakes, extras), and the genre, decade and player filters follow what the search found.
- Catalogs and videos from the eXoDOS media pack are imported as extras alongside magazines, books and soundtracks.
- Summary: a new screen between Import Games and Settings with charts of time played, most played games, favourite genres and machines, and RetroAchievements earned, for all time or a chosen year and month.
- Before a remake starts, Retro Mania checks the files its program needs and says what is missing, with a link to get it, instead of Windows showing an error box per file.
- Similar Games: the game info box shows up to three similar games with their artwork; clicking one opens it.
- A tidier game info box: icon buttons for favourite, game settings and "look up media and game info", a speaker button on the video, and the emulator and file name along the top of the picture.
- Gaming Ideas on the Intelligent Game Lists page: games you haven't played, picked from what you play most, with a choice of how many. The lists panel now sits above the game info.
- On the Intelligent Game Lists page the machine info box follows the highlighted game.
- Search Retro Remakes can be ordered by newest or recently updated, shows those dates, and has filters for kind, game files needed, state of development, players and "ready to install".

Version 1.29:

- Resume where you left off: Retro Mania reopens on the page that was showing when it was closed.
- Store games do more: games you own but haven't installed are listed and can be installed from Retro Mania, and each store game has a menu of what its store allows (update or verify, open its store page, news, achievements and more).
- Xbox: subscribers can switch on a list of the PC Game Pass games, ready to install.
- GOG is a store: installed games, the games on your account from GOG Galaxy, and GOG's own details and artwork.
- More AI engines for Intelligent Game Lists and the theme designer: OpenAI, Google Gemini, OpenRouter, and any OpenAI-compatible service or local program, beside Ollama and Claude. Every engine's model is picked from a list with a line on its pros and cons, and has a check of its login details. When Ollama isn't on the PC, Retro Mania can install it into its own folder.
- The number of games on the Intelligent Game Lists page applies to saved lists as well as Gaming Ideas, with an All choice.
- A setup wizard on the first launch: library, emulators, artwork and info, stores, AI engine, achievements and bezels. It can be run again from Settings > Administration.
- The library can be moved to another folder or drive, games and all, from Settings > Library. The old copy is kept until you choose to delete it.
- Settings tidy-up: the Game lists tab is now AI Engine and the Arcade tab has gone (MAME is set up from Import Games); a missing emulator has a link to its download page; Amiga Forever and C64 Forever can be scanned for again; each machine missing its BIOS has its own Add button; a store that isn't installed is switched off; bezels download when games are imported.
- Also on: when the same game is in the library on other machines, the game info shows each version's artwork, and a click goes to that version.

Version 2.0:

- Modern Retro Games replaces Retro Remakes, because most of what it finds are new games for old machines. Find Modern Retro Games lists itch.io by platform (35 machines) and release year, both as tick lists, with a free text filter, itch.io's Popular, Top rated and Newest orders, and sortable Name, Platform, Released, Updated and Price columns. The remakes catalogue gains a Years listed tick list.
- Import a retro game: a game downloaded or bought for an old machine is copied into the library, filed under its machine so it starts in that machine's emulator, and marked as modern retro. Import a Windows game adds a zip, 7z or program of any Windows game.
- Windows games, remakes included, are listed under Platforms, Microsoft, Windows. Every games page has a Modern retro only filter.
- Edit a game by hand from a pencil button on the game info card: name, year, publisher, developer, genre, players and description, and its cover, screenshot, title screen and video. Later look-ups leave hand edits alone, and they can be undone.
- A Missing media or info filter on every games page singles out games with no picture or video, or no description.
- Several games can be picked with Ctrl and Shift in the covers and list views. Delete removes them from the library only, or deletes their files (to the Recycle Bin) and media too.
- A right-click menu on each game: Lookup Media and Game Info, Game Settings, Edit and Delete.
- Remove duplicates asks which copy to keep when a game came from two sources (C64 Dreams, C64 Forever, Amiga Forever or your own import), with the answer usable for the other games from the same sources. Such copies are never removed automatically.
- Also on reads a degree sign as the word and Roman numerals as digits, so 720° finds 720 Degrees.
- Ten built-in themes with varied pane layouts, and a simpler Themes list: the name, a padlock on built-in themes and the one in use.
- Games with no cover show a still of the splash scene, with six different turns of the cube.
- Fixes: placeholder lines no longer show behind covers after a filter change; a store's empty Not installed page says why; closing Settings reads the stores again, so a store or Game Pass switched on shows its games.

Version 2.0.1:

- Picked games stand out: a colour wash, a thicker border, a tick badge and a tinted name in the covers view, and the whole row filled in the list view.
- The missing filter is two tick boxes: Missing media (no picture or video at all) and Missing info (no description). Ticking both shows games missing both.

Version 2.0.2:

- Right-click a row in the sidebar for what can be done with its games: All, a maker such as Nintendo, a machine, a store, or the Platforms and Stores headings. Lookup Missing Media and Game Info, Lookup Media and Game Info for all games, Show games missing media, Show games missing info, Import ROMs, and reading the stores again. Find Modern Retro Games offers Refresh the catalogue. Only what fits the row is listed.

Version 2.0.3:

- Remove duplicates is on the sidebar right-click menu for All, a maker and a machine. It says what it found and asks before removing, uses the region choices saved in Settings, and asks which copy to keep for games that came from two sources.

Version 2.0.4:

- Amiga games are flagged OCS/ECS or AGA, from the tag in the file name or the machine an Amiga Forever package names. The game card and tiles show it, and the Amiga page has a chipset filter. Games already in the library are worked out at the next start.
- Remove duplicates joins games that were listed once for each disk into one entry with all its disks; no files are removed. Imports keep such disks together, including disks with names such as Boot Disk or Hi-Res Disk.
- Amiga CD32: a disc whose music tracks are MP3 files now plays its music (the tracks are unpacked to WAV on first launch), and the controller is always a CD32 pad, so Start is Play.
- A downloaded game whose disc file has an everyday name such as data or game is named after the download, and gets a folder of its own.
- When the filters don't fit on one line, the drop-downs run in a row above the sort buttons, no longer in a narrow column.

Version 2.1.0:

- Virtual Assistant: a chat button at the bottom right of the window opens a panel where you ask about your own collection in plain words ("which platform games haven't I played yet?"). The AI engine turns the question into search rules and Retro Mania finds the games, so every game in an answer is one you have; a click goes to it. A click outside the panel closes it.
- Game Companion: a panel with a game's controls on an Xbox-style pad, how games on its machine start, your own notes and its manual. It opens from the game card, and over a running game with View + Y on the pad or Ctrl+Shift+H. "Find manual online" fetches the game's manual from the retrokit manuals library on the Internet Archive, one PDF at a time.
- Smart Fix: scans the whole library for games split across disks, duplicate copies, games with no info or artwork, files that are gone, and machines missing an emulator or BIOS file, and fixes the ones you tick. No fix deletes a file.
- Journeys: guided tours through games you own. Say what a journey is about and the AI plans the stops in order from your library; a stop is ticked once its game has been played.
- Version Compare: "Compare" beside Also On shows every version of a game you have side by side, with the differences marked.
- Year in Review: a button on Summary draws what you played in a year or month as a picture to save and share.
- Intelligent Game Lists opens on two clear choices, Gaming Ideas and Build a List.
- Games nothing was found for get a description and cover from Wikipedia where it has them. Every description and picture is labelled with where it came from, the games databases always come first, and Settings chooses which sources are used.
- AI assisted image and info generation (OpenAI or Google Gemini only, off by default): the AI tidies a description found elsewhere and paints a cover when no source has one, both labelled AI.
- Importing a single ROM from a file and importing a Windows game are in the Import Games menu.

Version 2.1.1:

- AI assisted image and info generation is two switches. Info works with every AI engine, Claude and Ollama included: the AI tidies a description found elsewhere. Covers still need OpenAI or Google Gemini, since the other engines write text only.

Version 2.2.0:

- Five more emulators, each with Install, Find, Browse and Open in Settings, Emulators: RPCS3 for PlayStation 3, xemu for the original Xbox, Xenia Canary for Xbox 360, Cemu for Wii U and Azahar for Nintendo 3DS. Each needs its own first-time set-up (firmware, BIOS or keys), which its row explains. An unpacked PS3, Wii U or Xbox 360 game folder is listed as one game.
- 25 more machines through RetroArch: PlayStation Portable, PC Engine CD, Neo Geo Pocket, Neo Geo Pocket Color, Neo Geo CD, WonderSwan, WonderSwan Color, Virtual Boy, Pokémon Mini, SG-1000, Atari 5200, 7800, 8-bit and ST, ColecoVision, Intellivision, Vectrex, Odyssey 2, Channel F, 3DO, MSX, ZX Spectrum, Amstrad CPC, VIC-20 and X68000, with artwork look-up, machine facts, BIOS checks, bezels and screen presets. SuperGrafx games load under PC Engine.
- Home computers share file types, so a folder named for a machine decides which machine a .tap, .dsk or .rom belongs to.
- Arcade bezels for MAME: a game's bezel is fetched from The Bezel Project the first time it is played, and Settings, Bezels can download them all.

Version 2.2.1:

- Installing RetroArch, MAME or RPCS3 unpacks in seconds. Before, unpacking RetroArch could take hours and looked stuck.

Version 2.2.2:

- Uninstalling keeps your files. The library and any other folder kept inside the install folder are moved to a "kept files" folder beside it before the program is removed, so the uninstall takes seconds. If a folder is in use, the uninstall stops before deleting anything and says which folder to close.

Version 2.2.3:

- Each store in the sidebar has two pages, Installed and Available, each with its own count. The installed filter is gone.
- "All" is now SHOW ALL INSTALLED GAMES, above Platforms. It leaves out store games that are not on this PC.
- The games that come with Amiga Forever and C64 Forever are added when the programs are found, in the setup wizard and with Scan again in Settings.
- Arcade bezels download by themselves after MAME games are imported.
- The new Epic Games launcher is found.

Version 2.2.4:

- Add folder on the Import ROMs and Arcade screens takes several folders at once: hold Ctrl or Shift in the folder window, then press Select Folder.

Version 2.2.5:

- Click "Fetching artwork and game info" at the bottom right for a small window that shows the games being looked up now, how many are left on each platform, the arcade bezel download when it is running, and the totals so far. It updates while open and closes when you click anywhere else.

Version 2.2.6:

- A game you have on several machines, or more than once on one machine, shows once in the game lists. Its tile says how many versions there are.
- A Switch version button in the game information lists every version by platform, region and source. Picking one changes the information shown, and Play starts that version.
- The list view's column is headed Platform(s) and names every platform the game is on.
- Also on now finds games whose names start with a mark, such as 'Nam 1965-1975.

Version 2.3.0:

- Only the game list can be pinned. It is always down the left of the window in every theme, with its pin at its top right. Unpinned, a narrow bar with the logo on its side stands in its place; move the pointer over it to slide the list out.
- The other panes no longer have pins.
- A theme arranges the main display only: the menu bar, game information, games and machine info. Themes you made before are converted when they load, and four of the built-in themes were redrawn.
- The game information keeps its buttons clear of the save states and similar games when the window is made narrower.
- The description's tooltip shows the whole description.

Version 2.3.1:

- The unpinned game list slides in and out instead of appearing at once.
- Its pin stays at the top right of the list and moves with it, so it is easy to pin the list again. The list stays out for as long as the pointer is anywhere over it.

Version 2.3.2:

- A new Retro Mania logo in the Mania lettering, yellow at the top to red at the bottom, on the splash screen, the game list and Big Screen.
- A new app icon: R and M in white with a black border, on a square that runs from yellow at the top left to red at the bottom right.

Version 2.3.3:

- The app icon shows the R and the M side by side on one line, in the middle of the square.

Version 2.3.4:

- The app icon has rounded corners.

Version 2.4.0:

- Themes: the list has two tabs. Original holds the themes Retro Mania has always had and your own. Theme Mania holds ten new ones that match the desktop themes of Theme Mania: Reactor, Aqua, Aurora, Flight, Frontier, Glacial, Jungle, Lava, Nightmare and Shipwrecked.
- Artwork and info: two lists, one for media and one for game info, of where to look: local library (media only), ScreenScraper / IGDB, web search and AI. Tick the sources to use and drag them into order. A higher source wins, and replaces what a lower one gave when a game is looked up again.
- AI Engine: a separate engine can be chosen for the Retro Mania AI engine, for game info and for media. Only engines that can do a job are offered for it, and each engine chosen gets a card for its login details.
- Claude: Opus 5.6 (the default) and Sonnet 5.6 are offered.

Version 2.4.1:

- Themes: the Theme Mania tab's name is no longer cut off.

Version 2.4.2:

- Import MAME: "Hide fruit machines and casino" now also hides the casino games MAME's category list files under Gambling, and medal games. "Hide consoles, computers and devices" now also hides musical instruments, music and DVD players and similar. Press "Check sets and update library" again to apply it.
- Import MAME: arcade games that were hidden by mistake are shown again, such as Shanghai, card games, and puzzle, shooter and sports games filed as "Misc.".

Version 2.4.3:

- Import MAME: after a check, a list of the CHDs your games are missing, each as the folder and file MAME expects. The list can be copied or saved.
- Import MAME: "Add CHDs from a folder" takes only the missing CHDs from a folder you have, checks each is the version your MAME needs, copies it into place and checks your sets again. Retro Mania does not download CHDs.
- Arcade: a "Needs a CHD" filter shows only the games that load a CHD. Check your sets once more to mark the games already in your library.

Version 2.4.4:

- Import MAME: the Missing CHDs list says how many more CHDs are for other versions of games you already have, and a tick box adds them to the list.

Version 2.4.5:

- AI Engine: "Search the web for games nothing else knows". With Claude or OpenAI as the game info engine, a game no other source has a description for is looked up on the web by the AI, which writes a few sentences from the pages it finds and nothing when it finds none about the game. Off until you tick it, with a limit on how many games it searches for, since each search is paid for.
- AI covers and descriptions: one picture the service refuses, or is too slow to make, no longer stops the AI for every game after it. A busy service is waited for and asked again.

Version 2.4.6:

- The machine box now follows the highlighted game on SHOW ALL INSTALLED GAMES, favourites, recently played and search results, as it already did on game lists. With it come the Machine and Achievements tabs beside the game.

Version 3.0.0:

- Continue where I left off: one button, on the desktop and in Big Screen, for the game played last, from its newest save.
- Weekly challenges: four a week drawn from what you play, on the Summary screen and in the Big Screen menu.
- Play with a friend: host or join a RetroArch game over the network, from a game's right-click menu and from Big Screen.
- Sync: save states, RetroArch saves and play history kept the same on every PC through a shared folder (Settings, Administration).
- Game Companion: show the AI a picture of the game and ask what to do, with an AI that can see pictures.
- Voice for the Virtual Assistant: speak a question and hear the answer, with Windows speech or the AI voice (OpenAI). Chosen in Settings, AI Engine.
- Setup with a controller: the setup wizard, Settings and their questions can be worked with a pad alone.
- Virtual Assistant: follow-up questions build on the ones before; Enter asks the question instead of playing a game.
- Big Screen: installed games only, versions joined into one tile, Game Lists and Journeys tabs, the Virtual Assistant, achievements and games like this.
- Themes: a light theme (Daylight), a theme of its own for a machine, and five more Theme Mania themes (Carnival, Eclipse, Jurassic, Lightning, Mountains). Words on accent colours are dark on light and light on dark in every theme.
- AI Engine: a count of what each AI job has used this month.
- Arcade: a game with two or three screens shows them all inside its bezel; Import MAME lists the sound sample sets your games need and MAME lacks, and adds them from a folder of your own.
- Similar games take descriptions into account; downloads cancelled in one session carry on the next time Retro Mania starts; a clearer message when Ollama is too slow.

Version 3.0.1:

- Settings has Save and Cancel instead of Done and the cross: only Save keeps what was typed and ticked. The window is moved by dragging its heading.
- AI Engine: the listening model, speaking model, voice and picture model are drop-downs, filled from what the service offers your key.
- Themes: the buttons for a machine's theme wrap to the next line instead of running off the card.

Version 3.0.2:

- Version Compare: rows where the versions differ are shaded, and what differs from the version showing now is in colour. The scroll bars no longer run over the table.

Version 3.0.3:

- Enter in the search box searches for what was typed instead of playing the game on the card. The filter box on Find modern retro games no longer starts a game either.

Version 3.1.0:

- Search: the button in the search box has a new "Search in" group, to choose which details a search reads: title, series, developer, publisher and genre. All are on to start with.
- While a search is showing, the game card has a "Found in" line that says which details the words were found in, such as "Developer: Team Shinobi".
- The filters that belong to one machine (Needs a CHD on Arcade, the chipset list on Amiga) are put away while a search is showing.
- The window no longer freezes for several seconds just after it opens: the video player now starts in the background, behind the splash screen.

Version 3.1.1:

- While search results show, no row in the bar on the left is highlighted, and clicking the row you were on (Arcade, say) leaves the search and shows that row's games again.
- Intelligent lists are much faster to work out on a large library, and the count reads "Finding games…" while one is being worked out.
- A list can ask for well-rated games: "high rated", "best" or "acclaimed" now become a minimum review rating. Games with no rating yet are left out of such a list.
- The Intelligent Game Lists panel is much shorter, so more games fit on the screen. A list's rules show when the new Rules box is ticked.

Version 3.1.2:

- Intelligent Game Lists: in any theme with the game info along the top, the Gaming Ideas and Build a List panel now sits above the game info, with the games below.

Version 3.2.0:

- Virtual Assistant: say what is wrong with a game, or how you'd like it to look ("Crazy Taxi 2 runs too fast with no sound", "this looks blurry, I'd like scanlines"). It checks how the game is set up and offers a fix, with anything it can't change itself listed as steps for you. Name no game and it offers the one on the card and the ones you played last. A fix can be applied to the one game, to all of its machine's games, or to every RetroArch game, and each has an Undo.
- RetroArch games have sound, and run at the right speed, when the Windows sound device is set to surround (as virtual-surround headset software sets it). Before, they were silent and ran as fast as the screen refreshes.
- Intelligent lists: a word with other everyday meanings no longer puts a game in a list on its own, so a Wild West list isn't filled with games set in "Western Europe". Lists made before keep their old rules until they are made again.
- Intelligent lists: while another list is being worked out, the games fade and can't be clicked.
- Search: in a free-floating theme, the search box keeps the keyboard when what you type stops finding games.

Version 3.2.1:

- Intelligent lists: after a list is made, the AI reads each game's name and description and takes out the ones that don't belong. What it took out is kept with the list, "Check games" looks at games added since, and "Put them back" undoes it. The "AI check" tick box turns it off.
- Search: a name is found however its punctuation is typed: "rtype", "r type" and "r-type leo" find R-Type games, and "pacman" and "pac man" find Pac-Man. A word with punctuation followed by another word found nothing before.
- Search: when nothing is found and the search is kept to some details (say, publishers only), the message says which.
- Intelligent lists: words with punctuation, such as "sci-fi" and "shoot 'em up", now match games, as do words at the end of a line in a description.

Version 3.2.2:

- Moving a folder of games to another drive: Settings > Library lists the folders your games were imported from. Copy a folder to its new place, press Move… and choose it; Retro Mania checks the games are there and looks for them there from then on. Every game keeps its play history, favourites, settings, artwork and info, and MAME is pointed at the new folder too. Nothing is copied or deleted.

Version 3.2.3:

- Virtual Assistant: it can now fix MAME games as well as RetroArch ones. It knows how MAME works with a controller (which button is the coin, that a pad must be on when the game starts, which pad is player 1), is told which controllers are connected, and can change 21 MAME options for one game or all arcade games, each with an Undo: how controllers are read, stick dead zone, tearing, speed, input delay, sound and volume. MAME's own files are never changed.
- Settings > Library: the button for a moved games folder is labelled Move….

Version 3.3.0:

- PlayStation Vita, played with Vita3K. Vita3K installs from Settings > Emulators or the setup wizard like the other emulators.
- Import: Vita games kept as .zip or .vpk files are recognised by what is inside them, with their real titles, ids and regions. Updates and add-on packs are left out for now.
- Play: a Vita game is installed into Vita3K the first time it is played and starts directly after that. Right-click a game for Remove from Vita3K, which frees the disk space and keeps the game in the library.
- System software: Get system software opens Vita3K's guide to Sony's downloads, and Install system software puts the downloaded .PUP files into Vita3K. Retro Mania downloads no system software itself.
- Artwork: when no cover is found, the game's own icon and background are used until a later look-up finds better.

Version 3.4.0:

- Virtual Assistant: it can now change settings itself in Dolphin, PCSX2, RPCS3, Xenia Canary, xemu, Cemu, Azahar and Vita3K, as it already could in RetroArch and MAME. It proposes the change, you agree with a button, and Undo and Remove earlier fixes put the emulator back as it was.
- What it may change: drawing resolution, texture and screen filters, anti-aliasing, picture shape, v-sync, renderer, volume and a few speed options. Paths, accounts, network and button assignments are never touched; anything else is still given as steps to do by hand.
- A fix is kept in the library and written into the emulator's settings file just before a game starts. What the file said before is remembered and put back when no fix asks for it.
- A question about a whole machine ("make Vita games look clearer") is answered without picking a game, and the fix is offered for all of that machine's games.

Version 3.4.1:

- Virtual Assistant: it can now set the kind of controller a home computer sees, for example a Kempston, Sinclair or Cursor joystick on the ZX Spectrum, instead of giving steps to do by hand. It offers the change for one game or the whole machine, with Undo.
- This covers the ZX Spectrum, Amstrad CPC, Amiga and CD32, Commodore 64, VIC-20, Atari 8-bit computers, MSX and X68000. The Atari ST is not covered, and remapping single buttons is still done by hand.

Version 3.4.2:

- Play now always starts a game from the beginning. With Save on exit ticked, the game still saves when it closes, and that save shows as Auto save under the game's save states: click it to carry on from there. Before, Play loaded it every time.
- Save states: right-click one and choose Delete to remove it. It goes to the Recycle Bin with its picture.

Version 3.4.3:

- Virtual Assistant: a controller type it sets (such as a Kempston joystick on the ZX Spectrum) now takes effect. RetroArch reads it only from its remap files, so that is where it is written when the game starts; before, it was written where RetroArch ignored it. The same applies to the CD32 pad Retro Mania asks for on CD32 games.

Version 3.5.0:

- Publisher Spotlight: a new Publishers button in the title bar opens a look at 42 famous retro publishers and studios (The Bitmap Brothers, Codemasters, Sensible Software, Ocean, Psygnosis and more). Each has its logo, where and when it was founded, a short history, its best-known games and the scores magazines gave them at the time. Games in your library can be played or opened from there; the others say they are not in your library. Other games of theirs in your library are listed underneath. Years and review scores are as recorded in each game's Wikipedia article; logos are fetched from Wikimedia the first time and kept in the library.
- Big Screen: a Publishers tab with a shelf for each publisher, holding the best-known games you can play.
- Big Screen: a save state can be deleted by pressing Y on it twice.

Version 3.5.1:

- Disk swapping: a game on several disks now has one-press shortcuts. End takes the disk out and puts it back, Page Down chooses the next disk and Page Up the previous one. On floppy machines such as the Amiga, clicking the left stick takes the disk out or puts it in and clicking the right stick chooses the next disk (with RetroArch's XInput pad driver).
- Virtual Assistant: it can now make a stick act as the D-pad itself (RetroArch's Analog to Digital Type), for one game or a whole machine, where before it could only list the steps.

Version 3.5.2:

- Game information: the "Found in" line shown while searching wraps onto a second line instead of running off the card, and the tags wrap onto a second row instead of being cut off.
- Game information: Switch version changes to the version picked again; before, the click was lost.
- Switch version: a version's name no longer repeats itself ("AGA · AGA") or shows a dump mark such as "!".

Version 3.5.3:

- Game information: the description fills the room between the tags and the buttons instead of stopping at two lines.
- Intelligent Game Lists: a list that asks for a rating now says how many games fit it in every other way but have no rating, and names them in a tooltip, so a "top rated" list no longer leaves them out silently.

Version 3.5.4:

- Virtual Assistant: "What are my most played games on the Amiga" now finds them. A local model could add an Amiga chipset the question never named, which hid every game made for the other chipset; a chipset is now used only when the question names one.
- Virtual Assistant: "What game did I last play" is answered even with a typing slip in "play", and questions with "last", "lately" or "often" are read as being about what has been played.

Version 3.5.5:

- Virtual Assistant: questions about what you played during a time now work: "What are my most played games in December 2026", "What did I play yesterday", "last week", "this month", "in 2025". Games are ordered by the time played in that period. Only play started from Retro Mania has dates; a store's own play time is a lifetime total, so store games count only when launched from Retro Mania.
- Virtual Assistant: "not including Steam" (or "except", "apart from") leaves out the machine named and nothing else.
- Virtual Assistant: "Showing 12 of N" counts the games that have been played, for a question about play.

Version 3.5.6:

- Intelligent Game Lists: a list that asks for a rating ("highest rated", "top") and is set to show a number of games now keeps its best-rated games, shown in the order you chose. Before, it kept the first so many alphabetically, so a top game late in the alphabet was cut.
- Intelligent Game Lists: the number of games to show counts games, not copies: several copies of one game take one place.

Version 3.6.0:

- Themes: Theme Mania's themes are now read from the list the Mania programs share, so a new theme, including one made in Theme Mania's theme creator, appears in Retro Mania without a new version. Without Theme Mania installed, the fifteen shipped themes are still there.
- Themes: a "Follow Theme Mania" button in Settings, Themes. Retro Mania then wears whichever theme was last applied in Theme Mania, and changes with it.
- Themes: five themes change slightly to match Theme Mania exactly: the alert colour in Glacial and Carnival, and the secondary text in Eclipse, Lightning and Mountains.
- The first step of sharing code between the Mania programs: Retro Mania now uses the common Mania library.

Next version:

- AI Engine: the engine, models and keys are now shared with Theme Mania, so they are set up once. What you had in Retro Mania is brought in the first time it starts. The engines for game info and media, and the limits, stay Retro Mania's own.
- AI Engine: the Ollama that Retro Mania installed is now shared too, and Theme Mania can start it. If your library is on the same drive as Windows' own app data, Ollama and its models move out of the library to a shared Mania folder, which takes a moment. On another drive they stay where they are. Nothing is downloaded again.

Version 3.7.0:

- AI Engine: the engine, models and keys are now shared with the other Mania programs, so they are set up once for all of them. What Retro Mania had is brought in the first time this version starts; keys stay encrypted for your Windows account.
- AI Engine: one Ollama for all the Mania programs. An Ollama inside the library folder is moved to the shared Mania folder when both are on the same drive; on another drive it stays where it is and the other programs are told where to find it. Nothing is copied or downloaded again.
- The engines for game info and media, the limits and the count of AI use stay Retro Mania's own.

Version 3.7.1:

- Virtual Assistant: "Which platform games haven't I played yet?" now finds them. A small model could write "haven't played" as words to look for in a game's details, which matched nothing.
- Virtual Assistant: "What game did I last play" now answers. A small model could add "today" as the time played, which found nothing unless something was played today.

Version 3.8.0:

- Updates: Settings > Administration sets when Retro Mania looks for a newer version: as it starts, and every day, week or month while it runs. The two can be used together. Until you change it, it looks as it starts, as before.
- Updates: Check now says whether there is a newer version, with a button to download and install it. An update found while Retro Mania runs is offered in the status bar, and goes in the next time it starts if you leave it.

Version 3.9.0:

- AI Skills: a new page in Settings shows what the AI is told for each kind of work: Theme Designer, Retro Support, Library Assistant, Game Companion and Game Details. Each skill is made of instructions, topics and actions, and all of them can be read.
- AI Skills: you can add your own instructions, topics and actions, and correct a built-in part. The built-in parts can't be changed or deleted, so updates never clash with what you added. An addition can be for one emulator, one machine or one kind of work, and can be switched off or deleted.
- AI Skills: Try it asks the AI the same thing without your addition and with it, and changes nothing.
- AI Skills: you can add one more setting of RetroArch, MAME or another emulator for Retro Support to change. It is picked from the settings the emulator really has, and takes only on or off, a number within limits, or one of a list. Fixes still ask first and can be undone.
- AI Skills: the skills are shared with Theme Mania where both use them, so an addition to Theme Designer works in both unless you keep it to one.

Version 3.9.1:

- AI Engine: the Ollama the Mania programs share now keeps running until the last program using it closes, in whatever order they are closed. Before, closing the program that had started it took it away from the others.
- AI Engine: when Ollama is the engine for one of the jobs, Retro Mania starts it as it opens, and starts it again if something stops it.
- Updates: once you choose to download and install an update, Retro Mania closes, puts it in and opens again by itself.

Version 3.9.2:

- Game info: the main picture is now one picture or video, the first kind in your order that the game has, and the game's other pictures sit in a row of thumbnails under it, with a scroll bar when they don't fit. Click a thumbnail to see it in the main picture; click it again to go back.
- Settings, What to fetch: two new lists to tick and drag into order, Main game display and Thumbnails (pictures only). Big Screen follows the main display order.
- The menu at the top right is now buttons with icons: Continue (with the game's box art), Games (the import menu), Insights (Summary, Journeys, Publishers), Tools (Smart Fix, Settings) and Big Screen.

Version 3.9.3:

- Intelligent Game Lists: the AI check no longer leaves a list full of wrong games when its rules were loose (a helicopter list that had found every game mentioning "air" or "sky"). The AI now gives a verdict on every game, is believed when nearly all of them are wrong, and an answer cut short by a local model is read as far as it goes and the rest asked again.
- The items in the Games, Insights and Tools menus each have an icon.

Version 3.9.4:

- Intelligent Game Lists: the AI check now also reads the part of a game's description where the list's search word appears, not only its opening. A local model had taken Desert Strike out of a helicopter list because the opening of its description tells the story and the helicopter is mentioned further down.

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
When an installed copy looks for updates is set in Settings > Administration: as it starts, and daily, weekly or monthly
while it runs. The code for it is in the common library (`Mania.Common.Updates`).

## Layout

- `src/RetroMania.App`: the Avalonia app (MVVM with CommunityToolkit.Mvvm)
  - `Styles/`: the Neon Arcade palette and control styles
  - `Views/`: main window, import wizard and settings
- `src/RetroMania.Core`: no UI code
  - `Data/`: the SQLite library (Dapper, FTS5 search, migrations)
  - `Import/`: ROM scanning, platform detection, libretro database reader, name parsing
  - `Library/`: data folder, library roots tracked by volume serial
  - `Emulators/`: RetroArch, Dolphin, PCSX2 and Amiga/C64 Forever launchers, display presets, emulator installer
  - `Bios/`: BIOS checklist and import by checksum
  - `Mame/`: MAME launcher, machine list and catver.ini reader, set checker, arcade import
  - `Metadata/`: background scraper, libretro-thumbnails, ScreenScraper and IGDB clients, WebP image store
- `tests/RetroMania.Tests`: xUnit tests
- `.github/workflows`: CI on every push, Velopack release on version tags

## Licences

The Chakra Petch display font is under the SIL Open Font License (`src/RetroMania.App/Assets/Fonts/OFL.txt`).
Retro Mania ships no ROMs, BIOS files or commercial emulator software.
