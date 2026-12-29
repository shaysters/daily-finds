using System.Text.RegularExpressions;

namespace DailyFinds;

/// <summary>Tells what changed, from the changelog that comes with the app.</summary>
public static partial class WhatsNew
{
    public static string Title => Words.Of("What's new");

    private static readonly Lazy<string> Changelog = new(() =>
    {
        using var file = new StreamReader(typeof(WhatsNew).Assembly.GetManifestResourceStream("DailyFinds.Changelog.md")!);
        return file.ReadToEnd();
    });

    /// <summary>What this version changed.</summary>
    /// <param name="app">Mac, Linux or Android, or nothing for Windows.</param>
    public static string Now(string app, Version version) =>
        Sections(Changelog.Value, app).Where(part => part.Version == Short(version)).Select(part => part.Text).FirstOrDefault() ?? Words.Of("There are no notes for this version.");

    /// <summary>What to tell after an update, once. Null when there is nothing to tell. Ask before the first choices are saved, because someone new did not update.</summary>
    public static string? Take(Library library, string app, Version version)
    {
        var last = library.SeenVersion;
        if (last != null && last >= Short(version)) return null;
        string text = !library.HasChoices ? "" : last == null ? Now(app, version) : Since(Changelog.Value, app, last, version);
        library.SaveSeenVersion(Short(version));
        return text == "" ? null : Words.Of("Daily Finds has been updated to version {version}.", Short(version)) + "\n\n" + text;
    }

    internal static string Since(string changelog, string app, Version after, Version version) =>
        string.Join("\n\n", Sections(changelog, app).Where(part => part.Version > Short(after) && part.Version <= Short(version)).Select(part => part.Text));

    /// <summary>The notes of a version that can be downloaded: what changed, without how to install it, which the app says itself.</summary>
    public static string Plain(string notes)
    {
        string text = Install().Replace(notes.ReplaceLineEndings("\n"), "");
        text = Signs().Replace(text, "").Trim();
        return text == "" ? Words.Of("There are no notes for this version.") : text;
    }

    private static Version Short(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    private static IEnumerable<(Version Version, string Text)> Sections(string changelog, string app)
    {
        foreach (string part in changelog.ReplaceLineEndings("\n").Split("\n## ").Skip(1))
        {
            int end = part.IndexOf('\n');
            if (end < 0) continue;
            string name = part[..end].Split(" - ")[0].Trim();
            if (app != "") { if (!name.StartsWith(app + " ", StringComparison.Ordinal)) continue; name = name[(app.Length + 1)..]; }
            if (Version.TryParse(name, out var version)) yield return (Short(version), Words.Of("Version {version}:", name) + $"\n{Signs().Replace(part[end..], "").Trim()}");
        }
    }

    [GeneratedRegex(@"^#+\s*(?:Install|Downloads?)\b.*\z", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Install();
    // They only mark headings and bold text.
    [GeneratedRegex(@"^#+\s*|\*\*|`", RegexOptions.Multiline)]
    private static partial Regex Signs();
}
