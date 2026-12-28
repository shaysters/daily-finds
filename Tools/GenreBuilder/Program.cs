using DailyFinds;

string cache = Path.GetFullPath(Path.Combine("Tools", "GenreBuilder", "cache"));
Directory.CreateDirectory(cache);
if (args.Contains("fetch"))
{
    await Task.WhenAll(Fetch.Genres(cache), Fetch.Links(cache));
    await Fetch.Sizes(cache);
}
if (args.Contains("build")) Build.Run(cache, Path.Combine("Tools", "GenreBuilder"), Path.Combine("Core", "Genres.json"));
