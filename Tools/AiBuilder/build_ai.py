"""Makes Core/AiArtists.json from the Soul Over AI list (https://souloverai.com, CC BY 4.0).
Only the exact Spotify and Apple artist numbers and what is known about their use of AI are kept.
3: the artist is fully AI. 2: the artist has said they use AI. 1: only thought to be AI."""
import json, urllib.request
SOURCE = 'https://raw.githubusercontent.com/xoundbyte/soul-over-ai/main/dist/artists.json'
LEVEL = {'full': 3, 'confirmed': 2, 'partial': 2, 'none': 1}
ask = urllib.request.Request(SOURCE, headers={'User-Agent': 'DailyFinds/0.1.0'})
rows = [row for row in json.load(urllib.request.urlopen(ask, timeout=30)) if not row['removed']]
out = {}
for row in rows:
    for site in ('spotify', 'apple'):
        if row[site]:
            key = site + ':' + row[site]
            out[key] = max(out.get(key, 0), LEVEL[row['disclosure']])
with open('Core/AiArtists.json', 'w', encoding='utf-8', newline='\n') as file:
    json.dump(dict(sorted(out.items())), file, indent=0)
print(len(rows), 'artists,', len(out), 'pages')
