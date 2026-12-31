"""Builds Core/Countries.json: every country, its region, its own languages and how many artists MusicBrainz lists.

Regions with a music life of their own come from regions.txt, and their artist counts from regions.json in the cache.
Languages that no country has come from languages.txt, and their release counts from languages.json in the cache. With enough
music a language gets a place of its own, and otherwise it only goes with the countries it is spoken in.
Run from the repository root. Data comes from Unicode CLDR (languages, names) and MusicBrainz (artist counts).
Artist counts are kept in the cache, so a stopped run continues where it was.
"""
import json, os, sys, time, urllib.parse, urllib.request

CACHE = "Tools/GenreBuilder/cache/world/"
load = lambda name: json.load(open(CACHE + name, encoding="utf-8"))
info = load("territoryInfo.json")["supplemental"]["territoryInfo"]
contains = load("containment.json")["supplemental"]["territoryContainment"]
names = load("territories.json")["main"]["en"]["localeDisplayNames"]["territories"]
aliases = load("aliases.json")["supplemental"]["metadata"]["alias"]["languageAlias"]

REGIONS = {"Africa": ["002"], "North America": ["021"], "Central America": ["013"], "Caribbean": ["029"], "South America": ["005"],
           "East Asia": ["030"], "Southeast Asia": ["035"], "South Asia": ["034"], "Central Asia": ["143"], "Middle East and Caucasus": ["145"],
           "Europe": ["150"], "Oceania": ["009"]}
NAMES = {"HK": "Hong Kong", "MO": "Macao", "PS": "Palestine", "MM": "Myanmar", "CD": "Democratic Republic of the Congo", "CG": "Republic of the Congo"}
# Languages spoken far from home. They count as a country's own only where listed here.
HOME = {
    "en": "GB IE US CA AU NZ JM BB TT BS AG DM GD KN LC VC GY BZ BM KY AI VG VI MS TC FK GI IM JE GG SH", "fr": "FR BE CH CA LU MC GP MQ GF RE PM",
    "es": "ES MX GT HN SV NI CR PA CU DO PR CO VE EC PE BO PY CL AR UY", "pt": "PT BR", "de": "DE AT CH LI LU BE", "ru": "RU BY", "it": "IT CH SM VA",
    "zh": "CN TW HK MO SG MY", "ja": "JP", "ko": "KR KP", "nl": "NL BE", "tr": "TR CY", "ar": None}
# MusicBrainz also files music under these closely related codes.
ALSO = {"ak": "aka twi fat", "zh": "zho cmn yue nan", "no": "nob nno", "nb": "nor", "ar": "arz apc ary arq acm afb ajp aeb", "ms": "msa zsm", "sw": "swa swh", "fa": "fas pes prs",
        "et": "est ekk", "lv": "lav lvs", "az": "aze azj", "mn": "mon khk", "ne": "nep npi", "ps": "pus pbt", "sq": "sqi als aln", "qu": "que quz quy", "gn": "grn gug", "ku": "kur kmr ckb", "ay": "aym ayr",
        "mg": "mlg plt", "ff": "ful fuv fuc", "om": "orm gaz", "or": "ori ory", "uz": "uzb uzn", "yo": "yor", "fil": "tgl", "kok": "gom"}

three = {}
for long, row in aliases.items():
    if len(long) == 3 and len(row["_replacement"]) == 2 and (row["_reason"] == "overlong" or row["_replacement"] not in three):
        three[row["_replacement"]] = long

def members(code):
    found = []
    for child in contains.get(code, {}).get("_contains", []):
        found += members(child) if child.isdigit() else [child]
    return found

def own_languages(code, region):
    spoken = {}
    for key, row in info.get(code, {}).get("languagePopulation", {}).items():
        base = key.split("_")[0]
        percent, status = float(row.get("_populationPercent", 0)), row.get("_officialStatus")
        old = spoken.get(base, (0, None))
        spoken[base] = (max(old[0], percent), old[1] or status)
    settled = region in ("Europe", "North America") or code in ("AU", "NZ")
    def own(base, percent, status):
        if base in HOME: return bool(status) if HOME[base] is None else code in HOME[base].split()
        return bool(status) or not settled and percent >= 1
    chosen = [base for base, (percent, status) in spoken.items() if own(base, percent, status)]
    chosen = chosen or [base for base, (_, status) in spoken.items() if status]
    codes = []
    for base in sorted(chosen, key=lambda base: -spoken[base][0]):
        codes += [three.get(base, base)] + ALSO.get(base, "").split()
    return list(dict.fromkeys(code for code in codes if len(code) == 3))

def count(code):
    address = "https://musicbrainz.org/ws/2/artist?" + urllib.parse.urlencode({"query": "country:" + code, "fmt": "json", "limit": 1})
    for _ in range(40):
        try:
            with urllib.request.urlopen(urllib.request.Request(address, headers={"User-Agent": "DailyFinds/0.1.0"}), timeout=15) as answer:
                return json.load(answer)["count"]
        except Exception: pass
        finally: time.sleep(1.1)
    sys.exit("MusicBrainz is not answering. Run this again later to continue.")

countries = {}
for region, codes in REGIONS.items():
    for code in codes:
        for member in members(code):
            if member in info and member not in countries and member not in ("AQ", "XK2"): countries[member] = region
try: counts = load("counts.json")
except FileNotFoundError: counts = {}
if "--no-counts" not in sys.argv:
    for code in countries:
        if code in counts: continue
        counts[code] = count(code)
        json.dump(counts, open(CACHE + "counts.json", "w"))
rows = [{"code": code, "name": NAMES.get(code, names[code]), "region": region, "languages": own_languages(code, region), "size": counts.get(code, 0)}
        for code, region in countries.items() if counts.get(code, 0) > 0 or "--no-counts" in sys.argv]
regions = load("regions.json")
for line in open("Tools/CountryBuilder/regions.txt", encoding="utf-8"):
    if line.startswith("#") or not line.strip(): continue
    code, name, region, languages, areas = line.rstrip("\n").split("|")
    if regions.get(code, {}).get("ok", 0) < 10: continue
    row = {"code": code, "name": name, "region": region, "languages": languages.split(), "size": regions[code]["count"]}
    if areas: row["areas"] = [area for area in areas.split(",") if area]
    rows.append(row)
known = {row["code"]: row for row in rows}
counted = load("languages.json")
for line in open("Tools/CountryBuilder/languages.txt", encoding="utf-8"):
    if line.startswith("#") or not line.strip(): continue
    codes, name, homes = line.rstrip("\n").split("|")
    codes = codes.split()
    for home in homes.split(): known[home]["languages"] += [code for code in codes if code not in known[home]["languages"]]
    size = sum(max(0, counted.get(code, 0)) for code in codes)
    if size >= 5: rows.append({"code": "L-" + codes[0], "name": name, "region": "Languages", "languages": codes, "size": size})
rows.sort(key=lambda row: (row["region"], row["name"]))
with open("Core/Countries.json", "w", encoding="utf-8", newline="\n") as file:
    file.write("[\n" + ",\n".join(json.dumps(row, ensure_ascii=False) for row in rows) + "\n]\n")
print(len(rows), "countries;", sum(not row["languages"] for row in rows), "without languages")
