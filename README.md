# Layover

An offline movie and TV library for Windows, built for long flights.

Layover turns folders of downloaded video into a browsable poster library, in the style of Jellyfin or Plex, without running a server. Artwork and descriptions are fetched from TMDB while you are online and stored locally, so once a title has been matched, everything works with no internet at all. Video plays through libVLC, so almost any file plays directly with hardware decoding and no transcoding, which keeps battery use low.

## Features

- Library: Movies and TV Shows as poster grids with search, filters (genre, decade, watched or not) and sorting (title, recently added, year, rating, last watched). Libraries can live on any drive, including external ones, and update by themselves a few seconds after files are added, renamed or removed.
- Search everything: Ctrl+K opens a search across movies, shows and episode titles that ignores accents and punctuation. Picking an episode opens its show at the right season.
- Flight Queue: Line up movies and episodes for a trip, from any right click menu or a whole season at a time. Its total running time shows on the Collections page, and anything you finish drops off by itself.
- Collections: Group movies and shows your own way, such as a director, a franchise or things for the kids.
- Home: Continue Watching, Flight Queue, Next Up (the next episode of each show you're watching), Recently Added Movies and Recently Added Episodes rows.
- Detail pages: Backdrop, poster, description, genres, rating, and the file's resolution and codecs. Show pages list every season and episode. Trailers, featurettes, interviews and deleted scenes found next to a title appear in an Extras row and play from there.
- Offline metadata: Posters, backdrops, descriptions and episode details come from TMDB while online and are cached on disk. Local `poster.jpg`, `folder.jpg` and `fanart.jpg` files are used when present. A Fix Match dialog corrects wrong matches by hand.
- Player: Full screen playback with auto hiding controls, keyboard shortcuts, track menus, subtitle timing adjustment and an "ends at" clock. Chapters show as marks on the seek bar, and hovering the bar shows a preview frame. Previews are made in the background, only while the laptop is plugged in and nothing is playing.
- Mini player: Press I to shrink the player into a small window that stays on top in a corner of the screen, so you can keep browsing. Drag it anywhere and resize it from its edges; it reopens where you left it.
- Game controller: An Xbox style controller works throughout. Browse with the D-pad or stick, open with A, go back with B, and control playback without reaching for the keyboard.
- Watch progress: Resume where you stopped, Start over, watched toggles, and a Next episode button on show pages. A title counts as watched at 90 percent.
- Binge friendly: When an episode ends, an Up next card counts down from 10 and plays the next one in the same full screen window (this can be turned off in Settings). A Skip Intro button appears during intros, found from chapter markers or from intro times you set once per show.
- Subtitles and audio: External `.srt`, `.ass`, `.ssa`, `.vtt` and `.sub`/`.idx` files are found automatically. Preferred audio and subtitle languages are applied on their own, forced subtitles come on for foreign language scenes, and the tracks you pick are remembered for each title.
- Missing drives: Titles on an unplugged drive are marked "Drive not connected" instead of being removed, and the library is rescanned when the drive returns. Watch history is never lost.
- Tidy file names: Settings can suggest names that follow the naming guide for messy files, such as `Heat.1995.1080p.BluRay.mkv` to `Heat (1995)\Heat (1995).mkv`. You review every change and choose which to apply. Subtitles and extras named after a file are renamed with it, and watch history stays.
- Browse and download (optional): If you run Radarr and Sonarr on the same PC, a Browse page lists trending, popular and top rated titles from TMDB, with search. One button asks Radarr or Sonarr for a movie or for the seasons of a show you pick, then shows Requested, Downloading 42% and finally In library. More seasons can be added later, from Browse or from a show's own page in your library, and a request can be cancelled without deleting anything already in your library. Layover never downloads anything itself. See [Browse and download](#browse-and-download).
- Download languages (optional): Choose the audio and subtitle languages you want, such as Japanese audio with English subtitles for anime or Korean audio for k-drama. Layover sets up language rules in Radarr and Sonarr, lets you pick a release yourself, and checks each new download's tracks when it arrives, with Find another release if they are wrong. See [Download languages](#download-languages).
- Recommendations (optional): The top of Browse suggests movies and shows based on what you have watched and recently added, with rows like "Because you watched Inception". Hovering over a card says why it was picked, and Not interested hides a title for good. Can be turned off in Settings. See [Recommendations](#recommendations).
- Delete from library: Right click a movie or show, or use the ⋯ menu on its page, to delete it. Its files go to the Recycle Bin, its watch history goes with it, and Radarr or Sonarr is told to forget it so it isn't downloaded again. A confirmation lists exactly what will go, with No as the default.
- Read only by default: Layover never writes to your media folders unless you use Tidy file names or Delete from library. Radarr and Sonarr write their own downloads.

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

The year is how Layover tells apart titles with the same name. If a title still matches the wrong thing, add the TMDB id to the folder name, for example `Inception (2010) [tmdbid-27205]` or Radarr's style `Inception (2010) {tmdb-27205}`, or use Fix Match on its detail page. Other id tags such as `{tvdb-81189}` or `{imdb-tt1375666}` are ignored.

Messy names dropped loose into a library also work. Release tags such as `1080p`, `WEB` or `x264` are ignored, so `Blade.Runner.2049.2017.1080p.mkv` is read as Blade Runner 2049 (2017).

Supported video files: `.mkv`, `.mp4`, `.m4v`, `.avi`, `.mov`, `.wmv`, `.webm`, `.ts`, `.m2ts`, `.mpg`, `.mpeg` and `.flv`. Folders named `Sample` are skipped.

Extras go in folders named `Extras`, `Featurettes`, `Behind the Scenes`, `Deleted Scenes`, `Interviews` or `Trailers` inside a movie's folder, a show's folder or a season folder, or sit next to a movie with a suffix such as `Inception (2010)-trailer.mkv`. They show in the title's Extras row instead of as titles of their own.

```
Movies\
  Inception (2010)\
    Inception (2010).mkv
    Inception (2010)-trailer.mkv
    Featurettes\
      Dreams within dreams.mkv
```

## Browse and download

Browse is optional and stays hidden until you connect Radarr (movies) or Sonarr (shows). Both must run on the same PC as Layover, along with an indexer manager such as Prowlarr and a download client. Layover only talks to them; finding releases, downloading and quality choices all stay in those apps.

### Setting up

1. In Radarr and Sonarr, add your Layover library folders as root folders (Settings, Media Management): your Movies folder in Radarr and your TV Shows folder in Sonarr.
2. Optional but recommended: set the folder formats so new folders carry the TMDB id, which makes matching exact. In Sonarr the folder format only appears after turning on Show Advanced.
   - Radarr, Movie Folder Format: `{Movie CleanTitle} ({Release Year}) {tmdb-{TmdbId}}`
   - Sonarr, Series Folder Format: `{Series TitleYear} {tmdb-{TmdbId}}`
3. In Layover, open Settings, Downloads. Enter each app's address (usually `http://localhost:7878` for Radarr and `http://localhost:8989` for Sonarr) and its API key, found under Settings, General, Security in that app. Press Save and test.
4. Pick a quality profile and the root folder to save into. Layover suggests a 1080p profile and a root folder inside one of your libraries, and warns if the chosen folder isn't one of its libraries.

A few things worth setting in Radarr and Sonarr themselves:

- Size limits. A 1080p profile can still grab a 50 GB remux. Settings, Quality sets a maximum size per quality (WEBDL-1080p, WEBRip-1080p, Bluray-1080p and so on), which keeps downloads to a sensible size for a laptop.
- Authentication. Newer versions refuse connections when authentication is set to "Disabled for Local Addresses" without allowed hosts. Either turn authentication on, or add `localhost,127.0.0.1` to the allowed hosts. Layover's API key works either way.
- Import Extra Files (Settings, Media Management, with Show Advanced on). Turn it on and list `srt,ass,ssa,sub,idx`, so subtitle files that come with a release are copied into your library along with the video.

### Using Browse

Browse needs the internet and a TMDB key, and its button greys out while you are offline.

- Movies: Download asks Radarr for the movie and starts a search. The button then shows Requested, Downloading with a percentage, and In library once the file has been scanned.
- Shows: choose All seasons, First season, Latest season or Choose seasons before pressing Download. Specials are only included if you pick them.
- More seasons: once Sonarr has a show, its page lists the seasons Sonarr isn't getting yet. Tick the ones you want and press Download ticked seasons.
- Cancel request: stops any download in progress, deletes its partial file, and takes the title back out of Radarr or Sonarr. For a show you already have episodes of, the show stays in Sonarr and only the seasons that haven't finished are stopped. Files already in your library are never deleted.

### Recommendations

With a few titles watched, the top of Browse shows Recommended movies and Recommended shows rows, then up to two rows such as "Because you watched Inception". A row only appears for the kind of title its app can download, so without Sonarr there are no show recommendations.

- What counts: finished movies and shows you have watched episodes of count most, part watched titles count less, and titles added in the last 60 days that you haven't played count a little. Older activity counts for less over time. Until at least 3 titles qualify, there are no recommendation rows.
- What is left out: anything already in your library, anything already in Radarr or Sonarr, titles you marked Not interested, and titles with fewer than 50 votes on TMDB.
- Hovering over a card shows why it is there, for example "Because you watched Interstellar and Arrival".
- Right click a recommended card and choose Not interested to hide it for good. Settings, Downloads has a Clear hidden titles button to bring them all back.

TMDB's suggestions are saved for a day, so opening Browse again doesn't ask TMDB anything new.

To get suggestions, Layover sends TMDB the ids of the titles it bases them on. Nothing else about your library leaves the PC. The Recommend titles based on what I watch switch in Settings, Downloads is on by default. Turning it off hides the rows and deletes the saved suggestions.

### More seasons from your library

A show in your library can get its missing seasons without going through Browse. While you are online with Sonarr set up, a Get more seasons chip appears next to the season chips on the show's page whenever TMDB lists seasons you don't have. Offline or without Sonarr, the page looks as usual.

- Pressing it lists the missing seasons as tick boxes, for example "Season 3 (10 episodes)", or "Season 2 (4 of 10 episodes)" for a season you only have part of. For a show still airing, only episodes already out count, and seasons with nothing out yet aren't listed.
- Download ticked seasons asks Sonarr for them. If Sonarr already has the show, it switches those seasons on and searches. If it doesn't, the show is added with its existing folder as its path, so Sonarr uses the episodes already there instead of making a second folder. Only the seasons you ticked are monitored.
- For that to work, the show's folder must sit directly inside one of Sonarr's root folders. If it doesn't, Layover tells you which folder to add as a root folder in Sonarr and sends nothing.
- While a season downloads, a dimmed chip such as "Season 3 · Downloading 42%" follows the season chips. It becomes a normal season once the episodes are scanned in. Stop downloading next to it stops the seasons that haven't finished and leaves everything already on disk.

### Download languages

Radarr and Sonarr choose releases by name, so without help an anime can arrive with French subtitles only. Layover goes by each title's original language on TMDB, so the same setup works for anime, k-drama and Chinese animation.

1. In Settings, Downloads, choose Download audio (Original language, English, or Don't mind) and Download subtitles (a language, or None).
2. In each app's panel, press Set up language rules. After a confirmation, Layover creates custom formats named `Layover: ...` and three quality profiles, Layover Japanese, Layover Korean and Layover Chinese, each copied from the profile you chose. Your own profiles are not changed. Language rules in Sonarr need Sonarr v4.
3. Press it again whenever you change Download audio or Download subtitles. It updates Layover's formats and profiles in place and keeps any scores you gave your own custom formats.

How the rules score a release:

- A release tagged with subtitles in another language, such as `VOSTFR`, or with audio in the wrong language, is refused.
- A release with the wanted subtitles in its name, such as `ENG SUB`, is preferred, followed by the wanted audio and then dual audio.
- Bundled tags such as `CHS&ENG` count as English subtitles, so they are not refused.
- A release with no language tags is still allowed, since many good releases don't label everything.

On Browse, a Quality profile picker sits above Download. For a Japanese, Korean or Chinese title it defaults to the matching Layover profile, with a line such as "Prefers Korean audio, English subtitles". Until the rules are set up, it uses your normal profile and suggests setting them up. Japanese animation is also added to Sonarr as an anime series.

Choose release, beside Download, lists the releases Radarr or Sonarr can find right now, best first, with language chips (English subtitles, Dual audio, French subtitles), size, seeders, quality, indexer and age. Releases the rules refuse are dimmed with the reason. For shows, pick the season at the top. Searching the indexers can take up to a minute or so. Picking a release downloads that one. If you close the list without picking, a new title stays in Radarr or Sonarr but isn't monitored, and Cancel request removes it.

When a download is imported, Layover reads its audio and subtitle tracks, plus any subtitle files next to it, and compares them with your choices. If something is missing, the message says so, for example "Frieren: Beyond Journey's End arrived without English subtitles", and the movie or show page keeps a warning with three choices:

- Add a subtitle file opens the folder. An `.srt` named after the video, such as `Name.en.srt`, is picked up automatically.
- Find another release, after a confirmation, marks the download as failed in Radarr or Sonarr so that release is not grabbed again, has them delete the files it brought in, and searches again. Layover itself never deletes a file.
- Dismiss hides the warning.

The rules only choose among what your indexers return. If most results come from one language's indexer, Choose release shows you what's actually on offer, and you can change which indexers are enabled in Prowlarr. Shows and movies already in Radarr or Sonarr keep their profile; to switch one, edit it in that app and choose a Layover profile. Don't rename the `Layover:` formats or profiles, because Layover finds them by name.

While something downloads, the top of the Browse page shows its progress and time left. When Radarr or Sonarr moves the file into your library, the folder watcher scans it in and Layover says so.

API keys are stored only in `settings.json` on your PC, are never shown again after saving, and are never written to the log. They are only ever sent to the Radarr and Sonarr addresses you entered.

## Keyboard shortcuts

| Key | Action |
|---|---|
| Ctrl+K | Search the library (in the main window) |
| Arrow keys | Move between posters, rows and the menu (in the main window) |
| Space or K | Play or pause |
| Left / Right | Back or forward 10 seconds |
| J / L | Back or forward 30 seconds |
| Up / Down | Volume up or down |
| M | Mute |
| F | Toggle full screen |
| I | Mini player, or back to the full player |
| Page Up / Page Down | Previous or next chapter |
| S | Next subtitle track |
| A | Next audio track |
| G / H | Subtitles 100 ms earlier or later |
| N | Next episode |
| Enter | Skip Intro while the button shows, or Play now on the Up next card |
| Esc | Stop the Up next countdown, close a menu, leave full screen, or close the player |

## Game controller

Any Xbox style controller works, wired or over Bluetooth, and is picked up when it connects. It can be turned off in Settings.

| Button | In the library | In the player |
|---|---|---|
| D-pad or left stick | Move between posters, rows and the menu | Left and right skip 10 seconds, up and down set the volume |
| A | Open or press | Play or pause, or Skip Intro while the button shows |
| B | Back | Close the player |
| Start (Menu) | The selected title's menu | Toggle full screen |
| Back (View) | Return to the player from the mini player | Mini player |
| LB / RB | | Previous or next chapter, or 30 seconds when there are no chapters |
| LT / RT | | Back or forward 30 seconds |
| X / Y | | Next audio track / next subtitle track |

## Where your data lives

Everything Layover stores is in `%LOCALAPPDATA%\Layover`:

| Path | Contents |
|---|---|
| `library.db` | The library and watch progress (SQLite) |
| `settings.json` | Settings, including saved TMDB, Radarr and Sonarr keys |
| `images\` | Downloaded artwork, including Browse posters |
| `trickplay\` | Seek bar preview frames (can be deleted from Settings) |
| `recommendations.json` | TMDB suggestions for Browse, kept for a day (deleted when recommendations are turned off) |
| `download-checks.json` | Language warnings for new downloads, kept for 60 days |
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

There are two test projects. `Layover.Core.Tests` covers pure logic: the filename parser, watch rules, track selection, window placement and the Radarr and Sonarr rules (profile, folder and season choices, and reading languages from release names). `Layover.Infrastructure.Tests` runs the scanner, database, metadata and download services against an in memory SQLite database, temporary folders, a fake TMDB and a fake Radarr and Sonarr, so it never touches the network.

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
  Layover.Infrastructure\   SQLite and EF Core, the library scanner and folder watcher, TMDB client, image cache, settings file, renaming, Radarr and Sonarr client.
  Layover.App\              The WPF app: views, view models, the player, seek previews, controller input, themes.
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
