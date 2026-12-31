"""Makes the file a translator fills in, from every sentence in the source.

python -X utf8 scripts/translate.py polski pl "Kewin Wysocki" out.txt [filled-in.txt]

With a filled-in file, what it holds already is kept, and out-new.txt lists only the sentences that are new or changed.
"""
import ctypes, json, re, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
FORMS = {"pl": ["one", "few", "many"], "uk": ["one", "few", "many"], "ru": ["one", "few", "many"]}
EXAMPLES = {"one": "1", "few": "2, 3, 4, 22, 23", "many": "0, 5 to 21, 25", "other": "0, 2 and more"}
TEXT = r'"((?:[^"\\]|\\.)*)"'
CALL = re.compile(r'Words\.(?:Of\(' + TEXT + r'|Count\(' + TEXT + r',\s*' + TEXT + ')|(?<![\\w])Make\\(' + TEXT)

# In the order someone meets them: file, heading, where it appears.
SECTIONS = [
    ("Windows/LanguageDialog.cs", "First start: the language", "The very first window."),
    ("Windows/SettingsDialog.cs", "First start and Settings", "The setup window and the Settings window share these. The pages are tabs: Picks, Genres, Countries, Eras, Music, Platforms, App."),
    ("Core/SettingsText.cs", "Settings: choices and explanations", "Checkboxes and options, and the text that explains them."),
    ("Core/Models.cs", "Settings: what is chosen", "Short messages about the choices, and the Never again list."),
    ("Core/TickModel.cs", "Settings: genre and country lists", "How many are ticked. {group} is a genre family, such as Rock, or a part of the world, such as Africa."),
    ("Windows/TickTree.cs", "Settings: finding a genre or country", "The search box and buttons above the lists."),
    ("Windows/MainForm.cs", "The main window", "Menus, tabs, buttons and the messages in the status line, which a screen reader reads out."),
    ("Windows/PickPage.cs", "Buttons under a list of picks", ""),
    ("Core/PickLists.cs", "Rows and details of picks", "A pick is the song, artist or album the app found for the day. A day's picks never change."),
    ("Core/ShareText.cs", "A pick in one line, and its details", ""),
    ("Core/Reasons.cs", "Why something was picked", "Shown in the details of a pick."),
    ("Core/ArtistGuide.cs", "About an artist", "Shown after the details of a pick. These small parts are put together like this: Artist from Ghana, born in 1950, died in 2001."),
    ("Core/Platforms.cs", "The Open on menu", "{place} is the name of a website, such as Spotify."),
    ("Core/Shops.cs", "The Support the artist menu", "{place} is the name of a shop. The first part and the part about what is sold stand in one row: Album page on Bandcamp, downloads, and often CDs, vinyl or cassettes."),
    ("Core/FreeMusic.cs", "Free music and its licences", ""),
    ("Core/AiMusic.cs", "Warnings about AI music", "The short ones come before a name in a list: Song, possibly AI: Title by Name."),
    ("Core/Picker.cs", "Finding music", "{title} by {artist} is how every song and album is named in the app."),
    ("Core/DayService.cs", "When settings cannot be read", ""),
    ("Core/JsonStore.cs", "When a file cannot be read", ""),
    ("Windows/StartDialog.cs", "Where to start with an artist", "A window with an artist's best-known songs and albums."),
    ("Windows/NeverAgainDialog.cs", "Never again", "The window that asks what should never come up again."),
    ("Windows/BlockedDialog.cs", "The Never again list", ""),
    ("Windows/NoteDialog.cs", "Saving a find", "A find is a pick someone saved to come back to."),
    ("Windows/SendDialog.cs", "Send to a friend", ""),
    ("Core/FindMessage.cs", "The message a friend gets", ""),
    ("Core/FindsExport.cs", "The file with exported finds", "The single words are the headings of a spreadsheet."),
    ("Core/Journey.cs", "Your music journey", "A page with totals of everything that was discovered."),
    ("Core/Closing.cs", "Closing the app", ""),
    ("Core/WhatsNew.cs", "What's new", "The notes themselves stay in English."),
    ("Core/SyncPage.cs", "Syncing: what the windows say", "Syncing keeps finds and picks the same on all devices of one person."),
    ("Windows/SyncDialogs.cs", "Syncing: the windows", "Syncing keeps finds and picks the same on all devices of one person."),
    ("Core/Syncing.cs", "Syncing: problems", ""),
    ("Core/CodeSync.cs", "Syncing: problems with a sync code", "A sync code is 30 digits that connect the devices of one person."),
    ("Core/Sync.cs", "Syncing: problems with a copy", ""),
    ("Core/WifiSync.cs", "Syncing on the same Wi-Fi", "One device shows a number, and it is typed on the other."),
    ("Core/DropboxSync.cs", "Syncing with Dropbox", ""),
    ("Core/GoogleSync.cs", "Syncing with Google", ""),
    ("Windows/UpdateDialog.cs", "Updates: the window", ""),
    ("Windows/UpdateWorker.cs", "Updates: installing", ""),
    ("Core/AppUpdate.cs", "Updates: problems", ""),
    ("Core/AppInfo.cs", "About and donating", ""),
    ("Windows/AccessibleControls.cs", "Text windows", ""),
    ("Windows/Ui.cs", "OK and Cancel", ""),
    ("Windows/Program.cs", "For translators", ""),
]
NOTES = {
    "Show": "Label of a drop-down list: show everything, songs, artists or albums.",
    "Sho&w:": "The same label, on screen.",
    "Pick": "The song, artist or album of the day.",
    "&Pick": "Menu about the selected pick, the song, artist or album of the day.",
    "Finds": "Name of a tab: everything the user saved.",
    "Views": "Read by screen readers: the name of the row of tabs.",
    "From": "Heading of a column: the friend it came from.",
    "Kind": "Heading of a column: song, artist or album.",
    "Each day, give me": "Heading above three checkboxes: A song, An artist, An album.",
    "A &song": "Under the heading Each day, give me.",
    "An &artist": "Under the heading Each day, give me.",
    "An a&lbum": "Under the heading Each day, give me.",
    "Music from": "Heading above the eras, such as Before 1950 and 1990s.",
    "{year}s": "A decade, such as 1990s.",
    "Light": "Appearance of the window.",
    "Dark": "Appearance of the window.",
    "Eras": "Name of a tab: the decades music comes from.",
    "Ctrl+Comma": "The key next to M.",
    "Text": "Read by screen readers: the name of a box with text to read.",
    "a friend": "Used in From {name}, when the friend gave no name.",
    "None of {all} ticked": "{all} is the number of all genres or countries.",
    "Picks": "Name of a tab in Settings: what to get each day. A pick is the song, artist or album of the day.",
    "R&B, soul and funk": "The & belongs to R&B here, and is not a menu letter.",
    "Start": "Button that ends the setup.",
    "Later": "Button that puts the update off.",
    "App": "Name of a tab in Settings: options for the app itself.",
    "Group": "A band.",
}
HELP = """\
# Daily Finds, translation into {name}.
#
# HOW IT WORKS
# Each English sentence has your line below it. Write your translation after {code}: and leave the EN line as it is.
# A line that starts with # is a note for you. The app never shows it.
# Whatever you leave empty stays in English, so you can try the app at any time.
#
# WORDS IN BRACKETS
# {{title}}, {{name}} and other words in curly brackets are filled in by the app. Keep them exactly as they are,
# in English, and put them wherever your sentence needs them.
# Names are filled in without changes, so choose a sentence that works with the basic form of a name.
#
# THE & SIGN
# In menus and on buttons, & comes before the letter that works with the Alt key: &File means Alt+F.
# Put it before any letter of your translation. Two buttons in one window should not share a letter.
#
# NUMBERS
# Sentences with a number have a line for each form:
{forms}
#
# TRYING IT
# 1. Save this file as {file}, in the folder Translations, next to DailyFinds.exe.
# 2. Close Daily Finds fully with Exit in the File menu, and open it again.
# 3. A new copy asks for the language first. Later it is in Settings, on the App page.
# If something in the file is wrong, the app tells you the line when it starts.
#
# WHAT STAYS IN ENGLISH
# Genre names, such as dream pop, names of music and websites, and texts from Wikipedia.

Language: {name}
Code: {lower}
Translator: {translator}
"""


def plain(text):
    return text.replace('\\"', '"').replace("\\\\", "\\")


def collect():
    """[(heading, note, [(one or None, english)])], each sentence once."""
    known, rows = set(), []
    listed = {path for path, _, _ in SECTIONS}
    used = {str(p.relative_to(ROOT)).replace("\\", "/") for folder in ("Core", "Windows") for p in (ROOT / folder).rglob("*.cs")
            if "obj" not in p.parts and "bin" not in p.parts and p.name != "Language.cs" and re.search(r"Words\.(Of|Count)\(", p.read_text(encoding="utf-8"))}
    if used - listed: sys.exit(f"No heading for {sorted(used - listed)}")
    for path, heading, note in SECTIONS:
        source, found = (ROOT / path).read_text(encoding="utf-8"), []
        for call in re.finditer(r"Words\.(?:Of|Count)\(", source):
            if source[call.end()] != '"': sys.exit(f"{path}: not a plain sentence: {source[call.start():call.end() + 40]!r}")
        for match in CALL.finditer(source):
            of, one, many, made = match.groups()
            english = plain(of or many or made)
            if english in known: continue
            known.add(english)
            found.append((plain(one) if one else None, english))
        if found: rows.append((heading, note, found))
    genres, countries = (json.loads((ROOT / "Core" / name).read_text(encoding="utf-8")) for name in ("Genres.json", "Countries.json"))
    def names(all_names): return [(None, name) for name in dict.fromkeys(all_names) if not (name in known or known.add(name))]
    rows.append(("Genre families", "Headings in the list of genres.", names(sorted(row["Family"] for row in genres))))
    rows.append(("Parts of the world", "Headings in the list of countries.", names(sorted(row["region"] for row in countries))))
    rows.append(("Regions and former countries", "These can wait until last.",
                 names(row["name"] for row in countries if len(row["code"]) > 2 and row["region"] != "Languages" or row["region"] == "Former countries")))
    rows.append(("Languages in the list of countries", "Languages whose music is found from any country. In Titled in {language}, the name stands after the English word in, so write it in the form that fits both there and in the list.",
                 names(row["name"] for row in countries if row["region"] == "Languages")))
    rows.append(("Countries", "These are filled in already where possible, from the language data of Windows. Please correct what is wrong.", names(row["name"] for row in countries)))
    return rows


def countries_in(code):
    """What Windows calls each country in a language, so nobody has to type them."""
    icu, found = ctypes.WinDLL("icu.dll"), {}
    for row in json.loads((ROOT / "Core" / "Countries.json").read_text(encoding="utf-8")):
        if len(row["code"]) != 2: continue
        text, status = ctypes.create_unicode_buffer(200), ctypes.c_int(0)
        icu.uloc_getDisplayCountry(f"und_{row['code']}".encode(), code.encode(), text, 200, ctypes.byref(status))
        # Minus means that it had no name of its own.
        if status.value == 0 and text.value not in ("", row["code"]): found[row["name"]] = {"": text.value}
    return found


def read(path):
    """What a translator filled in: english -> {form: text}."""
    done, english = {}, None
    for line in Path(path).read_text(encoding="utf-8-sig").splitlines():
        match = re.match(r"^([A-Za-z]+)(?: (one|few|many|other))?:(.*)$", line.strip())
        if not match: continue
        name, form, text = match[1], match[2] or "", match[3].strip()
        if name == "EN": english = None if form else text
        elif english and name not in ("Language", "Code", "Translator") and text: done.setdefault(english, {})[form] = text
    return done


def write(path, rows, head, code, done):
    mark, forms, out = code.upper(), FORMS.get(code, ["one", "other"]), [head]
    for heading, note, found in rows:
        out.append(f"\n## {heading}")
        if note: out.append(f"# {note}")
        for one, english in found:
            out.append("")
            if english in NOTES: out.append(f"# {NOTES[english]}")
            have = done.get(english, {})
            if one: out.append(f"EN one: {one}")
            out.append(f"EN: {english}")
            for form in forms if one else [""]: out.append(f"{mark}{' ' + form if form else ''}: {have.get(form, '')}")
    # With a signature, so that Notepad and Excel read it right.
    Path(path).write_text("\n".join(out) + "\n", encoding="utf-8-sig", newline="\r\n")


def main():
    name, code, translator, target, *filled = sys.argv[1:]
    done, rows = countries_in(code) | (read(filled[0]) if filled else {}), collect()
    forms = "\n".join(f"#   {code.upper()} {form}: for {EXAMPLES[form]}" for form in FORMS.get(code, ["one", "other"]))
    head = HELP.format(name=name, code=code.upper(), lower=code, translator=translator, file=Path(target).name, forms=forms)
    write(target, rows, head, code, done)
    fresh = [(h, n, left) for h, n, found in rows if (left := [row for row in found if row[1] not in done])]
    count = lambda all_rows: sum(len(found) for _, _, found in all_rows)
    print(f"{count(rows)} sentences, {count(fresh)} without a translation")
    if filled and fresh: write(Path(target).with_name(Path(target).stem + "-new.txt"), fresh, head, code, {})


if __name__ == "__main__": main()
