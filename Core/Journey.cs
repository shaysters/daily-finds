using System.Text;

namespace DailyFinds;

/// <summary>Looks back at everything the user was given. It is only ever read, and never changes what comes next.</summary>
public static class Journey
{
    public static string Text(Library library, GenreCatalogue genres, DateOnly today)
    {
        var days = library.Days.Where(day => day.Date <= today).OrderBy(day => day.Date).ToArray();
        var all = days.SelectMany(day => day.Picks.Concat(day.OnThisDay is { } old ? [old] : []).Select(pick => (day.Date, Pick: pick))).ToArray();
        if (all.Length == 0) return Words.Of("Your journey starts with your first picks.");
        int Of(PickKind kind) => all.Count(row => row.Pick.Kind == kind);
        int old = days.Count(day => day.OnThisDay != null), friends = library.Finds.Count(find => find.From != null);
        var countries = all.Where(row => row.Pick.CountryName != null && !Country.Language(row.Pick.CountryCode)).ToArray();
        var named = all.Where(row => row.Pick.GenreName != "").ToArray();
        var families = named.Select(row => genres.Find(row.Pick.GenreId)?.Family).OfType<string>().ToArray();
        // The year of an artist is when they started, not when the music is from.
        var eras = all.Where(row => row.Pick is { Kind: not PickKind.Artist, Year: not null }).Select(row => Choices.EraOf(row.Pick.Year!.Value)).ToArray();

        var text = new StringBuilder();
        void Line(string line) => text.Append(line).Append("\r\n");
        Line(Words.Of("Discoveries: {count}. Days: {days}. The first was on {date}.", all.Length, days.Length, days[0].Date.ToString("D")));
        Line(old > 0 ? Words.Of("Songs: {songs}. Artists: {artists}. Albums: {albums}, with {old} from On this day.", Of(PickKind.Song), Of(PickKind.Artist), Of(PickKind.Album), old)
            : Words.Of("Songs: {songs}. Artists: {artists}. Albums: {albums}.", Of(PickKind.Song), Of(PickKind.Artist), Of(PickKind.Album)));
        Line(Words.Of("Different artists: {count}.", all.Select(row => row.Pick.ArtistIds.FirstOrDefault() ?? row.Pick.ArtistName).Distinct().Count()));
        Line(Words.Of("Countries: {count}, counting only picks that were found through their country.", countries.DistinctBy(row => row.Pick.CountryCode is { } code ? Country.Whole(code) : row.Pick.CountryName).Count()));
        Line(Words.Of("Genres: {count}. Genre families: {families}.", named.DistinctBy(row => row.Pick.GenreName).Count(), families.Distinct().Count()));
        Line(Words.Of("Decades: {count}.", eras.Distinct().Count()));
        Line(friends > 0 ? Words.Of("Saved to Finds: {count}, with {friends} from friends.", library.Finds.Count, friends) : Words.Of("Saved to Finds: {count}.", library.Finds.Count));

        var newest = countries.DistinctBy(row => row.Pick.CountryName).Reverse().Take(5).ToArray();
        if (newest.Length > 0) Line("\r\n" + Words.Of("Newest countries and regions:"));
        foreach (var (date, pick) in newest) Line(Words.Of("{place}, on {date}, with {name}", Words.Place(pick.CountryName), date.ToString("D"), Picker.NameOf(pick.Kind, pick.Title, pick.ArtistName)));
        List(Words.Of("All your countries and regions:"), countries.Select(row => Words.Place(row.Pick.CountryName)));
        List(Words.Of("Music found by its language:"), all.Where(row => Country.Language(row.Pick.CountryCode)).Select(row => Words.Place(row.Pick.CountryName)));
        if (eras.Length > 0) Line("\r\n" + Words.Of("All your decades:"));
        foreach (var era in eras.GroupBy(era => era).OrderBy(group => group.Key)) Line($"{SettingsText.Era(era.Key)}: {era.Count()}");
        List(Words.Of("All your genre families:"), families.Select(Words.Place));
        List(Words.Of("All your genres:"), named.Select(row => row.Pick.GenreName));
        return text.ToString().TrimEnd();

        void List(string title, IEnumerable<string> names)
        {
            var groups = names.GroupBy(name => name).OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (groups.Length > 0) Line("\r\n" + title);
            foreach (var group in groups) Line($"{group.Key}: {group.Count()}");
        }
    }
}
