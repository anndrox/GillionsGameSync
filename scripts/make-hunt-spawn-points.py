"""Make data/hunt-spawn-points-v1.json from the Site's pinned community reference file.

Usage: python -I -X utf8 scripts/make-hunt-spawn-points.py <personal-community-reference-v1.json> <output>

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
"""
import hashlib
import json
import math
import sys

INPUT_SHA256 = "a57ed9bf0e9596c3bb5477fc9da5327357f518e346c456f3bd951c45543665a8"
SITE_COMMIT = "fe9ea3cd23b6c3d703a06f4bae5d5bb6fec8f5a0"
SITE_PATH = "apps/shared/src/data/personal-community-reference-v1.json"


def fail(message):
    print("STOP: " + message)
    sys.exit(1)


def coordinate(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or not 1 <= value <= 42:
        fail("coordinate out of range: %r" % (value,))
    return value


CENTRE_X = 21.5
STRAY_DISTANCE = 3.0
PUBLISHED_DISCRETE_SETS = {680}  # Yumcax: the Site keeps its published B-rank table


def strays(target, points):
    if target in PUBLISHED_DISCRETE_SETS:
        return []
    left_out = []
    for point in points:
        others = [other for other in points if other["map"] == point["map"] and other["x"] != CENTRE_X]
        if point["x"] == CENTRE_X and others and all(
                math.hypot(point["x"] - other["x"], point["y"] - other["y"]) > STRAY_DISTANCE for other in others):
            left_out.append(point)
    return left_out


def map_id(value):
    if isinstance(value, bool) or not isinstance(value, int) or not 0 < value <= 65535:
        fail("map id out of range: %r" % (value,))
    return value


def main():
    if len(sys.argv) != 3:
        fail("usage: make-hunt-spawn-points.py <input> <output>")
    raw = open(sys.argv[1], "rb").read()
    digest = hashlib.sha256(raw).hexdigest()
    if digest != INPUT_SHA256:
        fail("input sha256 %s is not the pinned %s" % (digest, INPUT_SHA256))
    source = json.loads(raw.decode("utf-8"))
    targets = {}
    removed = []
    for key, points in source["huntPositions"].items():
        target = int(key)
        if str(target) != key or target <= 0 or not points:
            fail("bad target key or empty points: %r" % (key,))
        maps = {map_id(point["map"]) for point in points}
        if len(maps) != 1:
            fail("target %s has points on %d maps" % (key, len(maps)))
        left_out = strays(target, points)
        removed += [(target, point) for point in left_out]
        points = [point for point in points if not any(point is stray for stray in left_out)]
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
    with open(sys.argv[2], "w", encoding="ascii", newline="\n") as output:
        output.write(text)
    for target, point in sorted(removed, key=lambda item: item[0]):
        print("left out: target %d map %d point %r,%r" % (target, point["map"], point["x"], point["y"]))
    print("left out %d centre points from %d targets" % (len(removed), len({target for target, _ in removed})))
    points = sum(len(value[1]) // 2 for value in targets.values())
    print("targets %d, points %d, FATEs %d, bytes %d, sha256 %s" % (
        len(targets), points, len(fates), len(text.encode("ascii")), hashlib.sha256(text.encode("ascii")).hexdigest()))


main()
