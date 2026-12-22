"""#1382 items 5 and 11 (PP 12-22): scripts/make-hunt-spawn-points.py guards the spawn file with the Site's own map-centre
stray rule (Site scripts/refresh-hunt-reference.py at fe9ea3cd2): each map's own centre, round(1 + 20.5 x 100 / SizeFactor, 1),
on X and on Y; a centre point is a stray when its target has same-map points off that centre on that axis and none within 3.0;
the Site's published B-rank tables and wiki gaps are exempt; a filter never empties a target. The cases below plant data (the
Site files are not in this repo); the regeneration from the pinned Site files is in the PR. Each mutant must fail a case.
Usage: python -I -X utf8 tests/hunt-spawn-points-maker-test.py
"""
import contextlib
import io
import json
import os
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = open(os.path.join(ROOT, 'scripts', 'make-hunt-spawn-points.py'), encoding='utf-8').read()


def load(source):
    module = {'__name__': 'maker_under_test', '__file__': 'make-hunt-spawn-points.py'}
    exec(compile(source, 'make-hunt-spawn-points.py', 'exec'), module)
    return module


def stops(fn):
    try:
        fn()
    except SystemExit:
        return True
    return False


def pt(x, y, m=212):
    return {'map': m, 'x': x, 'y': y}


CATALOG = {'maps': [{'RowId': 212, 'SizeFactor': 95, 'OffsetX': 0, 'OffsetY': 0},
                    {'RowId': 53, 'SizeFactor': 100, 'OffsetX': 0, 'OffsetY': 0}]}
COVERAGE = {'bRanks': {'680': {'policy': 'published-discrete-set'}, '700': {'policy': 'community-points'}},
            'wikiGaps': {'116': {}}}


def check(source):
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    try:
        m = load(source)
        centres = m['map_centres'](CATALOG)
        exempt = m['exempt_targets'](COVERAGE)
        need(centres.get(212) == (22.6, 22.6), 'a scale-95 map has centre 22.6 on X and Y')
        need(centres.get(53) == (21.5, 21.5), 'a scale-100 map has centre 21.5')
        need(exempt == {680, 116}, 'exempt: the published discrete tables and the wiki gaps, nothing else')
        strays = lambda target, points: m['strays'](target, points, centres, exempt)
        far = [pt(10, 10), pt(11, 11)]
        need(strays(368, far + [pt(22.6, 30)]) == [pt(22.6, 30)], 'an X stray at 22.6 on a scale-95 map is left out')
        need(strays(368, far + [pt(30, 22.6)]) == [pt(30, 22.6)], 'a Y stray at 22.6 on a scale-95 map is left out')
        need(strays(368, far + [pt(21.5, 30)]) == [], 'x 21.5 is no centre on a scale-95 map: kept')
        need(strays(368, [pt(10, 10, 53), pt(11, 11, 53), pt(21.5, 30, 53)]) == [pt(21.5, 30, 53)], 'x 21.5 on a scale-100 map is a stray')
        need(strays(368, [pt(10, 10, 53), pt(30, 21.5, 53)]) == [pt(30, 21.5, 53)], 'y 21.5 on a scale-100 map is a stray')
        need(strays(368, [pt(22.6, 30), pt(24, 31)]) == [], 'a centre point with an off-centre point within 3.0 is kept')
        need(strays(368, [pt(22.6, 30), pt(5, 5), pt(24, 30, 53)]) == [pt(22.6, 30)], 'a near point on another map does not keep a stray')
        need(strays(368, [pt(21.5, 30, 53), pt(25.5, 30, 53)]) == [pt(21.5, 30, 53)], '4.0 away is more than 3.0: a stray')
        need(strays(368, [pt(21.5, 30, 53), pt(24.5, 30, 53)]) == [], 'exactly 3.0 away is near: kept (only more than 3.0 is a stray)')
        need(strays(368, [pt(22.6, 30), pt(22.6, 5)]) == [], 'a target whose only points are at the X centre keeps them, however far apart')
        need(strays(368, [pt(30, 22.6), pt(5, 22.6)]) == [], 'a target whose only points are at the Y centre keeps them')
        need(strays(368, [pt(22.6, 22.6), pt(5, 5)]) == [pt(22.6, 22.6)], 'a point at the centre on both axes is left out once')
        need(strays(368, [pt(22.6, 30), pt(22.6, 5), pt(5, 5)]) == [pt(22.6, 30), pt(22.6, 5)], 'every stray of a target is left out')
        need(strays(680, far + [pt(22.6, 30)]) == [] and strays(116, far + [pt(30, 22.6)]) == [], 'exempt targets keep their centre points')
        need(strays(700, far + [pt(22.6, 30)]) == [pt(22.6, 30)], 'a B rank that is no published table is filtered')
        need(stops(lambda: strays(368, [pt(10, 10, 999)])), 'a map without a known centre stops the maker')
        points, left_out = m['kept'](368, far + [pt(22.6, 30)], centres, exempt)
        need(points == far and left_out == [pt(22.6, 30)], 'kept returns the target less its strays')
        need(stops(lambda: m['kept'](368, [pt(22.6, 5), pt(5, 22.6)], centres, exempt)), 'a filter that would empty a target stops the maker')
        for bad, name in (({'RowId': 1, 'SizeFactor': 100, 'OffsetX': 4, 'OffsetY': 0}, 'an X offset'),
                          ({'RowId': 1, 'SizeFactor': 100, 'OffsetX': 0, 'OffsetY': 4}, 'a Y offset'),
                          ({'RowId': 1, 'SizeFactor': 0, 'OffsetX': 0, 'OffsetY': 0}, 'SizeFactor 0'),
                          ({'RowId': 0, 'SizeFactor': 100, 'OffsetX': 0, 'OffsetY': 0}, 'RowId 0')):
            need(stops(lambda: m['map_centres']({'maps': [bad]})), 'map catalog: ' + name + ' stops the maker')
        need(stops(lambda: m['map_centres']({'maps': [CATALOG['maps'][0], CATALOG['maps'][0]]})), 'map catalog: a map listed twice stops')
        need(stops(lambda: m['exempt_targets']({'bRanks': {'x1': {'policy': 'published-discrete-set'}}})), 'a bad exempt key stops')
        with tempfile.TemporaryDirectory() as work:
            for name, data in (('a.json', {'maps': []}), ('b.json', {})):
                with open(os.path.join(work, name), 'w', encoding='utf-8') as handle:
                    json.dump(data, handle)
            need(stops(lambda: m['pinned'](os.path.join(work, 'a.json'), m['REFERENCE_SHA256'], 'reference')), 'an unpinned reference file stops')
            need(stops(lambda: m['pinned'](os.path.join(work, 'b.json'), m['COVERAGE_SHA256'], 'coverage')), 'an unpinned coverage file stops')
            argv = sys.argv
            try:
                sys.argv = ['make-hunt-spawn-points.py', 'one', 'two', 'three']
                need(stops(m['main']), 'three arguments (the old usage) stop the maker')
            finally:
                sys.argv = argv
        need(m['REFERENCE_SHA256'] == 'ab622835e41933c7c5ce9a0997654efb0635f931581f412aed9676570d8ae6b9'
             and m['COVERAGE_SHA256'] == '9e08d5755177dddc8f75925b5e687e76d0803b8a6591ed7f644bbc7ff4d694a0'
             and m['SITE_COMMIT'] == 'fe9ea3cd23b6c3d703a06f4bae5d5bb6fec8f5a0', 'the Site inputs are pinned at fe9ea3cd2')
    except Exception as error:  # a mutant that breaks loading counts as caught
        failed.append('error: %r' % (error,))
    return failed


mutants = {
    'X only': ('for axis, index in (("x", 0), ("y", 1)):', 'for axis, index in (("x", 0),):'),
    'one centre for every map': ('centre = round(1 + 20.5 * 100 / size, 1)', 'centre = 21.5'),
    'centre not rounded': ('centre = round(1 + 20.5 * 100 / size, 1)', 'centre = 1 + 20.5 * 100 / size'),
    'Y centre is the X one shifted': ('centres[row] = (centre, centre)', 'centres[row] = (centre, 21.5)'),
    'others on any axis': ('if other["map"] == point["map"] and other[axis] != centres[other["map"]][index]]',
                           'if other["map"] == point["map"] and other is not point]'),
    'others on any map': ('if other["map"] == point["map"] and other[axis] != centres[other["map"]][index]]',
                          'if other[axis] != centres[other["map"]][index]]'),
    'radius at or beyond': ('if others and min(others) > STRAY_DISTANCE and point not in left_out:',
                            'if others and min(others) >= STRAY_DISTANCE and point not in left_out:'),
    'centre-only target emptied': ('if others and min(others) > STRAY_DISTANCE and point not in left_out:',
                                   'if (not others or min(others) > STRAY_DISTANCE) and point not in left_out:'),
    'twice listed': ('if others and min(others) > STRAY_DISTANCE and point not in left_out:', 'if others and min(others) > STRAY_DISTANCE:'),
    'radius 5': ('STRAY_DISTANCE = 3.0', 'STRAY_DISTANCE = 5.0'),
    'no exemptions': ('    if target in exempt:\n        return []\n', ''),
    'wiki gaps not exempt': (' | set(coverage.get("wikiGaps", {}))', ''),
    'every B rank exempt': ('if record["policy"] == "published-discrete-set"}', '}'),
    'unknown map passes': ('            fail("target %d: map %r has no known centre" % (target, point["map"]))\n',
                           '            return []\n'),
    'empty target allowed': ('        fail("target %d: the stray filter would empty it" % target)\n', '        pass\n'),
    'offset allowed': ('if m.get("OffsetX") != 0 or m.get("OffsetY") != 0:', 'if m.get("OffsetX") != 0:'),
    'no SizeFactor allowed': ('not isinstance(size, int) or size <= 0:', 'not isinstance(size, int) or size < 0:'),
    'duplicate map allowed': ('        if row in centres:\n            fail("map %d listed twice" % row)\n', ''),
    'bad RowId allowed': ('not isinstance(row, int) or row <= 0:', 'not isinstance(row, int) or row < 0:'),
    'bad exempt key allowed': ('if not key.isdigit() or str(int(key)) != key:', 'if False:'),
    'reference not pinned': ('    if digest != want:\n', '    if False:\n'),
    'kept keeps strays': ('    points = [point for point in points if point not in left_out]\n    if not points:',
                          '    if not points:'),
    'old usage accepted': ('if len(sys.argv) != 5:', 'if len(sys.argv) not in (4, 5):'),
    'reference pin moved': ('REFERENCE_SHA256 = "ab622835', 'REFERENCE_SHA256 = "00622835'),
}

def quiet_check(source):
    with contextlib.redirect_stdout(io.StringIO()):
        return check(source)


failed = quiet_check(SOURCE)
if failed:
    print('hunt spawn points maker: FAILED: ' + '; '.join(failed))
    sys.exit(1)
for label, (old, new) in mutants.items():
    assert SOURCE.count(old) == 1, 'mutant anchor not unique: ' + label
    assert quiet_check(SOURCE.replace(old, new)), 'mutant survived: ' + label
print(f'hunt spawn points maker: passed, {len(mutants)} mutants caught')
