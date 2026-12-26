"""Make data/hunt-spawn-points-v1.json and data/hunt-spawn-points-wiki-v1.json from the Site's pinned community reference file.

Usage: python -I -X utf8 scripts/make-hunt-spawn-points.py <personal-community-reference-v1.json> <personal-reference-v1.json>
       <personal-hunt-coverage-v1.json> <replacement-points.json> <teamcraft output> <wiki output>

Hunt routing phase 1 (12-06). The input must be the Site file at the pinned commit (SITE_COMMIT below;
apps/shared/src/data/personal-community-reference-v1.json). Its sha256 is checked first. 0.0.129.6 (#1382, PP 12-19):
the pin moves from release 492702fe to Site fe9ea3cd2, whose file has the map-centre strays removed by the Site itself,
on X and Y about each map's own centre (183 at x 21.5, as below, and 13 at x 22.6 on The Dravanian Forelands, map 212). The output keeps only what the plugin cannot read from game files: each
MobHuntTarget's map and spawn points, and each hunt FATE's area point. Names,
coverage notes and every other key are dropped. The output is deterministic:
ids in ascending order, points in the Site's order, numbers as the Site wrote them.

0.0.126.1 item 3 (PP 12-07): the Site's rule for map-centre strays (Site lane, source commit 7a84ffb9), so the plugin
and the website drop the same points. Teamcraft records whose position is unknown carry x = 21.5, the map centre. A point
with x exactly 21.5 is left out when its target has other points on the same map with x != 21.5 and none of them lies
within 3.0 map units (the arrival flag picks the nearest point, so one stray drew the flag across the map). Kept:
targets whose only points are at x 21.5, and the B-rank tables the Site marks as a published discrete set (Yumcax 680).
On the 492702fe input this left out 183 points from 108 targets, the Site's list exactly; on fe9ea3cd2 it leaves out
none (the Site's file no longer has them) and stays as a guard. Every point left out is printed.

0.0.129.7 (#1382 items 5 and 11, PP 12-22): the guard is the Site's own rule (scripts/refresh-hunt-reference.py at fe9ea3cd2,
map_centres, map_centre_strays and drop_map_centre_strays), so a later regeneration cannot bring strays back unnoticed. Each
map's centre is round(1 + 20.5 x 100 / SizeFactor, 1) (21.5 at scale 100, 22.6 at scale 95), read from the Site's map catalog
(personal-reference-v1.json; a map with an offset is refused). It applies on X and on Y: a point at its map's centre on an axis
is a stray when its target has other points on the same map off that centre on that axis and none of them lies within 3.0.
Exempt, as on the Site: the published discrete B-rank tables and the wiki gaps (personal-hunt-coverage-v1.json). A filter
never empties a target. All three inputs are the Site files at SITE_COMMIT, each checked by its sha256 first.

Stable 1.0.31.25 and Testing 0.0.129.8 (PC credits review 12-24, 3.1 and 3.2; PP 12-24): two files, each with its own sources,
so each can carry its own license. The Site's coverage file marks every target that is not from Teamcraft's published files:
  - bRanks and wikiGaps: tables from Console Games Wiki pages (GFDL), each with its page revision. A target whose kept points are
    all in its page's table goes to the wiki file, with that page; so does a FATE area that is a wiki gap's FATE and in its table.
  - ordinarySupplement: points from Teamcraft's live map data (getMappyData), for targets the published files lack. They stay in
    the Teamcraft file, listed by target under that source.
Every other target and FATE is from Teamcraft's published monsters.json and fates.json. Every source the Site file names must be
one this script knows (KNOWN_SOURCES), with its pinned sha256, or the maker stops: none is dropped unseen. A marked target whose
points are not from its mark stops the maker unless it is listed in MARKED_BUT_TEAMCRAFT with the reason. The plugin joins the
two files (HuntSpawnFile.Join); the wiki file may be left out.

Stable 1.0.31.25 (PC hunt points 12-24, PP 12-24): nothing from the live map data ships. The 25 targets it gave (maps 4 and 5)
take their points from Console Games Wiki pages instead, from the PC's replacement-points.json (REPLACEMENT_SHA256; points from
each page's location table, for the target's own map only, in the page's order). The targets must be exactly the coverage
file's ordinarySupplement, each on the same map, or the maker stops; the coverage file's live map source is still checked
by its sha256 and reported as not used. The same file adds one point each to the tables of 573 and 579 (rows the Site's
reading missed), each checked against that target's own page revision, kept sorted as the tables are. The map-centre rule
never runs on wiki points: the replacement points never reach it, and a wiki-file target the rule ran on stops the maker
(143 has a real point at 21.5, 21.4). Joined, the two files are 1.0.31.24's single file except exactly those 27 targets.
"""
import hashlib
import json
import math
import sys
import urllib.parse

INPUT_SHA256 = "a57ed9bf0e9596c3bb5477fc9da5327357f518e346c456f3bd951c45543665a8"
REFERENCE_SHA256 = "ab622835e41933c7c5ce9a0997654efb0635f931581f412aed9676570d8ae6b9"  # personal-reference-v1.json (maps)
COVERAGE_SHA256 = "9e08d5755177dddc8f75925b5e687e76d0803b8a6591ed7f644bbc7ff4d694a0"  # personal-hunt-coverage-v1.json
# handoffs/plugin/pc-hunt-points-20261224/replacement-points.json (the PC, 12-24): wiki points for the 25, and two missed rows.
REPLACEMENT_SHA256 = "36944f49d0f3968507068232aac8c7f1f106520f418ae41de8e2593707aa87de"
TEAMCRAFT = "https://raw.githubusercontent.com/ffxiv-teamcraft/ffxiv-teamcraft/acc77d406cc50a78caf0210f805ec7b069607af0/"
LIVE_MAP = "https://us-central1-ffxivteamcraft.cloudfunctions.net/getMappyData"
# Every source the Site files name, with its pinned sha256 and what this script does with it.
KNOWN_SOURCES = {
    TEAMCRAFT + "libs/data/src/lib/json/monsters.json": ("8544059e9e6838421dc0e41e73d58369dd062a5a9483c1d5e587811ac0e03a55", "teamcraft"),
    TEAMCRAFT + "libs/data/src/lib/json/fates.json": ("b234edf22b9d2626b15c28e6bc2c77d9ab4717256eeb822572585a21c5c80f15", "teamcraft"),
    # Submarine unlocks: in the same Site file, not spawn data; not shipped by this script.
    "https://raw.githubusercontent.com/Infiziert90/SubmarineTracker/71b3d140164c24e82e948c30a158a8f3370719e6/SubmarineTracker/Data/Unlocks.cs":
        ("871b43e31bc68d401db7e65670e7eb4d64c057e3626c158d2a3c598cd67337b2", "not spawn data"),
    # Live map data: named by the coverage file for the 25 targets the published files lack; replaced by wiki points, not shipped.
    LIVE_MAP: ("8ddec1a100b6b9fbc38dcbfefbe20de57ffd097354369b0baa9287b3b552de64", "live map"),
}
WIKI_PAGE = "https://ffxiv.consolegameswiki.com/mediawiki/index.php?title="
WIKI_ATTRIBUTION = "Final Fantasy XIV Online Wiki / ConsoleGamesWiki contributors"
# A B rank the Site marks with a wiki table whose kept points are all in Teamcraft's published monsters.json (PC credits 3.2:
# monster 13150, same map), so it is Teamcraft's.
MARKED_BUT_TEAMCRAFT = {801}
SITE_COMMIT = "fe9ea3cd23b6c3d703a06f4bae5d5bb6fec8f5a0"
SITE_PATH = "apps/shared/src/data/personal-community-reference-v1.json"


def fail(message):
    print("STOP: " + message)
    sys.exit(1)


def coordinate(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or not 1 <= value <= 42:
        fail("coordinate out of range: %r" % (value,))
    return value


STRAY_DISTANCE = 3.0


def map_centres(catalog):
    """Each map's centre (X, Y) in map coordinates: the Site's map_centres."""
    centres = {}
    for m in catalog["maps"]:
        row = m.get("RowId")
        if isinstance(row, bool) or not isinstance(row, int) or row <= 0:
            fail("map without a RowId: %r" % (m,))
        size = m.get("SizeFactor")
        if isinstance(size, bool) or not isinstance(size, int) or size <= 0:
            fail("map %d has no SizeFactor" % row)
        if m.get("OffsetX") != 0 or m.get("OffsetY") != 0:
            fail("map %d has an offset; its centre rule is not pinned" % row)
        if row in centres:
            fail("map %d listed twice" % row)
        centre = round(1 + 20.5 * 100 / size, 1)
        centres[row] = (centre, centre)
    return centres


def exempt_targets(coverage):
    """The Site's exemptions: published discrete B-rank tables and wiki gaps (their centre points are published)."""
    keys = {k for k, record in coverage["bRanks"].items() if record["policy"] == "published-discrete-set"} | set(coverage.get("wikiGaps", {}))
    exempt = set()
    for key in keys:
        if not key.isdigit() or str(int(key)) != key:
            fail("bad exempt target key: %r" % (key,))
        exempt.add(int(key))
    return exempt


def strays(target, points, centres, exempt):
    """The Site's map_centre_strays: a point at its map's centre on X or Y, with no same-map point of the target off that
    centre on that axis within STRAY_DISTANCE. Exempt targets keep every point."""
    if target in exempt:
        return []
    left_out = []
    for point in points:
        if point["map"] not in centres:
            fail("target %d: map %r has no known centre" % (target, point["map"]))
        for axis, index in (("x", 0), ("y", 1)):
            if point[axis] != centres[point["map"]][index]:
                continue
            others = [math.hypot(other["x"] - point["x"], other["y"] - point["y"]) for other in points
                      if other["map"] == point["map"] and other[axis] != centres[other["map"]][index]]
            if others and min(others) > STRAY_DISTANCE and point not in left_out:
                left_out.append(point)
    return left_out


def kept(target, points, centres, exempt):
    """A target's points less its strays, and the strays. Like the Site's drop_map_centre_strays, never an empty target."""
    left_out = strays(target, points, centres, exempt)
    points = [point for point in points if point not in left_out]
    if not points:
        fail("target %d: the stray filter would empty it" % target)
    return points, left_out


def map_id(value):
    if isinstance(value, bool) or not isinstance(value, int) or not 0 < value <= 65535:
        fail("map id out of range: %r" % (value,))
    return value


def pinned(path, want, name):
    raw = open(path, "rb").read()
    digest = hashlib.sha256(raw).hexdigest()
    if digest != want:
        fail("%s sha256 %s is not the pinned %s" % (name, digest, want))
    return json.loads(raw.decode("utf-8"))


def known(url, sha256, what):
    """A source the Site names: one this script knows, with its pinned sha256 (PC credits 3.2: never dropped unseen)."""
    if url not in KNOWN_SOURCES:
        fail("%s names a source this script does not know: %r" % (what, url))
    if sha256 != KNOWN_SOURCES[url][0]:
        fail("%s: source %r has sha256 %r, not the pinned %s" % (what, url, sha256, KNOWN_SOURCES[url][0]))
    return KNOWN_SOURCES[url][1]


def check_sources(source, coverage):
    """Every source of both Site files is known; returns the Teamcraft file's provenance (without the live map's targets)."""
    kinds = [known(entry["url"], entry.get("sha256"), "the community reference") for entry in source["sources"]]
    if kinds.count("teamcraft") != 2:
        fail("the community reference must name Teamcraft's monsters.json and fates.json")
    live = coverage["ordinarySource"]
    if known(live["url"], live.get("sha256"), "the coverage file") != "live map":
        fail("the coverage file's ordinary source is not the live map data")
    published = [{"url": entry["url"], "sha256": entry["sha256"]} for entry, kind in zip(source["sources"], kinds) if kind == "teamcraft"]
    return published


def wiki_source(key, record):
    """A wiki table's page: its title, revision and address, as the Site recorded them."""
    page = record.get("source") or {}
    url, revision = page.get("url"), page.get("revision")
    if not isinstance(url, str) or isinstance(revision, bool) or not isinstance(revision, int) \
            or url != "%s%s&oldid=%d" % (WIKI_PAGE, url[len(WIKI_PAGE):].split("&")[0], revision) or page.get("attribution") != WIKI_ATTRIBUTION \
            or not isinstance(page.get("sha256"), str) or len(page["sha256"]) != 64:
        fail("wiki table %s: its page source is not a Console Games Wiki revision: %r" % (key, page))
    title = urllib.parse.unquote(url[len(WIKI_PAGE):].split("&")[0]).replace("_", " ")
    return {"page": title, "revision": revision, "url": url, "sha256": page["sha256"], "attribution": WIKI_ATTRIBUTION}


def same_points(points, record):
    """Every kept point of a target is in a marked record's table (same map and coordinates)."""
    table = {(p["map"], p["x"], p["y"]) for p in record["positions"]}
    return all((point["map"], point["x"], point["y"]) in table for point in points)


def split(targets, fates, coverage):
    """Which targets and FATEs are the wiki's, and which targets are the live map's; the rest are Teamcraft's published files."""
    marked = {}
    for group in ("bRanks", "wikiGaps"):
        for key, record in coverage.get(group, {}).items():
            if key in marked:
                fail("target %s is marked twice" % key)
            marked[key] = record
    pages, wiki_targets, wiki_fates, live = {}, {}, set(), []
    for key, record in sorted(marked.items(), key=lambda item: int(item[0])):
        target = int(key)
        if str(target) != key or target not in targets:
            fail("wiki table %s is not a shipped target" % key)
        source = wiki_source(key, record)
        if not same_points(targets[target][2], record):
            if target in MARKED_BUT_TEAMCRAFT:
                print("kept as Teamcraft's: target %d, marked with %s revision %d" % (target, source["page"], source["revision"]))
                continue
            fail("target %d is marked with a wiki table but its points are not from it" % target)
        page = pages.setdefault(source["url"], dict(source, targets=[], fates=[]))
        page["targets"].append(target)
        wiki_targets[target] = page
        fate = record.get("fateId", 0)
        if fate:
            if fate not in fates or not same_points([fates[fate][3]], record):
                fail("wiki table %s names FATE %r, whose area is not from it" % (key, fate))
            page["fates"].append(fate)
            wiki_fates.add(fate)
    for key, record in sorted(coverage.get("ordinarySupplement", {}).items(), key=lambda item: int(item[0])):
        target = int(key)
        if str(target) != key or target not in targets or target in wiki_targets:
            fail("live map target %s is not a shipped Teamcraft target" % key)
        if not same_points(targets[target][2], record):
            fail("target %d is marked with the live map data but its points are not from it" % target)
        live.append(target)
    for target in MARKED_BUT_TEAMCRAFT:
        if target in wiki_targets or str(target) not in marked:
            fail("MARKED_BUT_TEAMCRAFT target %d is no longer a marked target with other points" % target)
    return pages, wiki_targets, wiki_fates, live


def page_address(title, revision):
    """A replacement page's address, written as the notice (HUNT-POINTS-WIKI-LICENSE.txt) writes it: parentheses as they are."""
    return "%s%s&oldid=%d" % (WIKI_PAGE, urllib.parse.quote(title.replace(" ", "_"), safe="()"), revision)


def replace(targets, pages, wiki_targets, live, replacement):
    """The PC's wiki points: the live map's targets replaced whole, and missed rows added to two tables. Returns the
    targets that were replaced or changed, in ascending order."""
    if sorted(replacement) != ["addToExisting", "license", "note", "source", "targets"]:
        fail("the replacement file's keys are not the pinned set: %r" % sorted(replacement))
    def points_of(entry, target, map_):
        points = entry.get("points")
        if not isinstance(points, list) or not points:
            fail("replacement target %d has no points" % target)
        out = []
        for pair in points:
            if not isinstance(pair, list) or len(pair) != 2:
                fail("replacement target %d: a point is not [x, y]: %r" % (target, pair))
            point = {"map": map_, "x": coordinate(pair[0]), "y": coordinate(pair[1])}
            if point in out:
                fail("replacement target %d lists %r twice" % (target, pair))
            out.append(point)
        return out
    def page_entry(entry, target):
        title, revision = entry.get("page"), entry.get("revision")
        if not isinstance(title, str) or not title or isinstance(revision, bool) or not isinstance(revision, int) or revision <= 0:
            fail("replacement target %d has no page revision" % target)
        return title, revision
    replaced = sorted(entry.get("target") for entry in replacement["targets"])
    if replaced != sorted(live):
        fail("the replacement targets %r are not exactly the live map targets %r" % (replaced, sorted(live)))
    changed = []
    for entry in sorted(replacement["targets"], key=lambda e: e["target"]):
        target = entry["target"]
        if entry.get("mapId") != targets[target][0]:
            fail("replacement target %d is on map %r, not the shipped map %d" % (target, entry.get("mapId"), targets[target][0]))
        title, revision = page_entry(entry, target)
        points = points_of(entry, target, targets[target][0])
        targets[target] = [targets[target][0], [value for point in points for value in (point["x"], point["y"])], points]
        url = page_address(title, revision)
        if url in pages:
            fail("replacement page %s is already a table's page" % title)
        page = pages[url] = {"page": title, "revision": revision, "url": url, "attribution": WIKI_ATTRIBUTION,
                             "from": "replacement points", "targets": [target], "fates": []}
        wiki_targets[target] = page
        changed.append(target)
    for entry in sorted(replacement["addToExisting"], key=lambda e: e["target"]):
        target = entry["target"]
        if target not in wiki_targets or target in live:
            fail("added rows for target %r, which is not a wiki table's target" % (target,))
        title, revision = page_entry(entry, target)
        page = wiki_targets[target]
        if (page["page"], page["revision"]) != (title, revision):
            fail("added rows for target %d name %s revision %d, not its table's %s revision %d" % (target, title, revision, page["page"], page["revision"]))
        points = targets[target][2] + [point for point in points_of(entry, target, targets[target][0])]
        if len({(p["x"], p["y"]) for p in points}) != len(points):
            fail("added rows for target %d are already in its table" % target)
        points = sorted(points, key=lambda p: (p["x"], p["y"]))  # the tables are sorted (the notice, part 1)
        targets[target] = [targets[target][0], [value for point in points for value in (point["x"], point["y"])], points]
        changed.append(target)
    return sorted(changed)


def write(path, document):
    """One line and no final newline, so autocrlf checkouts keep identical bytes (the ZIP must not depend on the checkout)."""
    text = json.dumps(document, ensure_ascii=True, separators=(",", ":"))
    with open(path, "w", encoding="ascii", newline="\n") as output:
        output.write(text)
    return text


def main():
    if len(sys.argv) != 7:
        fail("usage: make-hunt-spawn-points.py <community reference> <reference> <coverage> <replacement points> <teamcraft output> <wiki output>")
    source = pinned(sys.argv[1], INPUT_SHA256, "input")
    centres = map_centres(pinned(sys.argv[2], REFERENCE_SHA256, "reference"))
    coverage = pinned(sys.argv[3], COVERAGE_SHA256, "coverage")
    exempt = exempt_targets(coverage)
    published = check_sources(source, coverage)
    replacement = pinned(sys.argv[4], REPLACEMENT_SHA256, "replacement points")
    targets = {}
    removed, ran_on = [], set()
    for key, points in source["huntPositions"].items():
        target = int(key)
        if str(target) != key or target <= 0 or not points:
            fail("bad target key or empty points: %r" % (key,))
        maps = {map_id(point["map"]) for point in points}
        if len(maps) != 1:
            fail("target %s has points on %d maps" % (key, len(maps)))
        points, left_out = kept(target, points, centres, exempt)
        removed += [(target, point) for point in left_out]
        if left_out:
            ran_on.add(target)
        flat = []
        for point in points:
            flat.append(coordinate(point["x"]))
            flat.append(coordinate(point["y"]))
        targets[target] = [maps.pop(), flat, points]
    fates = {}
    for key, fate in source["huntFates"].items():
        fate_id = int(key)
        if str(fate_id) != key or fate_id <= 0 or fate["id"] != fate_id:
            fail("bad FATE key: %r" % (key,))
        area = fate["area"]
        fates[fate_id] = [map_id(area["map"]), coordinate(area["x"]), coordinate(area["y"]), area]
    pages, wiki_targets, wiki_fates, live = split(targets, fates, coverage)
    if ran_on & set(wiki_targets):
        fail("the map-centre rule left out points of wiki targets %r; it runs on Teamcraft's points only" % sorted(ran_on & set(wiki_targets)))
    changed = replace(targets, pages, wiki_targets, live, replacement)
    pages = sorted(pages.values(), key=lambda page: page["targets"][0])
    meaning = "Community-recorded hunt spawn points and hunt FATE areas, in map coordinates. Not complete spawn coverage and not live sightings."
    site = {"siteCommit": SITE_COMMIT, "path": SITE_PATH, "sha256": INPUT_SHA256}
    teamcraft = {
        "schemaVersion": 1, "meaning": meaning, "source": site,
        "provenance": published,
        "targets": {str(key): targets[key][:2] for key in sorted(targets) if key not in wiki_targets},
        "fates": {str(key): fates[key][:3] for key in sorted(fates) if key not in wiki_fates},
    }
    wiki = {
        "schemaVersion": 1, "meaning": meaning + " From Console Games Wiki tables; licensed apart from the plugin (HUNT-POINTS-WIKI-LICENSE.txt).",
        "source": dict(site, coverage={"path": "apps/shared/src/data/personal-hunt-coverage-v1.json", "sha256": COVERAGE_SHA256},
                       replacement={"path": "handoffs/plugin/pc-hunt-points-20261224/replacement-points.json", "sha256": REPLACEMENT_SHA256}),
        "provenance": pages,
        "targets": {str(key): targets[key][:2] for key in sorted(wiki_targets)},
        "fates": {str(key): fates[key][:3] for key in sorted(wiki_fates)},
    }
    if sys.argv[5] == sys.argv[6]:
        fail("the two outputs must be different files")
    texts = [write(sys.argv[5], teamcraft), write(sys.argv[6], wiki)]
    for target, point in sorted(removed, key=lambda item: item[0]):
        print("left out: target %d map %d point %r,%r" % (target, point["map"], point["x"], point["y"]))
    print("left out %d map-centre points (X or Y) from %d targets" % (len(removed), len({target for target, _ in removed})))
    for name, document, text in (("teamcraft", teamcraft, texts[0]), ("wiki", wiki, texts[1])):
        points = sum(len(value[1]) // 2 for value in document["targets"].values())
        print("%s: targets %d, points %d, FATEs %d, bytes %d, sha256 %s" % (name, len(document["targets"]), points,
              len(document["fates"]), len(text.encode("ascii")), hashlib.sha256(text.encode("ascii")).hexdigest()))
    print("live map data (%s): not used; its %d targets take wiki points (%s)" % (LIVE_MAP, len(live), " ".join(map(str, live))))
    print("changed from 1.0.31.24: %d targets (%s)" % (len(changed), " ".join(map(str, changed))))
    print("wiki pages: %d" % len(pages))


if __name__ == "__main__":
    main()
