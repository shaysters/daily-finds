namespace DailyFinds;

/// <summary>The first question of all: which language to use. It is asked in the language of the computer, and in English.</summary>
internal sealed class LanguageDialog : ChoiceDialog
{
    private readonly IReadOnlyList<Language> languages;
    internal ListBox Rows { get; } = new() { IntegralHeight = false };
    internal Language Chosen => languages[Math.Max(0, Rows.SelectedIndex)];

    internal LanguageDialog(IReadOnlyList<Language> languages, Language suggested) : base(AppInfo.Name, new(440, 280))
    {
        this.languages = languages;
        string asked = suggested.Of(Question);
        if (asked != Question) asked += " / " + Question;
        Text = asked;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        Rows.AccessibleName = asked;
        Rows.Items.AddRange([.. languages.Select(language => language.Name)]);
        Rows.SelectedIndex = Math.Max(0, languages.ToList().IndexOf(suggested));
        Cancel.Text = suggested.Of("Cancel");
        Fill(Ui.Stack(Rows, Ui.Label(asked), Rows));
        Shown += (_, _) => Rows.Focus();
    }


    private const string Question = "Choose your language";
    internal static string Asked => Words.Of("Choose your language");
}
