using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>One language the app can speak, read from a text file with the English sentence above each translation.</summary>
public sealed partial class Language
{
    private const string One = "one", Few = "few", Many = "many", Other = "other";
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> texts = new(StringComparer.Ordinal);
    private readonly List<string> problems = [];

    public static Language English { get; } = new() { Name = "English", Code = "en" };

    public string Name { get; private set; } = "";
    /// <summary>Two letters, such as pl. Empty when the file is not a translation.</summary>
    public string Code { get; private set; } = "";
    /// <summary>Who translated it, or empty.</summary>
    public string Translator { get; private set; } = "";
    /// <summary>What is wrong in the file, with the line, in English.</summary>
    public IReadOnlyList<string> Problems => problems;
    /// <summary>How many sentences have no translation yet.</summary>
    public int Missing { get; private set; }

    /// <summary>The forms this language has for sentences with a number.</summary>
    public IReadOnlyList<string> Forms => FormsOf(Code);
    public static IReadOnlyList<string> FormsOf(string code) => code switch { "pl" or "uk" or "ru" => [One, Few, Many], _ => [One, Other] };

    private string Form(int count) => Code switch
    {
        "pl" => count == 1 ? One : Low(count) ? Few : Many,
        "uk" or "ru" => count % 10 == 1 && count % 100 != 11 ? One : Low(count) ? Few : Many,
        _ => count == 1 ? One : Other
    };
    private static bool Low(int count) => count % 10 is >= 2 and <= 4 && count % 100 is not (>= 12 and <= 14);

    public CultureInfo Culture => Code == "en" ? CultureInfo.CurrentCulture : CultureInfo.GetCultureInfo(Code);

    /// <param name="english">The whole English sentence. Its parts have names, such as {title}.</param>
    /// <param name="parts">What goes in, in the order of the English sentence.</param>
    public string Of(string english, params ReadOnlySpan<object?> parts) => Fill(texts.GetValueOrDefault(english)?.GetValueOrDefault("") ?? english, english, parts);

    /// <param name="parts">What goes in after {count}, which always comes first.</param>
    public string Count(string one, string many, int count, params ReadOnlySpan<object?> parts) =>
        Fill(texts.GetValueOrDefault(many)?.GetValueOrDefault(Form(count)) ?? (count == 1 ? one : many), many, [count, .. parts]);

    /// <summary>In one go, so a title that holds {artist} stays as it is.</summary>
    private static string Fill(string text, string english, ReadOnlySpan<object?> parts)
    {
        if (parts.Length == 0) return text;
        string[] names = Names(english), values = new string[parts.Length];
        for (int at = 0; at < parts.Length; at++) values[at] = parts[at]?.ToString() ?? "";
        return Part().Replace(text, part => Array.IndexOf(names, part.Value) is >= 0 and var at && at < values.Length ? values[at] : part.Value);
    }

    internal static string[] Names(string text) => [.. Part().Matches(text).Select(part => part.Value).Distinct()];

    /// <summary>Never fails. A sentence with a mistake stays English, and the mistake is in Problems.</summary>
    public static Language Read(string file)
    {
        var made = new Language();
        string? one = null, english = null;
        int start = 0;
        var forms = new Dictionary<string, (string Text, int Line)>();
        var all = file.ReplaceLineEndings("\n").Split('\n');
        for (int at = 0; at < all.Length; at++)
        {
            string line = all[at].Trim().TrimStart('\uFEFF');
            if (line == "" || line[0] == '#') continue;
            var found = Line().Match(line);
            if (!found.Success) { made.problems.Add($"Line {at + 1}: this is not an EN or translation line."); continue; }
            string name = found.Groups["name"].Value, form = found.Groups["form"].Value, text = found.Groups["text"].Value.Trim();
            switch (name)
            {
                case "Language": made.Name = text; break;
                case "Code": if (CodeSigns().IsMatch(text)) made.Code = text; break;
                case "Translator": made.Translator = text; break;
                case "EN" when form == One: Finish(); one = text; start = at + 1; break;
                case "EN": if (english != null) Finish(); english = text; if (one == null) start = at + 1; break;
                default:
                    if (english == null) { made.problems.Add($"Line {at + 1}: there is no English line above this one."); break; }
                    if (made.Code != "" && !name.Equals(made.Code, StringComparison.OrdinalIgnoreCase)) { made.problems.Add($"Line {at + 1}: this should start with {made.Code.ToUpperInvariant()}."); break; }
                    if (!forms.TryAdd(form, (text, at + 1))) made.problems.Add($"Line {at + 1}: this line is here twice.");
                    break;
            }
        }
        Finish();
        if (made.Code == "" || made.Name == "") made.problems.Insert(0, "The file needs a Language line and a Code line at the top.");
        return made;

        void Finish()
        {
            if (english is { Length: > 0 } sentence) made.Add(sentence, one != null, forms, start);
            (one, english) = (null, null);
            forms.Clear();
        }
    }

    private void Add(string english, bool counted, Dictionary<string, (string Text, int Line)> given, int start)
    {
        if (given.Values.All(row => row.Text == "")) { Missing++; return; }
        bool right = true;
        foreach (string form in counted ? Forms : [""])
        {
            if (given.TryGetValue(form, out var row) && row.Text != "") continue;
            problems.Add(form == "" ? $"Line {start}: the translation is missing." : $"Line {start}: the \"{form}\" line is missing.");
            right = false;
        }
        string[] needed = Names(english);
        foreach (var (form, (text, line)) in given)
        {
            if (text == "") continue;
            string[] used = Names(text);
            // "One day" can do without the number.
            string[] lost = [.. needed.Except(used).Where(name => !(form == One && name == "{count}"))], strange = [.. used.Except(needed)];
            if (lost.Length > 0) problems.Add($"Line {line}: {string.Join(" and ", lost)} {(lost.Length == 1 ? "is" : "are")} missing.");
            if (strange.Length > 0) problems.Add($"Line {line}: {string.Join(" and ", strange)} {(strange.Length == 1 ? "is" : "are")} not in the English line.");
            right &= lost.Length + strange.Length == 0;
        }
        if (right) texts[english] = given.ToFrozenDictionary(row => row.Key, row => row.Value.Text);
    }

    [GeneratedRegex(@"\{[a-z]+\}")]
    private static partial Regex Part();
    [GeneratedRegex(@"^(?<name>[A-Za-z]+)(?: (?<form>one|few|many|other))?:(?<text>.*)$")]
    private static partial Regex Line();
    [GeneratedRegex(@"^[a-z]{2}\z")]
    private static partial Regex CodeSigns();
}

/// <summary>The languages there are: English, those inside the app, and files in a folder next to it.</summary>
public static class Languages
{
    public const string Folder = "Translations";

    private const string Saved = "Language.txt";

    /// <summary>The language that was chosen, or null when none was, or it is not there any more.</summary>
    public static Language? Chosen(string user, IReadOnlyList<Language> all)
    {
        try { return File.ReadAllText(Path.Combine(user, Saved)).Trim() is var code ? all.FirstOrDefault(language => language.Code == code) : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Choose(string user, Language language)
    {
        Directory.CreateDirectory(user);
        File.WriteAllText(Path.Combine(user, Saved), language.Code);
    }

    /// <summary>The one the computer is set to, or English.</summary>
    public static Language Suggested(IReadOnlyList<Language> all, CultureInfo system) => all.FirstOrDefault(language => language.Code == system.TwoLetterISOLanguageName) ?? Language.English;

    /// <param name="folder">Where a translator keeps files to try. A file there comes before the one inside the app.</param>
    public static IReadOnlyList<Language> All(string? folder)
    {
        var found = new Dictionary<string, Language>();
        var core = typeof(Languages).Assembly;
        foreach (string name in core.GetManifestResourceNames().Where(name => name.StartsWith("DailyFinds.Languages.", StringComparison.Ordinal)).Order())
        {
            using var file = new StreamReader(core.GetManifestResourceStream(name)!);
            Take(Language.Read(file.ReadToEnd()));
        }
        try
        {
            if (Directory.Exists(folder)) foreach (string path in Directory.GetFiles(folder, "*.txt").Order(StringComparer.Ordinal)) Take(Language.Read(File.ReadAllText(path)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return [Language.English, .. found.Values];

        void Take(Language language) { if (language.Code is not ("" or "en") && language.Name != "") found[language.Code] = language; }
    }
}

/// <summary>What the app says, in the chosen language.</summary>
public static class Words
{
    /// <summary>Set once, before anything is shown.</summary>
    public static Language Now { get; private set; } = Language.English;

    public static void Use(Language language)
    {
        Now = language;
        if (language.Code == "en") return;
        // Dates, days of the week and times follow along, also on other threads.
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = language.Culture;
    }

    public static string Of(string english, params ReadOnlySpan<object?> parts) => Now.Of(english, parts);
    public static string Count(string one, string many, int count, params ReadOnlySpan<object?> parts) => Now.Count(one, many, count, parts);
    /// <summary>A country, region or genre family, which is kept in English everywhere else.</summary>
    public static string Place(string? english) => english is null or "" ? "" : Now.Of(english);
}
