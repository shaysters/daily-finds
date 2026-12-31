using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>Why something was picked is kept in English with the pick. This shows it in the user's language.</summary>
public static class Reasons
{
    private static readonly (Regex Known, Func<string[], string> Show)[] All =
    [
        Make("A local artist with few known listeners.", _ => Words.Of("A local artist with few known listeners.")),
        Make("Local music from {place}, with few known listeners.", parts => Words.Of("Local music from {place}, with few known listeners.", Words.Place(parts[0]))),
        Make("A surprise day: {genre} is not one of your chosen genres.", parts => Words.Of("A surprise day: {genre} is not one of your chosen genres.", parts[0])),
        Make("A US chart hit from {year}, in {genre}.", parts => Words.Of("A US chart hit from {year}, in {genre}.", parts[0], parts[1])),
        Make("A US chart hit from {year}.", parts => Words.Of("A US chart hit from {year}.", parts[0])),
        Make("Nothing fit your hidden gems setting here, so this may not match it.", _ => Words.Of("Nothing fit your hidden gems setting here, so this may not match it.")),
        Make("Nothing fit your well known setting here, so this may not match it.", _ => Words.Of("Nothing fit your well known setting here, so this may not match it.")),
        Make("First released on this date in {year}.", parts => Words.Of("First released on this date in {year}.", parts[0])),
        Make("One of the best-known songs by {name}, going by listeners on Deezer.", parts => Words.Of("One of the best-known songs by {name}, going by listeners on Deezer.", parts[0])),
        Make("One of the best-known albums by {name}, going by listeners on Deezer.", parts => Words.Of("One of the best-known albums by {name}, going by listeners on Deezer.", parts[0])),
        Make("No genre is listed.", _ => Words.Of("No genre is listed.")),
        Make("Titled in one of the country's own languages.", _ => Words.Of("Titled in one of the country's own languages.")),
        Make("Found through a song titled in one of the country's own languages.", _ => Words.Of("Found through a song titled in one of the country's own languages.")),
        Make("Titled in {language}.", parts => Words.Of("Titled in {language}.", Words.Place(parts[0]))),
        Make("Found through a song titled in {language}.", parts => Words.Of("Found through a song titled in {language}.", Words.Place(parts[0]))),
        Make("From a friend.", _ => Words.Of("From a friend.")),
        Make("From {name}.", parts => Words.Of("From {name}.", Words.Place(parts[0])))
    ];

    private static (Regex, Func<string[], string>) Make(string english, Func<string[], string> show) =>
        (new("^" + Regex.Replace(Regex.Escape(english), @"\\\{[a-z]+\}", "(.+?)") + "(?: |$)", RegexOptions.CultureInvariant), show);

    /// <summary>A sentence that is not known, from an older version for example, stays as it is.</summary>
    public static string Show(string stored)
    {
        if (Words.Now.Code == "en") return stored;
        var shown = new List<string>();
        while (stored != "")
        {
            var (match, show) = All.Select(row => (Match: row.Known.Match(stored), row.Show)).FirstOrDefault(row => row.Match.Success);
            if (match == null) { shown.Add(stored); break; }
            shown.Add(show([.. match.Groups.Values.Skip(1).Select(group => group.Value)]));
            stored = stored[match.Length..];
        }
        return string.Join(' ', shown);
    }
}
