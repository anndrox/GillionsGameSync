"""#1382 items 5 and 11 (PP 12-22): scripts/make-hunt-spawn-points.py guards the spawn file with the Site's own map-centre
stray rule (Site scripts/refresh-hunt-reference.py at fe9ea3cd2): each map's own centre, round(1 + 20.5 x 100 / SizeFactor, 1),
on X and on Y; a centre point is a stray when its target has same-map points off that centre on that axis and none within 3.0;
the Site's published B-rank tables and wiki gaps are exempt; a filter never empties a target. Stable 1.0.31.25 / Testing 0.0.129.8
(PC credits review 12-24, PP 12-24): two outputs, Teamcraft's and the wiki's, each with its sources; every source the Site files
name must be known with its pinned sha256; a marked target whose points are not from its mark stops the maker, unless named in
MARKED_BUT_TEAMCRAFT. The cases below plant data (the Site files are not in this repo); the regeneration from the pinned Site
files is in the PR, and hunt-spawn-files-joined-test.py checks the shipped pair. Each mutant must fail a case.
Usage: python -I -X utf8 tests/hunt-spawn-points-maker-test.py
"""
import contextlib
import hashlib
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
                    {'RowId': 53, 'SizeFactor': 100, 'OffsetX': 0, 'OffsetY': 0},
                    {'RowId': 4, 'SizeFactor': 100, 'OffsetX': 0, 'OffsetY': 0}]}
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
                sys.argv = ['make-hunt-spawn-points.py', 'one', 'two', 'three', 'four']
                need(stops(m['main']), 'four arguments (the one-output usage) stop the maker')
                sys.argv = ['make-hunt-spawn-points.py', 'one', 'two', 'three', 'four', 'five']
                need(stops(m['main']), 'five arguments (the usage without replacement points) stop the maker')
            finally:
                sys.argv = argv
            # R1 Q7/Q8 (12-22): main() itself reads each Site file through its own pin. Planted files, with the module's
            # pins pointed at their sha256; a one-byte change in one file must stop main() on that file's own pin line,
            # before any output is written. The control run with every file as pinned must write the output.
            def plant(name, data):
                path = os.path.join(work, name)
                with open(path, 'wb') as handle:
                    handle.write(data)
                return path, hashlib.sha256(data).hexdigest()
            input_doc = {'huntPositions': {'368': [pt(10, 10), pt(11, 11), pt(22.6, 30)], '251': [pt(10, 17, 4), pt(12, 19, 4)],
                                           '116': [pt(22, 8.3, 30)], '6': [pt(10, 17.1, 53)]},
                         'huntFates': {'5': {'id': 5, 'area': pt(12, 13)}, '238': {'id': 238, 'area': pt(22, 8.3, 30)}},
                         'sources': [{'url': url, 'sha256': m['KNOWN_SOURCES'][url][0]} for url in m['KNOWN_SOURCES'] if m['KNOWN_SOURCES'][url][1] != 'live map']}
            def page(title, revision):
                return {'url': '%s%s&oldid=%d' % (m['WIKI_PAGE'], title, revision), 'sha256': 'a' * 64, 'revision': revision, 'attribution': m['WIKI_ATTRIBUTION']}
            coverage_doc = {'bRanks': {'251': {'policy': 'published-discrete-set', 'source': page('White_Joker', 1550833),
                                               'positions': [pt(10, 17, 4), pt(12, 19, 4), pt(12, 23, 4)]}},
                            'wikiGaps': {'116': {'source': page('U%27Ghamaro_Bedesman', 1544835), 'positions': [pt(22, 8.3, 30)], 'fateId': 238}},
                            'ordinarySource': {'url': m['LIVE_MAP'], 'sha256': m['KNOWN_SOURCES'][m['LIVE_MAP']][0], 'capturedAt': '2026-10-04T21:12:03Z'},
                            'ordinarySupplement': {'6': {'positions': [pt(10, 17.1, 53), pt(11.8, 16.8, 53)]}}}
            # The PC's replacement points (12-24): the live map's one target (6) replaced, in the page's order, with a real point at
            # its map's centre that the map-centre rule would leave out (as 143's 21.5, 21.4: the other point is 3.7 away); one
            # missed row added to 251's table.
            replacement_doc = {'source': 'Console Games Wiki', 'license': 'GFDL', 'note': 'planted',
                               'targets': [{'target': 6, 'mapId': 53, 'page': 'Crater Golem', 'revision': 1550763, 'points': [[25.0, 22.6], [21.5, 21.4]]}],
                               'addToExisting': [{'target': 251, 'page': 'White Joker', 'revision': 1550833, 'points': [[11.0, 20.0]]}]}
            input_bytes = json.dumps(input_doc).encode('utf-8')
            replacement_bytes = json.dumps(replacement_doc).encode('utf-8')
            reference_bytes = json.dumps(CATALOG).encode('utf-8')
            coverage_bytes = json.dumps(coverage_doc).encode('utf-8')
            one_byte = {'input': input_bytes.replace(b'"id": 5', b'"id": 6'),
                        'reference': reference_bytes.replace(b'"SizeFactor": 95', b'"SizeFactor": 96'),
                        'coverage': coverage_bytes.replace(b'"251"', b'"252"'),
                        'replacement': replacement_bytes.replace(b'1550763', b'1550764')}
            for name, good in (('input', input_bytes), ('reference', reference_bytes), ('coverage', coverage_bytes), ('replacement', replacement_bytes)):
                bad = one_byte[name]
                need(len(bad) == len(good) and sum(a != b for a, b in zip(bad, good)) == 1, 'the planted ' + name + ' change is one byte')
            files = {name: plant(name + '.json', data) for name, data in
                     (('input', input_bytes), ('reference', reference_bytes), ('coverage', coverage_bytes), ('replacement', replacement_bytes))}
            changed = {name: plant(name + '-one-byte.json', data) for name, data in one_byte.items()}
            pins = {'input': 'INPUT_SHA256', 'reference': 'REFERENCE_SHA256', 'coverage': 'COVERAGE_SHA256', 'replacement': 'REPLACEMENT_SHA256'}
            saved = {name: m[pin] for name, pin in pins.items()}

            def run_main(paths, out, wiki_out=None):
                text, argv = io.StringIO(), sys.argv
                try:
                    sys.argv = ['make-hunt-spawn-points.py', paths['input'], paths['reference'], paths['coverage'], paths['replacement'], out, wiki_out or out + '.wiki']
                    with contextlib.redirect_stdout(text):
                        stopped = stops(m['main'])
                finally:
                    sys.argv = argv
                return stopped, text.getvalue().splitlines()

            try:
                for name, pin in pins.items():
                    m[pin] = files[name][1]
                saved_marked = m['MARKED_BUT_TEAMCRAFT']
                m['MARKED_BUT_TEAMCRAFT'] = set()
                out = os.path.join(work, 'control.json')
                stopped, lines = run_main({name: files[name][0] for name in pins}, out)
                need(not stopped and os.path.exists(out) and os.path.exists(out + '.wiki') and 'left out 1 map-centre points (X or Y) from 1 targets' in lines,
                     'main() with every planted file as pinned writes both outputs (control)')
                if not stopped:
                    team, wiki = (json.load(open(path, encoding='ascii')) for path in (out, out + '.wiki'))
                    need(sorted(team['targets']) == ['368'] and sorted(team['fates']) == ['5'] and sorted(wiki['targets']) == ['116', '251', '6']
                         and sorted(wiki['fates']) == ['238'], 'the split: wiki tables, their FATE and the replaced live map target to the wiki file')
                    need([entry['url'] for entry in team['provenance']] == [url for url in m['KNOWN_SOURCES'] if m['KNOWN_SOURCES'][url][1] == 'teamcraft']
                         and 'getMappyData' not in json.dumps(team) + json.dumps(wiki), 'the Teamcraft file names its two files; no live map data ships')
                    need(wiki['targets']['6'] == [53, [25.0, 22.6, 21.5, 21.4]],
                         'a replaced target: the page\'s points in its order, and a real point at the map centre kept (Sylvan Snarl, 143)')
                    need(wiki['targets']['251'] == [4, [10, 17, 11.0, 20.0, 12, 19]], 'an added row joins its table, sorted')
                    need([(p['page'], p['revision'], p['targets'], p['fates'], p.get('from')) for p in wiki['provenance']]
                         == [('Crater Golem', 1550763, [6], [], 'replacement points'), ("U'Ghamaro Bedesman", 1544835, [116], [238], None),
                             ('White Joker', 1550833, [251], [], None)]
                         and wiki['provenance'][0]['url'] == m['WIKI_PAGE'] + 'Crater_Golem&oldid=1550763' and 'sha256' not in wiki['provenance'][0],
                         'the wiki file names each page and revision, the replacement pages as such')
                    need('changed from 1.0.31.24: 2 targets (6 251)' in lines and any(line.startswith('live map data (') and 'not used' in line for line in lines),
                         'the maker says what changed, and that the live map data is not used')

                def planted(change):
                    doc = {'input': json.loads(input_bytes), 'coverage': json.loads(coverage_bytes), 'replacement': json.loads(replacement_bytes)}
                    change(doc)
                    paths = {name: files[name][0] for name in pins}
                    for name in ('input', 'coverage', 'replacement'):
                        paths[name], m[pins[name]] = plant(name + '-planted.json', json.dumps(doc[name]).encode('utf-8'))
                    try:
                        out = os.path.join(work, 'planted.json')
                        for stale in (out, out + '.wiki'):
                            if os.path.exists(stale):
                                os.remove(stale)  # this case's own output, made by the case before
                        stopped, lines = run_main(paths, out)
                        return stopped, lines, os.path.exists(out) or os.path.exists(out + '.wiki')
                    finally:
                        for name in ('input', 'coverage', 'replacement'):
                            m[pins[name]] = files[name][1]

                def stops_without_output(change, name, text):
                    stopped, lines, wrote = planted(change)
                    need(stopped and not wrote and any(text in line for line in lines), name + ' (got %r)' % (lines[-1:] or ['nothing'],))

                def unknown(doc):
                    doc['input']['sources'].append({'url': 'https://example.invalid/points.json', 'sha256': 'b' * 64})
                stops_without_output(unknown, 'a source the maker does not know stops it', 'names a source this script does not know')
                def resha(doc):
                    doc['input']['sources'][0]['sha256'] = 'c' * 64
                stops_without_output(resha, 'a known source with another sha256 stops it', 'not the pinned')
                def no_fates(doc):
                    doc['input']['sources'] = [entry for entry in doc['input']['sources'] if not entry['url'].endswith('fates.json')]
                stops_without_output(no_fates, 'a community file without both Teamcraft files stops it', "Teamcraft's monsters.json and fates.json")
                def other_live(doc):
                    doc['coverage']['ordinarySource']['url'] = m['TEAMCRAFT'] + 'libs/data/src/lib/json/monsters.json'
                    doc['coverage']['ordinarySource']['sha256'] = m['KNOWN_SOURCES'][doc['coverage']['ordinarySource']['url']][0]
                stops_without_output(other_live, 'an ordinary source other than the live map stops it', 'not the live map data')
                def not_revision(doc):
                    doc['coverage']['bRanks']['251']['source']['url'] = m['WIKI_PAGE'] + 'White_Joker'
                stops_without_output(not_revision, 'a wiki page without its revision stops it', 'not a Console Games Wiki revision')
                def other_wiki(doc):
                    doc['coverage']['bRanks']['251']['source']['url'] = 'https://example.invalid/index.php?title=White_Joker&oldid=1550833'
                stops_without_output(other_wiki, 'a table from another site stops it', 'not a Console Games Wiki revision')
                def no_attribution(doc):
                    doc['coverage']['bRanks']['251']['source']['attribution'] = ''
                stops_without_output(no_attribution, 'a wiki page without the attribution stops it', 'not a Console Games Wiki revision')
                def extra_point(doc):
                    doc['input']['huntPositions']['251'].append(pt(30, 30, 4))
                stops_without_output(extra_point, 'a wiki-marked target with a point not in its table stops it', 'its points are not from it')
                m['MARKED_BUT_TEAMCRAFT'] = {251}
                def extra_point_no_rows(doc):  # 251 is Teamcraft's here, so no row is added to its table
                    extra_point(doc)
                    doc['replacement']['addToExisting'] = []
                stopped, lines, wrote = planted(extra_point_no_rows)
                need(not stopped and wrote and "kept as Teamcraft's: target 251, marked with White Joker revision 1550833" in lines,
                     'a target named in MARKED_BUT_TEAMCRAFT is kept as Teamcraft\'s, and said')
                stops_without_output(lambda doc: None, 'a MARKED_BUT_TEAMCRAFT target whose points now match its table stops it', 'is no longer a marked target')
                m['MARKED_BUT_TEAMCRAFT'] = set()
                def live_extra(doc):
                    doc['input']['huntPositions']['6'].append(pt(30, 30, 53))
                stops_without_output(live_extra, 'a live-map target with a point not from the live map stops it', 'marked with the live map data')
                def live_unshipped(doc):
                    doc['coverage']['ordinarySupplement']['9999'] = {'positions': [pt(10, 10, 53)]}
                stops_without_output(live_unshipped, 'a live-map target that is not shipped stops it', 'is not a shipped Teamcraft target')
                def twice(doc):
                    doc['coverage']['wikiGaps']['251'] = doc['coverage']['bRanks']['251']
                stops_without_output(twice, 'a target marked twice stops it', 'is marked twice')
                def fate_elsewhere(doc):
                    doc['input']['huntFates']['238']['area'] = pt(30, 30, 30)
                stops_without_output(fate_elsewhere, 'a wiki FATE whose area is not in its table stops it', 'whose area is not from it')
                def unshipped(doc):
                    doc['coverage']['wikiGaps']['9998'] = dict(doc['coverage']['wikiGaps']['116'], fateId=0)
                stops_without_output(unshipped, 'a wiki table for a target that is not shipped stops it', 'is not a shipped target')
                # The replacement points (PC 12-24): every guard fires.
                def replace_case(change, name, text):
                    def edit(doc):
                        change(doc['replacement'], doc)
                    stops_without_output(edit, name, text)
                replace_case(lambda r, d: r['targets'].append(dict(r['targets'][0], target=368)), 'a replacement for a target the live map did not give stops it', 'are not exactly the live map targets')
                replace_case(lambda r, d: r.update(targets=[]), 'a live map target left without replacement stops it', 'are not exactly the live map targets')
                replace_case(lambda r, d: r['targets'][0].update(mapId=4), 'a replacement on another map stops it', 'not the shipped map')
                replace_case(lambda r, d: r['targets'][0].update(points=[]), 'a replacement without points stops it', 'has no points')
                replace_case(lambda r, d: r['targets'][0].update(points=[[25.0, 22.6, 30.0]]), 'a replacement point that is not [x, y] stops it', 'is not [x, y]')
                replace_case(lambda r, d: r['targets'][0].update(points=[[25.0, 22.6], [25.0, 22.6]]), 'a replacement point listed twice stops it', 'twice')
                replace_case(lambda r, d: r['targets'][0].update(points=[[50.0, 22.6]]), 'a replacement point off the map stops it', 'coordinate out of range')
                replace_case(lambda r, d: r['targets'][0].pop('revision'), 'a replacement without its page revision stops it', 'has no page revision')
                replace_case(lambda r, d: r['targets'][0].update(page='White Joker', revision=1550833), 'a replacement page that is a table\'s page stops it', "already a table's page")
                replace_case(lambda r, d: r.update(extra=1), 'a replacement file with other keys stops it', 'not the pinned set')
                replace_case(lambda r, d: r['addToExisting'][0].update(target=368), 'rows added to a Teamcraft target stop it', "not a wiki table's target")
                replace_case(lambda r, d: r['addToExisting'][0].update(target=6), 'rows added to a replaced target stop it', "not a wiki table's target")
                replace_case(lambda r, d: r['addToExisting'][0].update(revision=1), 'rows added from another revision stop it', "not its table's")
                replace_case(lambda r, d: r['addToExisting'][0].update(points=[[12, 19]]), 'a row already in its table stops it', 'already in its table')
                def rule_on_wiki(doc):
                    doc['coverage']['bRanks']['251']['policy'] = 'community-points'
                    doc['input']['huntPositions']['251'].append(pt(21.5, 30, 4))
                    doc['coverage']['bRanks']['251']['positions'].append(pt(21.5, 30, 4))
                stops_without_output(rule_on_wiki, 'the map-centre rule leaving out a wiki target\'s point stops it', "runs on Teamcraft's points only")
                same = run_main({name: files[name][0] for name in pins}, os.path.join(work, 'same.json'), os.path.join(work, 'same.json'))
                need(same[0], 'one path for both outputs stops it')
                m['MARKED_BUT_TEAMCRAFT'] = saved_marked
                for name in pins:
                    paths = {other: files[other][0] for other in pins}
                    paths[name] = changed[name][0]
                    out = os.path.join(work, name + '-changed-out.json')
                    stopped, lines = run_main(paths, out)
                    want = 'STOP: %s sha256 %s is not the pinned %s' % ('replacement points' if name == 'replacement' else name, changed[name][1], files[name][1])
                    need(stopped and lines == [want] and not os.path.exists(out),
                         'main() stops on a one-byte-changed ' + name + ' file, on its own pin line, with no output')
            finally:
                for name, pin in pins.items():
                    m[pin] = saved[name]
        need(m['REFERENCE_SHA256'] == 'ab622835e41933c7c5ce9a0997654efb0635f931581f412aed9676570d8ae6b9'
             and m['COVERAGE_SHA256'] == '9e08d5755177dddc8f75925b5e687e76d0803b8a6591ed7f644bbc7ff4d694a0'
             and m['REPLACEMENT_SHA256'] == '36944f49d0f3968507068232aac8c7f1f106520f418ae41de8e2593707aa87de'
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
    'old usage accepted': ('if len(sys.argv) != 7:', 'if len(sys.argv) not in (6, 7):'),
    'unknown source passes': ('    if url not in KNOWN_SOURCES:\n        fail(', '    if False:\n        fail('),
    'source sha unchecked': ('    if sha256 != KNOWN_SOURCES[url][0]:', '    if False:'),
    'one Teamcraft file enough': ('if kinds.count("teamcraft") != 2:', 'if kinds.count("teamcraft") < 1:'),
    'any ordinary source': ('if known(live["url"], live.get("sha256"), "the coverage file") != "live map":', 'if False:'),
    'revision not in the address': ('or url != "%s%s&oldid=%d" % (WIKI_PAGE, url[len(WIKI_PAGE):].split("&")[0], revision)', ''),
    'attribution unchecked': (' or page.get("attribution") != WIKI_ATTRIBUTION', ''),
    'any points match': ('    return all((point["map"], point["x"], point["y"]) in table for point in points)', '    return True'),
    'mismatch kept silently': ('            fail("target %d is marked with a wiki table but its points are not from it" % target)', '            continue'),
    'exceptions not by name': ('            if target in MARKED_BUT_TEAMCRAFT:', '            if True:'),
    'stale exception kept': ('        if target in wiki_targets or str(target) not in marked:', '        if False:'),
    'live map mismatch kept': ('            fail("target %d is marked with the live map data but its points are not from it" % target)', '            pass'),
    'live map unshipped kept': ('if str(target) != key or target not in targets or target in wiki_targets:\n            fail("live map', 'if False:\n            fail("live map'),
    'marked twice allowed': ('            if key in marked:\n                fail(', '            if False:\n                fail('),
    'wiki FATE unchecked': ('if fate not in fates or not same_points([fates[fate][3]], record):', 'if fate not in fates:'),
    'unshipped wiki table allowed': ('if str(target) != key or target not in targets:\n            fail("wiki table', 'if False:\n            fail("wiki table'),
    'one path for both': ('    if sys.argv[5] == sys.argv[6]:', '    if False:'),
    'live map still listed': ('        "provenance": published,', '        "provenance": published + [{"url": LIVE_MAP}],'),
    'rule on wiki points allowed': ('    if ran_on & set(wiki_targets):', '    if False:'),
    'replacement read unpinned': ('replacement = pinned(sys.argv[4], REPLACEMENT_SHA256, "replacement points")', 'replacement = json.loads(open(sys.argv[4]).read())'),
    'replacement checked against the coverage pin': ('pinned(sys.argv[4], REPLACEMENT_SHA256,', 'pinned(sys.argv[4], COVERAGE_SHA256,'),
    'replacement pin moved': ('REPLACEMENT_SHA256 = "36944f49', 'REPLACEMENT_SHA256 = "00944f49'),
    'replacement keys unchecked': ('if sorted(replacement) != ["addToExisting", "license", "note", "source", "targets"]:', 'if False:'),
    'replacement set unchecked': ('    if replaced != sorted(live):', '    if False:'),
    'replacement map unchecked': ('if entry.get("mapId") != targets[target][0]:', 'if False:'),
    'replacement without points': ('if not isinstance(points, list) or not points:', 'if not isinstance(points, list):'),
    'replacement point shape unchecked': ('if not isinstance(pair, list) or len(pair) != 2:', 'if not isinstance(pair, list):'),
    'replacement duplicate allowed': ('            if point in out:\n', '            if False:\n'),
    'replacement range unchecked': ('point = {"map": map_, "x": coordinate(pair[0]), "y": coordinate(pair[1])}', 'point = {"map": map_, "x": pair[0], "y": pair[1]}'),
    'page revision unchecked': ('if not isinstance(title, str) or not title or isinstance(revision, bool) or not isinstance(revision, int) or revision <= 0:', 'if not isinstance(title, str):'),
    'replacement page reuses a table page': ('        if url in pages:\n', '        if False:\n'),
    'replacement stays Teamcraft': ('        wiki_targets[target] = page\n        changed.append(target)', '        changed.append(target)'),
    'replacement points not used': ('        targets[target] = [targets[target][0], [value for point in points for value in (point["x"], point["y"])], points]\n        url = page_address(', '        url = page_address('),
    'replacement order sorted': ('        points = points_of(entry, target, targets[target][0])\n', '        points = sorted(points_of(entry, target, targets[target][0]), key=lambda p: (p["x"], p["y"]))\n'),
    'added rows on any target': ('if target not in wiki_targets or target in live:', 'if target not in targets:'),
    'added rows any revision': ('if (page["page"], page["revision"]) != (title, revision):', 'if False:'),
    'added rows twice': ('if len({(p["x"], p["y"]) for p in points}) != len(points):', 'if False:'),
    'added rows unsorted': ('points = sorted(points, key=lambda p: (p["x"], p["y"]))', 'points = points'),
    'reference pin moved': ('REFERENCE_SHA256 = "ab622835', 'REFERENCE_SHA256 = "00622835'),
    # R1 Q7/Q8 (12-22): main() reads a Site file without its pin.
    'reference read unpinned': ('map_centres(pinned(sys.argv[2], REFERENCE_SHA256, "reference"))',
                                'map_centres(json.loads(open(sys.argv[2]).read()))'),
    'coverage read unpinned': ('coverage = pinned(sys.argv[3], COVERAGE_SHA256, "coverage")',
                               'coverage = json.loads(open(sys.argv[3]).read())'),
    'input read unpinned': ('source = pinned(sys.argv[1], INPUT_SHA256, "input")', 'source = json.loads(open(sys.argv[1]).read())'),
    'reference checked against the coverage pin': ('pinned(sys.argv[2], REFERENCE_SHA256, "reference")',
                                                   'pinned(sys.argv[2], COVERAGE_SHA256, "reference")'),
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
