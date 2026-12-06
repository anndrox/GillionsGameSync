"""Make data/hunt-spawn-points-v1.json from the Site's pinned community reference file.

Usage: python -I -X utf8 scripts/make-hunt-spawn-points.py <personal-community-reference-v1.json> <output>

Hunt routing phase 1 (12-06). The input must be the Site file at release 492702fe
(apps/shared/src/data/personal-community-reference-v1.json). Its sha256 is checked
first. The output keeps only what the plugin cannot read from game files: each
MobHuntTarget's map and spawn points, and each hunt FATE's area point. Names,
coverage notes and every other key are dropped. The output is deterministic:
ids in ascending order, points in the Site's order, numbers as the Site wrote them.
"""
import hashlib
import json
import math
import sys

INPUT_SHA256 = "bc0c1d0172cbb20cbec7040f2da1d54f5e7595aedabe3019ba1b83a9dfa04c3c"
SITE_COMMIT = "492702fe226c8811d72b725a3ef58cfb53dd6182"
SITE_PATH = "apps/shared/src/data/personal-community-reference-v1.json"


def fail(message):
    print("STOP: " + message)
    sys.exit(1)


def coordinate(value):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or not 1 <= value <= 42:
        fail("coordinate out of range: %r" % (value,))
    return value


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
    for key, points in source["huntPositions"].items():
        target = int(key)
        if str(target) != key or target <= 0 or not points:
            fail("bad target key or empty points: %r" % (key,))
        maps = {map_id(point["map"]) for point in points}
        if len(maps) != 1:
            fail("target %s has points on %d maps" % (key, len(maps)))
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
    points = sum(len(value[1]) // 2 for value in targets.values())
    print("targets %d, points %d, FATEs %d, bytes %d, sha256 %s" % (
        len(targets), points, len(fates), len(text.encode("ascii")), hashlib.sha256(text.encode("ascii")).hexdigest()))


main()
