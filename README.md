# Daily Finds

Daily Finds is an app for discovering music, for Windows, Mac, Linux and Android. Each day it gives you a song, an artist and an album, from any genre, any country and any era. You get what the day gives you: once the picks appear, nothing changes them. Save the ones you like and come back to them later.

It is made to be used with a screen reader, and on a computer with only the keyboard. It needs no account.

## Download

- [Download for Windows](https://github.com/shaysters/daily-finds/releases/download/v1.1.0/DailyFinds-Windows-x64-1.1.0.zip) (version 1.1.0)
- [Download for Mac](https://github.com/shaysters/daily-finds/releases/download/v1.1.0/DailyFinds-Mac-0.10.0.zip) (version 0.10.0)
- [Download for Linux: Ubuntu, Debian and relatives](https://github.com/shaysters/daily-finds/releases/download/v1.1.0/DailyFinds-Linux-x64-0.10.0.deb) (version 0.10.0)
- [Download for Linux: other systems](https://github.com/shaysters/daily-finds/releases/download/v1.1.0/DailyFinds-Linux-x64-0.10.0.tar.gz) (version 0.10.0)
- Linux on an ARM processor: [deb file](https://github.com/shaysters/daily-finds/releases/download/v1.1.0/DailyFinds-Linux-arm64-0.10.0.deb) or [tar.gz file](https://github.com/shaysters/daily-finds/releases/download/v1.1.0/DailyFinds-Linux-arm64-0.10.0.tar.gz) (version 0.10.0)
- [Download for Android](https://github.com/shaysters/daily-finds/releases/download/v1.1.0/DailyFinds-Android-0.10.0.apk) (version 0.10.0)

How to install each one is further down this page. All the files are also together on the [newest version's page](https://github.com/shaysters/daily-finds/releases/latest).

- [Donate with PayPal](https://www.paypal.com/paypalme/shaysters)

## Requirements

- Windows 10 or 11, 64-bit, a Mac with macOS 13 or newer, a Linux desktop from 2024 or newer (such as Ubuntu 24.04, Debian 13 or Fedora 40), or Android 8 or newer.
- An internet connection.

## Starting on Windows

1. Download the Windows file with the link above.
2. Extract the whole zip into a new folder somewhere you can write to, such as Documents. The app does not work from inside the zip.
3. Open `DailyFinds.exe`. Windows may warn that it does not know the app, because it has no paid Windows certificate. If you trust it, choose "More info", then "Run anyway".
4. Choose what you want, or press Enter to start with everything.

The first picks can take a minute or two, because the free music databases are often busy. Each one appears as soon as it is found. After that, the next ones are prepared in the background.

Your settings and finds are kept in the `User` folder next to the app. An update leaves that folder alone. If you download a new version by hand, copy the folder across. To uninstall, turn off "Start with Windows" in Settings if you used it, then delete the app's folder.

## On a Mac

There is a first version for Macs with macOS 13 or newer, with an Apple or an Intel processor. It does what the Windows app does, and is made to be used with VoiceOver.

1. Download the Mac file ending in `.zip` and open it. The app comes out next to it.
2. Move "Daily Finds" to your Applications folder and open it.
3. The first time, macOS says it could not check the app, because it has no paid Apple certificate. Choose "Done". If you trust the app, open System Settings, choose Privacy & Security, and near the end of that page choose "Open Anyway" next to Daily Finds. After that it opens normally.

- Command W closes the window, and Command Q quits the app. With the daily notification on, closing asks whether the app should keep running, as described under "Closing the app".
- If the app keeps running, get its window back by opening the app again from the Dock, or with Command 0.
- To reach the buttons with Tab, turn on "Keyboard navigation" in System Settings, under Keyboard. VoiceOver's own keys reach them either way.
- "Check for Updates" and Settings are in the Daily Finds menu.
- The keys are the ones below with Command in place of Ctrl. "Keyboard Commands" in the Help menu lists them.
- The app can tell you when there is a new version, but you download and install it yourself.
- Your settings and finds are in the folder Library, Application Support, Daily Finds, and stay when you change to a new version.

## On Linux

There is a first version for Linux desktops. It does what the Windows app does, with the same keys, and is made to be used with the Orca screen reader.

There are two kinds of file. Choose the one with `x64` in its name for most computers, or `arm64` for a computer with an ARM processor, such as a Raspberry Pi.

**On Ubuntu, Debian, Linux Mint and their relatives:** download the file ending in `.deb` and open it with your software installer. Or, in a terminal, in the folder with the file:

    sudo apt install ./DailyFinds-Linux-x64-0.10.0.deb

**On other systems, such as Fedora or Arch:** download the file ending in `.tar.gz` and extract it. In a terminal, in the extracted folder:

    ./install.sh

This installs it for you only, and needs no password. `uninstall.sh` in the same folder takes it away again.

After that, Daily Finds is in your applications menu.

- Previews need GStreamer. The `.deb` file brings most of it. If the app says it cannot play a preview, also install the package `gstreamer1.0-libav` (on Fedora `gstreamer1-plugin-libav`, on Arch `gst-libav`).
- Control W closes the window, and Control Q quits the app. With the daily notification on, closing asks whether the app should keep running, as described under "Closing the app". To get a closed window back, open the app again.
- The app can tell you when there is a new version, but you download and install it yourself.
- Your settings and finds are in the folder `.local/share/daily-finds` in your home folder, and stay when you change to a new version.

## On Android

There is a first version for phones and tablets with Android 8 or newer. It does what the Windows app does, and is made to be used with TalkBack.

To install it, download the `.apk` file on your phone and open it. Android asks you to allow installs from the app you opened it with, and may warn that it does not know the developer.

- The app has four tabs at the bottom: Today, Finds, History and Settings.
- Double-tap a pick to open its page, with everything you can do with it. The same things are in TalkBack's actions menu while you are on the pick in a list.
- Your finds can be the same on your computer and your phone. Turn that on with "Sync with other devices" in Settings.
- The app can tell you when there is a new version, but you download and install it yourself.

## Keys

These are the keys on Windows and Linux. On a Mac, use Command in place of Ctrl.

| Key | What it does |
|---|---|
| Up and Down | Move through the list. |
| Tab | Move to the details, then the buttons. |
| Enter | Play or stop a preview. When there is none, press it again for the full song. |
| Escape | Stop the preview. |
| Ctrl+O | Open the pick on your platform. |
| Ctrl+P | Go to the full song or album: its exact page on any platform where the app knows it, yours first, or a search on your main platform. |
| Ctrl+U | Support the artist by buying their music, with a choice of shops. |
| Ctrl+S | Save the pick to Finds, or edit its note. |
| Ctrl+B | Never again. |
| Ctrl+T | Where to start with this artist. |
| Ctrl+Shift+C | Copy the pick as text, to share. |
| Ctrl+Shift+F | Send the pick to a friend. |
| Ctrl+Shift+V | Add a find from a friend, after copying their message. |
| Ctrl+1, Ctrl+2, Ctrl+3 | Today, Finds and History. |
| Ctrl+4 | Your music journey. |
| Ctrl+F | Search your finds. |
| Delete | Remove the selected find. |
| Ctrl+Comma | Settings. |
| Shift+F10 or the Applications key | Menu for the selected pick. |

## What you can choose

- **Picks:** a song, an artist, an album, or any mix.
- **When new picks come:** at midnight your time, or at a time you choose. The notification, if you turn it on, comes with them.
- **On this day:** an extra row with an old album that came out on the same date. Untick it on the Picks page if you do not want it.
- **Surprise days:** on the weekdays you tick, every pick comes from genres you did not choose.
- **Genres:** over 2,900, grouped into families.
- **Countries:** every country gets turns. Many also have regions under them that you can tick on their own, such as Scotland or Catalonia. A country and its regions share one turn. Local artists, little known outside their area, are included unless you turn them off. You can also ask for only music in each country's own languages. A group called Languages has 25 more that belong to no one country or are rarely heard, such as Latin, Esperanto, Romani, Innu and Chuvash. Together they share one turn.
- **Eras:** any decades from before 1950 to now.
- **Music:** hidden gems, balanced, well known or radio hits, and explicit or non-explicit songs. AI artists come with a warning before the name, or you can leave them out.
- **Platforms:** Spotify, Apple Music, YouTube, YouTube Music, Deezer, Tidal, Amazon Music, Qobuz, Bandcamp, SoundCloud, Pandora, iHeart, Audiomack, Anghami, KKBOX, LINE Music, Melon, Yandex Music, Bilibili, Niconico and the Internet Archive. Some only work in certain countries or need an account.
- **Free-to-use music:** leave it out, mix it in now and then, or hear only that.

Changes start with your next new picks. Today's stay as they are.

## Free-to-use music

Turn this on in Settings, on the Music page. It comes from small online labels on the [Internet Archive](https://archive.org), a non-profit library, that share their music under Creative Commons licences.

Play preview plays a whole song. The details say what each licence allows, going by its page. Many ask you to credit the artist, some do not let you make money from it, and those marked ND do not let you put it in a video at all. The app only repeats what the page says, so check the page yourself before you use a song in something of your own. On Android, the screen stays on while a whole song plays, and the song stops when you turn the screen off or leave the app. **Open somewhere else** also leads to more free music in the same genre on Pixabay and Free Music Archive.

This music has no country, popularity or explicit label. When it is mixed in, it stays out if you chose certain countries, only music in a country's own languages, only explicit or non-explicit songs, well-known music or radio hits. **Only free music** does not follow your country and popularity choices, and finds nothing if you chose only explicit or non-explicit songs.

## Closing the app

The daily notification only comes while the app is running. With it turned on, closing the window asks what you want:

- **Close fully:** the app ends, and there is no notification until you open it again.
- **Keep running:** only the window closes, and the notification can come.

The app can remember your answer. Change it in Settings, on the App page. Without the notification, closing always closes the app fully.

On Windows, the app's files are in use while it runs. Close it fully before you move, replace or delete its folder. Exit in the File menu always closes it fully.

## Getting to know an artist

- The details of each pick end with a few lines about the artist: where they are from, when they started, and a short description when Wikipedia or Wikidata has one.
- **Where to start** lists the artist's best-known songs and albums, going by listeners on Deezer. You can preview, open, buy or save each one. Artists who are not on Deezer have no list.

## Your music journey

A page that counts the countries, genres, decades and artists you have been given so far, with your newest countries. It only looks back, and never changes what is picked.

## Finds between friends

"Send to a friend" copies one message with the pick, a link, and your note and name if you want them. Paste it into a text, email or chat. Anyone can read it. A friend who has the app copies the whole message and chooses "Add a find from a friend". It goes into their Finds, marked with your name, and never touches their daily picks.

The message is plain text, so it can work the same way on other devices. How it is built is described in docs/find-message.md, in the source code.

## Syncing your devices

It works between any of the versions: Windows, Mac, Linux and Android. Every device needs at least this version: 1.1.0 on Windows, and 0.10.0 on the others. It is off until you turn it on. Tick what you want to use when you set up Daily Finds, or turn it on later with "Sync with other devices": in the File menu on a computer, and in Settings on a phone. You can use one way, or more than one at the same time.

Once a device is connected, it syncs by itself while Daily Finds is running: when it opens, after each change, when you come back to it, and every five minutes. With only a sync code, it looks for changes from other devices about every 15 minutes. A phone only does this while Daily Finds is on the screen, and sends your last changes when you leave. If you set up a new device and connect it to one you already use, your music choices come from there.

What becomes the same everywhere: your finds with their notes, your Never again list, your picks, your listening streak and your music choices. Notifications, appearance, language and updates stay as they are on each device. Picks that a device has already shown never change.

**A sync code.** No account is needed, and the devices do not have to be on at the same time. A copy is kept on the internet. It is locked on your device first, so only your devices can open it.

1. On your first device, choose "Make a code". It has 30 digits, in groups of five.
2. On your other device, choose "Type a code from another device", and type or paste it. Spaces do not matter.

Keep the code somewhere safe, and only give it to your own devices. To see it again, choose "Show my code" on a device that is connected. If you lost the code or a device, or someone else may have the code, choose "Make a new code". The old one then stops working, and your other devices ask for the new one. If no device is connected any more, nobody can open the copy, not even us. It is deleted after a year without use.

**Same Wi-Fi.** No account is needed.

1. Open Daily Finds on both devices, on the same Wi-Fi.
2. On one of them, choose "Show a number here".
3. On the other, choose "Type a number from another device", and type that number.

After that, they sync whenever both have Daily Finds running on that Wi-Fi. The first time, your device can ask about the network:

- On Windows, when it asks whether Daily Finds may use the network, choose Allow.
- On a Mac, when it asks whether Daily Finds may find devices on your local networks, choose Allow.
- On Linux, a firewall may need the ports 47826 to 47828 opened, for both TCP and UDP.

**Your Dropbox.** The devices do not have to be on at the same time.

1. Choose "Connect Dropbox", then "Open Dropbox".
2. In your browser, choose Allow, and copy the code.
3. Paste the code in Daily Finds, and choose Connect.
4. Do the same on your other devices, with the same Dropbox account.

**Your Google account.** On Android, it needs a phone with Google's own services, which most have. Where they are missing, Daily Finds does not offer it. The devices do not have to be on at the same time. Daily Finds only sees its own hidden folder in your Google Drive, and none of your files.

1. Choose "Connect Google", then "Open Google".
2. On Google's page, choose your account, and let Daily Finds use its own folder.
3. Go back to Daily Finds. It connects by itself.
4. Do the same on your other devices, with the same Google account.

To take that permission away from all your devices, open the page about connected apps in your Google account.

## Never again

Press Ctrl+B on a pick to keep that song, artist or genre away. You choose how far it goes. Undo it in Settings, on the App page.

Nothing else you do changes what is picked. There are no likes or ratings: picks are random within the genres, countries, eras and other choices you make in Settings.

## Updates

This is how it works on Windows. On a Mac, Linux or Android, the app tells you about a new version and you install it yourself.

Choose Check for updates in the Help menu to see whether there is a new version. It shows what is new, and you choose whether to install it. The app then closes, updates and opens again. Your finds, history and settings are never touched.

In Settings, on the App page, you can turn off the automatic check, or have updates installed without being asked after you close the window.

Versions before 1.0.0 cannot update themselves. Close the app and copy the new files over the old folder once. Your finds stay.

## Good to know

- Artists come from open music databases that volunteers fill in. An artist nobody has added cannot come up. Anyone can add one at <https://musicbrainz.org>.
- Local music and hidden gems often have no preview.
- "Support the artist" starts with the artist's own website, when the music databases list one. After that come shops for downloads (Bandcamp, Qobuz, Apple, Amazon and Beatport), shops for CDs, vinyl and cassettes (Amazon, Discogs, eBay, CDJapan for Japanese music, jpc for music from Germany, Austria and Switzerland, and Presto Music for classical music and jazz), and any other shop listed for the artist. You pay on the shop's own site.
- Not every artist sells in every shop. Used copies, as on Discogs and eBay, pay the seller and not the artist. Qobuz, Apple, Amazon and eBay links go to their US sites unless the exact page is known.
- "Open on" also lists the artist's pages on other services, such as Yandex Music, Melon, QQ Music or Anghami, when the music databases know them.
- Names are matched in every alphabet, also when a service lists the artist under a name in Latin letters. Finding your saved music works with either name.
- When the exact page on your platform is not known, the app opens a search instead and says so.
- Radio hits come from yearly US charts.
- Explicit labels come from Deezer and Apple and can be wrong.
- AI warnings come from community lists and can be wrong too. An artist nobody has listed yet comes without a warning, and "possibly AI" is not certain.
- A song's language is the language it is titled in, which is not always the language it is sung in.

## Privacy

Your choices, finds and history stay on your computer or phone, unless you turn on syncing. Then they go only to the devices you connect, to the app's own folder in your Dropbox or Google Drive, or, with a sync code, to our syncing service, as a locked copy that only your devices can open. We can never read them. The [privacy policy](https://shaysters.github.io/daily-finds/privacy.html) has the details. To find music, the app sends genres, countries, dates and music names to the services below, and nothing about you. Checking for updates asks GitHub for the list of versions.

## Credits

- Built on [StreamSift](https://github.com/OnjLouis/StreamSift) by Andre Louis, used under the MIT License.
- Music information: MusicBrainz, ListenBrainz, Wikidata and Wikipedia. Links, labels and previews: Deezer and Apple.
- AI warnings: MusicBrainz, and data provided by [Soul Over AI](https://souloverai.com), licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Modified: only the artist page numbers and how sure the list is were kept.
- Country names and languages: Unicode CLDR.
