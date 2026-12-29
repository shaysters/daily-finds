using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DailyFinds;

public static partial class Names
{
    // Traditional Chinese characters, and the simplified one for each.
    private static readonly Lazy<Dictionary<char, char>> Simplified = new(() =>
    {
        using var file = new StreamReader(typeof(Names).Assembly.GetManifestResourceStream("DailyFinds.Hanzi.txt")!);
        string from = file.ReadLine()!, to = file.ReadLine()!;
        return from.Zip(to).ToDictionary(pair => pair.First, pair => pair.Second);
    });

    // Letters that are one and the same to a reader, or that others often write for each other.
    private static string Plain(char letter) => letter switch
    {
        'ß' => "ss", 'æ' => "ae", 'œ' => "oe", 'þ' => "th", 'ø' => "o", 'ł' => "l", 'đ' or 'ð' => "d", 'ı' => "i", 'ς' => "σ",
        // Arabic and Persian forms, and the line that only makes a word wider.
        'ى' or 'ی' => "ي", 'ک' => "ك", 'ة' => "ه", 'ـ' => "",
        >= 'ァ' and <= 'ヶ' => ((char)(letter - 0x60)).ToString(),
        >= '\u4E00' and <= '\u9FFF' => (Simplified.Value.TryGetValue(letter, out char simple) ? simple : letter).ToString(),
        _ => letter.ToString()
    };

    /// <summary>True when every letter is a Latin one.</summary>
    internal static bool Latin(string value) => value.Any(char.IsLetter) && value.Where(char.IsLetter).All(letter => letter < '\u0250' || letter is >= '\u1E00' and <= '\u1EFF');

    /// <summary>True when one is in Latin letters and the other is not, so that comparing them says nothing.</summary>
    internal static bool OtherAlphabet(string? left, string? right) =>
        left != null && right != null && (Latin(left) && right.Any(Foreign) || Latin(right) && left.Any(Foreign));

    private static bool Foreign(char letter) => char.IsLetter(letter) && letter is >= '\u0370' and not (>= '\u1E00' and <= '\u1EFF');

    /// <summary>Letters and digits only, without case, accents or other ways to write the same letter, for comparing names.</summary>
    public static string Key(string value)
    {
        var key = new StringBuilder();
        char last = ' ';
        foreach (char letter in Sound(value).Replace("&", "and").Normalize(NormalizationForm.FormKD))
        {
            bool mark = char.GetUnicodeCategory(letter) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
            // Up to Arabic, marks are accents or optional vowels. In later scripts, such as Hindi and Thai, they make a different word.
            if (mark ? last >= '\u0750' : char.IsLetterOrDigit(letter) || char.IsSurrogate(letter)) key.Append(Plain(char.ToLowerInvariant(letter)));
            if (!mark) last = letter;
        }
        return key.Length > 0 ? key.ToString() : Sound(value).Trim().ToLowerInvariant();
    }

    // A code that can never be a letter, or half of one, makes comparing impossible. FE00 to FE0F only choose the look of the sign before them.
    private static string Sound(string value)
    {
        var sound = new StringBuilder(value.Length);
        foreach (var sign in value.EnumerateRunes())
            if ((sign.Value & 0xFFFE) != 0xFFFE && sign.Value is not (>= 0xFDD0 and <= 0xFDEF or >= 0xFE00 and <= 0xFE0F)) sound.Append(sign);
        return sound.ToString();
    }

    /// <summary>Exact match, except that a remaster is the same music and "The" at the start does not count.</summary>
    public static bool Same(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right) && Core(left) == Core(right);

    /// <summary>The same for names such as "Title by Artist". Each part is compared by itself, because a title can be only a sign, such as ÷.</summary>
    public static bool SameWork(string? left, string? right)
    {
        if (left == null || right == null) return false;
        int one = left.LastIndexOf(" by ", StringComparison.Ordinal), other = right.LastIndexOf(" by ", StringComparison.Ordinal);
        return one <= 0 || other <= 0 ? Same(left, right) : Same(left[..one], right[..other]) && Same(left[(one + 4)..], right[(other + 4)..]);
    }

    /// <summary>An artist's name for comparing, where "The" at the start does not count.</summary>
    internal static string Artist(string value) => Key(Article().Replace(value, ""));

    private static string Core(string value) => Key(Article().Replace(Remaster().Replace(value, ""), ""));

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*\bremaster[^\)\]]*[\)\]]|\s+-\s+[^-]*\bremaster.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Remaster();

    [GeneratedRegex(@"^\s*the\s+(?=\S)", RegexOptions.IgnoreCase)]
    private static partial Regex Article();
}
