namespace DailyFinds;

/// <summary>Reads files only, and never sets the language the other tests run in.</summary>
public class WordsTests
{
    private const string File = """
        Language: polski
        Code: pl

        ## Today
        # The first line of the list
        EN: Song: {title} by {artist}
        PL: Utwór: {title}, wykonawca: {artist}

        EN: Search {place}
        PL:

        EN one: {count} day
        EN: {count} days
        PL one: {count} dzień
        PL few: {count} dni
        PL many: {count} dni!
        """;

    private static Language Read(string text) => Language.Read(text);

    [Fact]
    public void AWholeSentenceIsTranslatedWithItsPartsInAnyOrder()
    {
        var polish = Read(File.Replace("Utwór: {title}, wykonawca: {artist}", "{artist} i {title}"));
        Assert.Equal("Anna i Blue {artist} Song", polish.Of("Song: {title} by {artist}", "Blue {artist} Song", "Anna"));
        Assert.Equal(("polski", "pl"), (polish.Name, polish.Code));
        Assert.Empty(polish.Problems);
    }

    [Fact]
    public void WhatIsNotTranslatedStaysEnglish()
    {
        var polish = Read(File);
        Assert.Equal("Search Deezer", polish.Of("Search {place}", "Deezer"));
        Assert.Equal("Never heard of", polish.Of("Never heard of"));
        Assert.Equal(1, polish.Missing);
        Assert.Equal("Song: A by B", Language.English.Of("Song: {title} by {artist}", "A", "B"));
        Assert.Equal("1 day", Language.English.Count("{count} day", "{count} days", 1));
        Assert.Equal("0 days", Language.English.Count("{count} day", "{count} days", 0));
    }

    [Theory]
    [InlineData(0, "0 dni!")]
    [InlineData(1, "1 dzień")]
    [InlineData(2, "2 dni")]
    [InlineData(4, "4 dni")]
    [InlineData(5, "5 dni!")]
    [InlineData(12, "12 dni!")]
    [InlineData(21, "21 dni!")]
    [InlineData(22, "22 dni")]
    [InlineData(112, "112 dni!")]
    public void NumbersGetTheFormPolishNeeds(int count, string expected) => Assert.Equal(expected, Read(File).Count("{count} day", "{count} days", count));

    [Fact]
    public void MistakesAreToldWithTheirLine()
    {
        var polish = Read(File.Replace("PL: Utwór: {title}, wykonawca: {artist}", "PL: Utwór: {tytul}").Replace("PL few: {count} dni\n", "").Replace("PL few: {count} dni\r\n", ""));
        Assert.Equal(["Line 7: {title} and {artist} are missing.", "Line 7: {tytul} is not in the English line.", "Line 12: the \"few\" line is missing."], polish.Problems);
        // A sentence with a mistake is not used, because something would be missing from it.
        Assert.Equal("Song: A by B", polish.Of("Song: {title} by {artist}", "A", "B"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("PL: Something\nEN:\nEN one: x")]
    [InlineData("Language: polski\nCode: ../..\nEN: {\nPL: }{")]
    public void ABrokenFileNeverStopsTheApp(string text)
    {
        var read = Read(text);
        Assert.NotEmpty(read.Problems);
        Assert.Equal("Search Deezer", read.Of("Search {place}", "Deezer"));
    }

    [Fact]
    public void AFileNextToTheAppComesBeforeTheOneInside()
    {
        using var folder = new TempFolder();
        System.IO.File.WriteAllText(Path.Combine(folder.Path, "Polish.txt"), File);
        System.IO.File.WriteAllText(Path.Combine(folder.Path, "Notes.txt"), "Just notes.");
        var all = Languages.All(folder.Path);
        Assert.Equal("en", all[0].Code);
        Assert.Equal("Anna", all.Single(language => language.Code == "pl").Of("Song: {title} by {artist}", "x", "Anna").Split(": ")[^1]);
        Assert.DoesNotContain(all, language => language.Code == "");
        Assert.Equal("en", Languages.All(Path.Combine(folder.Path, "none"))[0].Code);
    }

    [Fact]
    public void TheChosenLanguageIsKept()
    {
        string user = Path.Combine(Path.GetTempPath(), "DailyFinds-" + Guid.NewGuid());
        Language[] all = [Language.English, Language.Read("Language: polski\nCode: pl")];
        try
        {
            Assert.Null(Languages.Chosen(user, all));
            Languages.Choose(user, all[1]);
            Assert.Equal("pl", Languages.Chosen(user, all)!.Code);
            // Its file may be gone since.
            Assert.Null(Languages.Chosen(user, [Language.English]));
        }
        finally { if (Directory.Exists(user)) Directory.Delete(user, true); }
        Assert.Equal("pl", Languages.Suggested(all, new("pl-PL")).Code);
        Assert.Equal("en", Languages.Suggested(all, new("de-DE")).Code);
    }
}
