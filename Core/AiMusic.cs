using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>How sure the community lists are that an artist is AI, from least to most.</summary>
public enum AiLevel { None, Possibly, Uses, Artist }

/// <summary>What to do with AI artists.</summary>
public enum AiChoice { Warn, LeaveOut }

/// <summary>Tells AI artists apart, from what MusicBrainz and Soul Over AI say. A wrong warning hurts a real musician, so every doubt counts for the artist.</summary>
public static partial class AiMusic
{
    /// <summary>Songs and albums from before this year are not AI, whatever is said about the name.</summary>
    private const int FirstYear = 2016;

    // Someone who began before this has a career, and single tracks or covers made with AI are what people vote about then.
    private const int FirstVotedYear = 2020, EnoughVotes = 2;

    /// <summary>What whoever shared the music wrote about it themselves.</summary>
    internal static AiLevel Tagged(IEnumerable<string> tags) => tags.Any(tag => Votes.Contains(tag.Replace('-', ' ').ToLowerInvariant())) ? AiLevel.Possibly : AiLevel.None;

    private static readonly HashSet<string> Votes = ["ai", "ai generated", "ai music", "ai artist", "ai band", "ai generated music", "generative ai", "ai slop", "suno", "suno ai", "udio", "made with ai", "artificial intelligence"];

    private static readonly Lazy<Dictionary<string, AiLevel>> Pages = new(() =>
    {
        using var file = typeof(AiMusic).Assembly.GetManifestResourceStream("DailyFinds.AiArtists.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, AiLevel>>(file)!;
    });

    // Ai is also a common name, so what follows it decides.
    [GeneratedRegex(@"^\s*A\.?I\.?\s*$|\bgenerative AI\b|\bSuno AI\b|\bA\.?I\b\.?\??[\s\-\u2010\u2011]*(?:\w+[\s\-\u2010\u2011/]+)?(?:generated|powered|composed|created|made|music|artist|band|group|project|character|persona|singer|vocalist|musician|rapper|producer|creator|vtuber|songs?|slop|scam|impersonat(?:ion|or)|rock|metal|techno|breakcore|deathcore)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Said();

    // Here only capitals are AI, since "with Ai" is a person.
    [GeneratedRegex(@"\b(?:using|with|by|through|via) (?:generative )?AI\b(?! \p{Lu}\p{Ll})", RegexOptions.CultureInvariant)]
    private static partial Regex MadeWith();

    [GeneratedRegex(@"\b(?:not|no|non|never|without|anti)\b[^.;]*?\bA\.?I\b|\bAI\b.*\b(?:research\w*|scientist|engineer|founder|critic|activist)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Denied();

    [GeneratedRegex(@"\?|\b(?:possibl[ey]|presumabl[ey]|probabl[ey]|likely|suspected|supposed(?:ly)?|alleged(?:ly)?|maybe|perhaps|might|may be|seems|apparently)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Unsure();

    [GeneratedRegex(@"^https?://(?:open\.(?<site>spotify)\.com/(?:intl-\w+/)?artist/|(?:geo\.)?(?:music|itunes)\.(?<site>apple)\.com/(?:\w+/)?artist/(?:[^/?]+/)?(?:id)?)(?<id>\w+)/?(?:[?#].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistPage();

    /// <summary>What a short MusicBrainz description says.</summary>
    public static AiLevel Described(string? comment) => comment == null || Denied().IsMatch(comment) || !Said().IsMatch(comment) && !MadeWith().IsMatch(comment) ? AiLevel.None
        : Unsure().IsMatch(comment) ? AiLevel.Possibly : AiLevel.Artist;

    /// <summary>What Soul Over AI says about exactly these artist pages. Names are never compared, because many artists share one.</summary>
    internal static AiLevel Listed(IEnumerable<string?> addresses) => addresses.OfType<string>().Select(address => ArtistPage().Match(address)).Where(page => page.Success)
        .Select(page => Pages.Value.GetValueOrDefault($"{page.Groups["site"].Value.ToLowerInvariant()}:{page.Groups["id"].Value}")).DefaultIfEmpty().Max();

    /// <param name="artist">An artist as MusicBrainz gives it, with links and tags.</param>
    internal static AiLevel Read(JsonNode artist)
    {
        var level = Max(Described(artist.Str("disambiguation")), Listed(artist.Rows("relations").Select(link => link.Str("url", "resource"))));
        bool career = artist.At("life-span")?.Year("begin") < FirstVotedYear;
        return level == AiLevel.None && !career && artist.Rows("tags").Any(tag => tag.Int("count") >= EnoughVotes && Votes.Contains((tag.Str("name") ?? "").Replace('-', ' ').ToLowerInvariant()))
            ? AiLevel.Possibly : level;
    }

    internal static AiLevel Max(AiLevel one, AiLevel other) => one > other ? one : other;

    internal static bool TooOld(PickKind kind, int? year) => kind != PickKind.Artist && year < FirstYear;

    /// <summary>What was known when it was picked, or learned since.</summary>
    public static AiLevel Of(Pick pick, Library library) => TooOld(pick.Kind, pick.Year) ? AiLevel.None
        : pick.ArtistIds.Select(id => library.Pages(id)?.Ai ?? AiLevel.None).Append(pick.Ai).Max();

    /// <summary>A few words, heard before the name.</summary>
    public static string? Label(AiLevel level) => level switch { AiLevel.Artist => Words.Of("AI artist"), AiLevel.Uses => Words.Of("artist uses AI"), AiLevel.Possibly => Words.Of("possibly AI"), _ => null };

    public static string? Sentence(AiLevel level) => level switch
    {
        AiLevel.Artist => Words.Of("AI artist: community music lists say this artist's music is made with AI."),
        AiLevel.Uses => Words.Of("This artist uses AI: a community music list says they have told so themselves. How much is AI is not always known."),
        AiLevel.Possibly => Words.Of("Possibly AI: people on community music lists think so, but it is not certain and can be wrong."),
        _ => null
    };
}
