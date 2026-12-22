# Layover

An offline movie and TV library for Windows, built for long flights.

Layover turns folders of downloaded video into a browsable poster library, in the style of Jellyfin or Plex, without running a server. Artwork and descriptions are fetched from TMDB while you are online and stored locally, so once a title has been matched, everything works with no internet at all. Video plays through libVLC, so almost any file plays directly with hardware decoding and no transcoding, which keeps battery use low.

## Features

- Library: Movies and TV Shows as poster grids with search, filters (genre, decade, watched or not) and sorting (title, recently added, year, rating, last watched). Libraries can live on any drive, including external ones.
- Search everything: Ctrl+K opens a search across movies, shows and episode titles that ignores accents and punctuation. Picking an episode opens its show at the right season.
- Flight Queue: Line up movies and episodes for a trip, from any right click menu or a whole season at a time. Its total running time shows on the Collections page, and anything you finish drops off by itself.
- Collections: Group movies and shows your own way, such as a director, a franchise or things for the kids.
- Home: Continue Watching, Flight Queue, Next Up (the next episode of each show you're watching), Recently Added Movies and Recently Added Episodes rows.
- Detail pages: Backdrop, poster, description, genres, rating, and the file's resolution and codecs. Show pages list every season and episode.
- Offline metadata: Posters, backdrops, descriptions and episode details come from TMDB while online and are cached on disk. Local `poster.jpg`, `folder.jpg` and `fanart.jpg` files are used when present. A Fix Match dialog corrects wrong matches by hand.
- Player: Full screen playback with auto hiding controls, keyboard shortcuts, track menus, subtitle timing adjustment and an "ends at" clock.
- Watch progress: Resume where you stopped, Start over, watched toggles, and a Next episode button on show pages. A title counts as watched at 90 percent.
- Binge friendly: When an episode ends, an Up next card counts down from 10 and plays the next one in the same full screen window (this can be turned off in Settings). A Skip Intro button appears during intros, found from chapter markers or from intro times you set once per show.
- Subtitles and audio: External `.srt`, `.ass`, `.ssa`, `.vtt` and `.sub`/`.idx` files are found automatically. Preferred audio and subtitle languages are applied on their own, forced subtitles come on for foreign language scenes, and the tracks you pick are remembered for each title.
- Missing drives: Titles on an unplugged drive are marked "Drive not connected" instead of being removed, and the library is rescanned when the drive returns. Watch history is never lost.
- Read only: Layover never writes to your media folders.

## Requirements

- Windows 10 version 1809 or later, 64 bit. Built and tested on Windows 11.
- A free [TMDB API key](https://www.themoviedb.org/settings/api) for artwork and descriptions. Without one, titles still appear and play, just without posters.

The installer bundles the .NET runtime and libVLC, so nothing else needs to be installed.

## Installing

Build the installer (see [Building the installer](#building-the-installer)) and run `dist\Layover-Setup-<version>.exe`. It installs for the current user without an admin prompt, or for all users if you choose that on the first page.

The installer is not code signed, so Windows SmartScreen may show "Windows protected your PC" the first time. Choose More info, then Run anyway.

## Getting started

1. Open Layover and go to Settings.
2. Under Metadata, paste your TMDB API key and choose Save. The key is checked before it is saved.
3. Under Libraries, add your Movies folder and your TV Shows folder. A scan starts straight away.
4. Stay online until the scan finishes so artwork can download. After that, Layover works fully offline.

## Organising your files

Layover follows the same naming convention as Jellyfin and Plex, so the same folders work with those apps too.

Movies: one folder per movie, named with the title and year. Subtitles sit next to the video with a language code.

```
Movies\
  Inception (2010)\
    Inception (2010).mkv
    Inception (2010).en.srt
    Inception (2010).es.forced.srt
```

TV shows: one folder per show, one folder per season, and episode numbers in `S01E01` form. Files holding two episodes can be named `S01E02-E03`.

```
TV Shows\
  Breaking Bad (2008)\
    Season 01\
      Breaking Bad S01E01.mkv
      Breaking Bad S01E02.mkv
```

The year is how Layover tells apart titles with the same name. If a title still matches the wrong thing, add the TMDB id to the folder name, for example `Inception (2010) [tmdbid-27205]`, or use Fix Match on its detail page.

Messy names dropped loose into a library also work. Release tags such as `1080p`, `WEB` or `x264` are ignored, so `Blade.Runner.2049.2017.1080p.mkv` is read as Blade Runner 2049 (2017).

Supported video files: `.mkv`, `.mp4`, `.m4v`, `.avi`, `.mov`, `.wmv`, `.webm`, `.ts`, `.m2ts`, `.mpg`, `.mpeg` and `.flv`. Folders named `Extras`, `Featurettes`, `Behind the Scenes`, `Deleted Scenes`, `Trailers` or `Sample` are skipped.

## Keyboard shortcuts

| Key | Action |
|---|---|
| Ctrl+K | Search the library (in the main window) |
| Space or K | Play or pause |
| Left / Right | Back or forward 10 seconds |
| J / L | Back or forward 30 seconds |
| Up / Down | Volume up or down |
| M | Mute |
| F | Toggle full screen |
| S | Next subtitle track |
| A | Next audio track |
| G / H | Subtitles 100 ms earlier or later |
| N | Next episode |
| Enter | Skip Intro while the button shows, or Play now on the Up next card |
| Esc | Stop the Up next countdown, close a menu, leave full screen, or close the player |

## Where your data lives

Everything Layover stores is in `%LOCALAPPDATA%\Layover`:

| Path | Contents |
|---|---|
| `library.db` | The library and watch progress (SQLite) |
| `settings.json` | Settings, including a saved TMDB key |
| `images\` | Downloaded artwork |
| `logs\` | Daily log files |

Settings has buttons to open the logs and data folders. Uninstalling keeps this folder by default, so a reinstall picks up where you left off. The uninstaller asks whether to delete it.

## Building from source

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Inno Setup 7](https://jrsoftware.org/isinfo.php) (only for building the installer)
- Any editor. The project was written in VS Code with the C# Dev Kit.

### Run in development

```powershell
git clone https://github.com/carlinBarlow/layover.git
cd layover
copy .env.example .env      # then add your TMDB key to .env
dotnet run --project src/Layover.App
```

Debug builds read the TMDB key from `.env` in the repo root. A key saved in Settings takes priority. Installed builds never read `.env`.

### Run the tests

```powershell
dotnet test
```

There are two test projects. `Layover.Core.Tests` covers pure logic: the filename parser, watch rules, track selection and window placement. `Layover.Infrastructure.Tests` runs the scanner, database and metadata services against an in memory SQLite database, temporary folders and a fake TMDB, so it never touches the network.

### Building the installer

```powershell
.\installer\build.ps1              # tests, publish, installer
.\installer\build.ps1 -SkipTests
```

The script runs the tests, publishes a self contained ReadyToRun build into `publish\`, and compiles `installer\Layover.iss` into `dist\Layover-Setup-<version>.exe`. The version comes from `<Version>` in `Directory.Build.props`.

## Project structure

```
src\
  Layover.Core\             Models, filename parser, service interfaces and pure rules. No UI, database or network.
  Layover.Infrastructure\   SQLite and EF Core, the library scanner, TMDB client, image cache, settings file.
  Layover.App\              The WPF app: views, view models, the player, themes.
tests\
  Layover.Core.Tests\
  Layover.Infrastructure.Tests\
installer\                  Inno Setup script and build script
tools\
  seed-library.cs           Builds a large fake library for performance testing
  make-icon.cs              Renders the app icon from the vector logo
```

### Built with

- [WPF](https://github.com/dotnet/wpf) on .NET 10
- [LibVLCSharp](https://code.videolan.org/videolan/LibVLCSharp) and libVLC for playback
- [Entity Framework Core](https://github.com/dotnet/efcore) with SQLite
- [TMDbLib](https://www.nuget.org/packages/TMDbLib) for the TMDB API
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)
- [VirtualizingWrapPanel](https://github.com/sbaeumlisberger/VirtualizingWrapPanel) for the poster grids
- [Serilog](https://serilog.net) for logging
- [Inno Setup](https://jrsoftware.org/isinfo.php) for the installer

### Testing with a large library

`tools/seed-library.cs` builds a fake library in a separate data folder, and the `LAYOVER_DATA_DIR` environment variable points the app at it, so your real library is never touched:

```powershell
dotnet run tools/seed-library.cs -- C:\Temp\biglib 1500 150
$env:LAYOVER_DATA_DIR = "C:\Temp\biglib"
dotnet run --project src/Layover.App
```

An optional fourth argument is a folder of `.jpg` files to use as posters. In Debug builds, setting `LAYOVER_FPS=1` writes the UI frame rate to the log every second.

## Acknowledgements

This product uses the TMDB API but is not endorsed or certified by TMDB.

Movie and show information and artwork are provided by [The Movie Database (TMDB)](https://www.themoviedb.org). Video playback is powered by [libVLC](https://www.videolan.org/vlc/libvlc.html) from the VideoLAN project.
