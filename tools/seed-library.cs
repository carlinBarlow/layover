#:project ../src/Layover.Infrastructure/Layover.Infrastructure.csproj
#:property PublishAot=false

// Builds a throwaway library of fake movies and shows, for performance testing. It never touches the real one:
// everything goes into the data folder given, and the app is pointed at it with LAYOVER_DATA_DIR.
//
//   dotnet run tools/seed-library.cs -- <dataDir> [movies=1500] [shows=150] [posterFolder]
//   $env:LAYOVER_DATA_DIR = "<dataDir>"; dotnet run --project src/Layover.App
//
// posterFolder: any folder of .jpg files (e.g. a real image cache) to cycle through as posters.
// Every movie and episode gets an empty placeholder file, so scans find the library intact.
// Scanning on startup is still off in the seeded settings, to keep startup timings about the UI alone.

using System.Diagnostics;
using System.Text.Json;
using Layover.Core.Models;
using Layover.Core.Parsing;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: seed-library <dataDir> [movies] [shows] [posterFolder]");
    return 1;
}

var dataDir = Path.GetFullPath(args[0]);
var movieCount = args.Length > 1 ? int.Parse(args[1]) : 1500;
var showCount = args.Length > 2 ? int.Parse(args[2]) : 150;
var posterSource = args.Length > 3 ? args[3] : null;

var dbPath = Path.Combine(dataDir, "library.db");
if (File.Exists(dbPath))
{
    Console.Error.WriteLine($"{dbPath} already exists. Pick an empty folder, so a real library can't be overwritten.");
    return 1;
}
Directory.CreateDirectory(dataDir);
var watch = Stopwatch.StartNew();

// Posters: copied into the data folder so the seeded library is self contained
var posters = new List<string>();
if (posterSource is not null && Directory.Exists(posterSource))
{
    var target = Directory.CreateDirectory(Path.Combine(dataDir, "images", "seed")).FullName;
    foreach (var (file, i) in Directory.EnumerateFiles(posterSource, "*.jpg", SearchOption.AllDirectories).Select((f, i) => (f, i)))
    {
        var copy = Path.Combine(target, $"{i:D3}.jpg");
        File.Copy(file, copy);
        posters.Add(copy);
    }
}
string? Poster(int i) => posters.Count == 0 ? null : posters[i % posters.Count];

// Library folders; the placeholder files go in as the rows are made
var moviesDir = Directory.CreateDirectory(Path.Combine(dataDir, "media", "Movies")).FullName;
var showsDir = Directory.CreateDirectory(Path.Combine(dataDir, "media", "TV Shows")).FullName;

var options = new DbContextOptionsBuilder<LayoverDbContext>().UseSqlite($"Data Source={dbPath}").Options;
await using (var db = new LayoverDbContext(options))
{
    await db.Database.MigrateAsync();

    var movieLib = new LibraryFolder { Path = moviesDir, Kind = LibraryKind.Movies, LastScannedUtc = DateTime.UtcNow };
    var showLib = new LibraryFolder { Path = showsDir, Kind = LibraryKind.TvShows, LastScannedUtc = DateTime.UtcNow };
    db.LibraryFolders.AddRange(movieLib, showLib);

    // Empty files where the rows say they are, so a real scan (Scan now, or a drive coming back) finds
    // everything in place instead of marking the whole library missing. All share one timestamp so the
    // scanner sees nothing to update.
    var placeholderTime = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
    string Placeholder(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        File.SetLastWriteTimeUtc(path, placeholderTime);
        return path;
    }

    var random = new Random(42);   // the same library every time
    string[] words = ["Last", "Night", "Ocean", "City", "Silent", "Red", "Winter", "Flight", "Garden", "Signal",
                      "Echo", "Harbor", "Lost", "Paper", "Iron", "Golden", "Hidden", "River", "Storm", "Glass"];
    string Title() => $"{words[random.Next(words.Length)]} {words[random.Next(words.Length)]}";

    for (var i = 0; i < movieCount; i++)
    {
        var title = $"{Title()} {i + 1}";
        var year = 1970 + random.Next(56);
        db.Movies.Add(new Movie
        {
            LibraryFolder = movieLib,
            FilePath = Placeholder(Path.Combine(moviesDir, $"{title} ({year}).mkv")),
            FileModifiedUtc = placeholderTime,
            Title = title, SortTitle = TitleHelper.MakeSortTitle(title), Year = year,
            Overview = "A seeded movie for performance testing.",
            RuntimeMinutes = 80 + random.Next(80), CommunityRating = Math.Round(5 + random.NextDouble() * 4, 1),
            Genres = "Drama", PosterPath = Poster(i), MetadataStatus = MetadataStatus.Matched,
            DateAddedUtc = DateTime.UtcNow.AddMinutes(-i),
        });
    }

    var shows = new List<Series>();
    for (var s = 0; s < showCount; s++)
    {
        var title = $"{Title()} Show {s + 1}";
        var series = new Series
        {
            LibraryFolder = showLib, FolderPath = Path.Combine(showsDir, title), Title = title,
            SortTitle = TitleHelper.MakeSortTitle(title), Year = 1990 + random.Next(36), PosterPath = Poster(s + 7),
            MetadataStatus = MetadataStatus.Matched, DateAddedUtc = DateTime.UtcNow.AddHours(-s),
        };
        for (var seasonNumber = 1; seasonNumber <= 1 + random.Next(5); seasonNumber++)
            series.Seasons.Add(new Season { SeasonNumber = seasonNumber, Name = $"Season {seasonNumber}" });
        db.Series.Add(series);
        shows.Add(series);
    }
    await db.SaveChangesAsync();

    // Episodes point at their series as well as their season (no navigation), so they need the saved ids
    foreach (var series in shows)
    foreach (var season in series.Seasons)
    for (var e = 1; e <= 8 + random.Next(16); e++)
    {
        db.Episodes.Add(new Episode
        {
            SeriesId = series.Id, SeasonId = season.Id, SeasonNumber = season.SeasonNumber, EpisodeNumber = e,
            Title = $"Episode {e}", FilePath = Placeholder(Path.Combine(series.FolderPath, $"S{season.SeasonNumber:D2}E{e:D2}.mkv")),
            FileModifiedUtc = placeholderTime,
            RuntimeMinutes = 42, DateAddedUtc = series.DateAddedUtc,
        });
    }
    await db.SaveChangesAsync();

    var episodes = await db.Episodes.CountAsync();
    Console.WriteLine($"Seeded {movieCount} movies, {showCount} shows and {episodes} episodes in {watch.Elapsed.TotalSeconds:0.0}s");
}

File.WriteAllText(Path.Combine(dataDir, "settings.json"),
    JsonSerializer.Serialize(new { ScanOnStartup = false, Volume = 0 }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Run with: $env:LAYOVER_DATA_DIR = \"{dataDir}\"");
return 0;
