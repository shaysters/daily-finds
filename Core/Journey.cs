using System.Text;

namespace DailyFinds;

/// <summary>Looks back at everything the user was given. It is only ever read, and never changes what comes next.</summary>
public static class Journey
{
    public static string Text(Library library, GenreCatalogue genres, DateOnly today)
    {
        var days = library.Days.Where(day => day.Date <= today).OrderBy(day => day.Date).ToArray();
        var all = days.SelectMany(day => day.Picks.Concat(day.OnThisDay is { } old ? [old] : []).Select(pick => (day.Date, Pick: pick))).ToArray();
        if (all.Length == 0) return "Your journey starts with your first picks.";
        int Of(PickKind kind) => all.Count(row => row.Pick.Kind == kind);
        int old = days.Count(day => day.OnThisDay != null), friends = library.Finds.Count(find => find.From != null);
        var countries = all.Where(row => row.Pick.CountryName != null).ToArray();
        var named = all.Where(row => row.Pick.GenreName != "").ToArray();
        var families = named.Select(row => genres.Find(row.Pick.GenreId)?.Family).OfType<string>().ToArray();
        // The year of an artist is when they started, not when the music is from.
        var eras = all.Where(row => row.Pick is { Kind: not PickKind.Artist, Year: not null }).Select(row => Choices.EraOf(row.Pick.Year!.Value)).ToArray();

        var text = new StringBuilder();
        void Line(string line) => text.Append(line).Append("\r\n");
        Line($"{Count(all.Length, "discovery", "discoveries")} in {Count(days.Length, "day", "days")}, since {days[0].Date:D}.");
        Line($"Songs: {Of(PickKind.Song)}. Artists: {Of(PickKind.Artist)}. Albums: {Of(PickKind.Album)}{(old > 0 ? $", with {old} from On this day" : "")}.");
        Line($"Different artists: {all.Select(row => row.Pick.ArtistIds.FirstOrDefault() ?? row.Pick.ArtistName).Distinct().Count()}.");
        Line($"Countries: {countries.DistinctBy(row => row.Pick.CountryCode is { } code ? Country.Whole(code) : row.Pick.CountryName).Count()}, counting only picks that were found through their country.");
        Line($"Genres: {named.DistinctBy(row => row.Pick.GenreName).Count()}, from {Count(families.Distinct().Count(), "family", "families")}.");
        Line($"Decades: {eras.Distinct().Count()}.");
        Line($"Saved to Finds: {library.Finds.Count}{(friends > 0 ? $", with {friends} from friends" : "")}.");

        var newest = countries.DistinctBy(row => row.Pick.CountryName).Reverse().Take(5).ToArray();
        if (newest.Length > 0) Line("\r\nNewest countries and regions:");
        foreach (var (date, pick) in newest) Line($"{pick.CountryName}, on {date:D}, with {Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)}");
        List("Countries and regions", countries.Select(row => row.Pick.CountryName!));
        if (eras.Length > 0) Line("\r\nAll your decades:");
        foreach (var era in eras.GroupBy(era => era).OrderBy(group => group.Key)) Line($"{(era.Key == 0 ? "Before 1950" : era.Key + "s")}: {era.Count()}");
        List("Genre families", families);
        List("Genres", named.Select(row => row.Pick.GenreName));
        return text.ToString().TrimEnd();

        void List(string title, IEnumerable<string> names)
        {
            var groups = names.GroupBy(name => name).OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (groups.Length > 0) Line($"\r\nAll your {title.ToLowerInvariant()}:");
            foreach (var group in groups) Line($"{group.Key}: {group.Count()}");
        }
    }

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
}
