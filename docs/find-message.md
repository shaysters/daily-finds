# The message for a friend

A find is sent as plain text, so it can go by text message, email or any chat, and be read on any device. A version of the app for another system only has to follow this page.

The first lines are for people. The last line is for the app:

    MusicFind1:<code>;

- `<code>` is JSON in UTF-8, written as standard Base64 without the `=` signs at the end. There is no compression. It uses no characters that chat programs treat as bold or italics.
- When reading, look for `MusicFind1:` anywhere in the text, in capitals or not. Take everything up to the next `;`, and leave out spaces, line breaks and `>` signs, which mail programs add.

| Field | Meaning |
|---|---|
| `kind` | `song`, `artist` or `album`. Required. |
| `id` | MusicBrainz id of the recording, artist or release group, or `deezer-song-…`, `deezer-album-…` or `archive:…`. Required. |
| `title`, `artist` | As shown. Required. For an artist, both are the name. |
| `artistIds` | MusicBrainz ids, main artist first. |
| `mainArtist` | When `artist` names several people. |
| `startWith` | For an artist, a song to start with. |
| `year` | Number. |
| `genre` | Id from `Core/Genres.json`. |
| `country` | Code from `Core/Countries.json`. |
| `isrc` | The song's ISRC. |
| `explicit` | `true` or `false`. Left out when unknown. |
| `links` | At most three, by platform name. |
| `free` | For free-to-use music on the Internet Archive: `item`, `file`, `song` and `licence`, such as `by-nc/4.0`, `zero`, `mark` or `old`. Leave it out unless every part is valid. |
| `note`, `from` | At most 300 and 40 characters. |

Fields without a value are left out, and unknown fields are ignored. A change that older versions cannot read needs a new number after `MusicFind`.

Someone else wrote the message, so check everything: limit lengths, remove hidden characters, and keep only secure links that belong to the platform they are listed under. It goes into Finds after the user says yes, and never into the daily picks.
