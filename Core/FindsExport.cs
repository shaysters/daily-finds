using System.Globalization;
using System.Text;

namespace DailyFinds;

public static class FindsExport
{
    public static string Text(IEnumerable<Find> finds)
    {
        var text = new StringBuilder();
        foreach (var find in finds)
        {
            text.Append(ShareText.Line(find.Pick)).Append("\r\nFound on ").Append(find.Found.ToString("D", CultureInfo.CurrentCulture)).Append("\r\n");
            if (find.From != null) text.Append("From ").Append(find.From).Append("\r\n");
            if (find.Note != "") text.Append("Note: ").Append(find.Note).Append("\r\n");
            text.Append("\r\n");
        }
        return text.ToString();
    }

    public static string Csv(IEnumerable<Find> finds)
    {
        var text = new StringBuilder("Date,Kind,Title,Artist,Year,Genre,Note,From\r\n");
        foreach (var find in finds)
            text.AppendJoin(',', new[]
            {
                find.Found.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), find.Pick.Kind.ToString(), Cell(find.Pick.Title), Cell(find.Pick.ArtistName),
                find.Pick.Year?.ToString(CultureInfo.InvariantCulture), Cell(find.Pick.GenreName), Cell(find.Note), Cell(find.From ?? "")
            }).Append("\r\n");
        return text.ToString();
    }

    /// <summary>A leading apostrophe stops a spreadsheet from running a name as a formula.</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
