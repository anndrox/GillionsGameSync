"""Make data/hunt-spawn-points-v1.json from the Site's pinned community reference file.

Usage: python -I -X utf8 scripts/make-hunt-spawn-points.py <personal-community-reference-v1.json> <personal-reference-v1.json>
       <personal-hunt-coverage-v1.json> <output>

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
"""
import hashlib
import json
import math
import sys

INPUT_SHA256 = "a57ed9bf0e9596c3bb5477fc9da5327357f518e346c456f3bd951c45543665a8"
REFERENCE_SHA256 = "ab622835e41933c7c5ce9a0997654efb0635f931581f412aed9676570d8ae6b9"  # personal-reference-v1.json (maps)
COVERAGE_SHA256 = "9e08d5755177dddc8f75925b5e687e76d0803b8a6591ed7f644bbc7ff4d694a0"  # personal-hunt-coverage-v1.json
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


def main():
    if len(sys.argv) != 5:
        fail("usage: make-hunt-spawn-points.py <community reference> <reference> <coverage> <output>")
    source = pinned(sys.argv[1], INPUT_SHA256, "input")
    centres = map_centres(pinned(sys.argv[2], REFERENCE_SHA256, "reference"))
    exempt = exempt_targets(pinned(sys.argv[3], COVERAGE_SHA256, "coverage"))
    targets = {}
    removed = []
    for key, points in source["huntPositions"].items():
        target = int(key)
        if str(target) != key or target <= 0 or not points:
            fail("bad target key or empty points: %r" % (key,))
        maps = {map_id(point["map"]) for point in points}
        if len(maps) != 1:
            fail("target %s has points on %d maps" % (key, len(maps)))
        points, left_out = kept(target, points, centres, exempt)
        removed += [(target, point) for point in left_out]
        flat = []
        for point in points:
            flat.append(coordinate(point["x"]))
            flat.append(coordinate(point["y"]))
        targets[target] = [maps.pop(), flat]
    fates = {}
    for key, fate in source["huntFates"].items():
        fate_id = int(key)
        if str(fate_id) != key or fate_id <= 0 or fate["id"] != fate_id:
            fail("bad FATE key: %r" % (key,))
        area = fate["area"]
        fates[fate_id] = [map_id(area["map"]), coordinate(area["x"]), coordinate(area["y"])]
    provenance = [entry["url"] for entry in source["sources"] if "ffxiv-teamcraft" in entry["url"]]
    document = {
        "schemaVersion": 1,
        "meaning": "Community-recorded hunt spawn points and hunt FATE areas, in map coordinates. Not complete spawn coverage and not live sightings.",
        "source": {"siteCommit": SITE_COMMIT, "path": SITE_PATH, "sha256": INPUT_SHA256},
        "provenance": provenance,
        "targets": {str(key): targets[key] for key in sorted(targets)},
        "fates": {str(key): fates[key] for key in sorted(fates)},
    }
    # One line and no final newline, so autocrlf checkouts keep identical bytes (the ZIP must not depend on the checkout).
    text = json.dumps(document, ensure_ascii=True, separators=(",", ":"))
    with open(sys.argv[4], "w", encoding="ascii", newline="\n") as output:
        output.write(text)
    for target, point in sorted(removed, key=lambda item: item[0]):
        print("left out: target %d map %d point %r,%r" % (target, point["map"], point["x"], point["y"]))
    print("left out %d map-centre points (X or Y) from %d targets" % (len(removed), len({target for target, _ in removed})))
    points = sum(len(value[1]) // 2 for value in targets.values())
    print("targets %d, points %d, FATEs %d, bytes %d, sha256 %s" % (
        len(targets), points, len(fates), len(text.encode("ascii")), hashlib.sha256(text.encode("ascii")).hexdigest()))


if __name__ == "__main__":
    main()
