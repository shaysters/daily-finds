"""Adds genres that Wikidata knows and MusicBrainz's official list does not to Core/Genres.json.

Run from the repository root, after GenreBuilder build. Only names in more_genres.txt are added, one per line as
name | family, where the family may be left out when a parent genre decides it. The names are the tags music is filed under.
A name that Wikidata does not have needs its family, and gets an Id of its own that begins with own-.
"""
import collections, json, re, sys, unicodedata

CACHE = "Tools/GenreBuilder/cache/"
load = lambda path: json.load(open(path, encoding="utf-8"))
key = lambda text: "".join(sign for sign in unicodedata.normalize("NFKD", text.lower().replace("&", "and")) if sign.isalnum())
genres = [row for row in load("Core/Genres.json") if not row["Id"].startswith(("Q", "own-"))]
known, by_id, families = {key(row["Name"]): row for row in genres}, {row["Id"]: row for row in genres}, {row["Family"] for row in genres}
sizes, found = load(CACHE + "wikidata_sizes.json"), {}
for row in load(CACHE + "wikidata.json"):
    name = row["name"].lower().replace("hip-hop", "hip hop")
    for tag in [name] + [name[:-len(end)] for end in (" music", " genre") if name.endswith(end)]: found.setdefault(tag, row)
added, trouble = [], []
for line in open("Tools/GenreBuilder/more_genres.txt", encoding="utf-8"):
    if line.startswith("#") or not line.strip(): continue
    name, _, family = (part.strip() for part in line.partition("|"))
    row = found.get(name) or (family and {"id": "own-" + key(name), "pmb": "", "title": None}) or None
    if row is None or key(name) in known or sizes.get(name, 0) < 5:
        trouble.append(f"{name}: {'not in Wikidata' if row is None else 'already there' if key(name) in known else 'too little music'}"); continue
    parents = [parent for parent in row["pmb"].split("|") if parent in by_id]
    if not family and parents: family = collections.Counter(by_id[parent]["Family"] for parent in parents).most_common(1)[0][0]
    if family not in families: trouble.append(f"{name}: no family '{family}'"); continue
    new = {"Id": row["id"], "Name": name, "Family": family, "ParentIds": sorted(parents), "Size": sizes[name], "WikiTitle": row["title"] or None}
    if new["Id"] in by_id: trouble.append(f"{name}: same as {by_id[new['Id']]['Name']}"); continue
    known[key(name)] = by_id[new["Id"]] = new
    added.append(new)
rows = sorted(genres + added, key=lambda row: row["Name"].lower())
with open("Core/Genres.json", "w", encoding="utf-8", newline="\n") as file:
    file.write("[\n" + ",\n".join(json.dumps(row, ensure_ascii=False, separators=(",", ":")) for row in rows) + "\n]\n")
print(len(added), "added,", len(rows), "in all"); print("\n".join(trouble))
