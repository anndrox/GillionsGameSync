"""Stable 1.0.31.25 / Testing 0.0.129.8 (PC credits review 12-24, 3.1 and 3.2; PP 12-24): the hunt spawn points ship as two files,
each with its own sources and license. Source only: no network, game or build.
  J1 Joined, the two files are 1.0.31.24's single file (sha256 4b389e34) except exactly the 27 targets in CHANGED, each as
     listed before and after (PC hunt points 12-24, PP 12-24: the 25 live map targets take wiki points; 573 and 579 gain a row).
  J2 The wiki file names a Console Games Wiki page revision for each of its targets and FATEs, and nothing else: the Site's
     tables with their sha256, and the 25 replacement pages.
  J3 The Teamcraft file names Teamcraft's two published files and nothing else: no live map data in either file.
  J4 The build puts Teamcraft's file in the DLL, and THIRD-PARTY-NOTICES.txt and the wiki pair (only when present) beside it.
  J5 The package packs the notice always and the wiki pair both or neither, as the source tree has them; a stale build copy stops
     it. The public release check takes exactly those lists from 1.0.31.25, and only the three files before.
  J6 THIRD-PARTY-NOTICES.txt holds Teamcraft's license at commit acc77d4 unchanged.
  J7 The plugin reads the wiki file from its own folder and joins it; missing or damaged, every other point is used (HuntRouteTests W1).
  J8 HUNT-POINTS-WIKI-LICENSE.txt is the PC's notice byte for byte, names every page revision of the wiki file, and holds the
     GNU Free Documentation License.
     J7 also: the joined points are what the route planner gets, the geography returning the join's result with nothing in
     between (the PC's review of f1faae27, c: wiki points read but never used passed every source check).
Every check has a mutant below that must make it fail on that check.
"""
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('data/hunt-spawn-points-v1.json', 'data/hunt-spawn-points-wiki-v1.json', 'GillionsGameSync.csproj', 'scripts/package.ps1',
         'scripts/verify-public-stable-release.ps1', 'THIRD-PARTY-NOTICES.txt', 'PluginHuntRoute.cs', 'HuntRoute.cs', 'HUNT-POINTS-WIKI-LICENSE.txt')
# handoffs/plugin/pc-hunt-points-20261224/HUNT-POINTS-WIKI-LICENSE.txt (the PC, 12-24), LF, UTF-8
WIKI_LICENSE_SHA256 = '86cc299b7c4edb8605ba297138a2678b97946e77ff4800e3e27aafa9cb517212'
REPLACED = [6, 18, 21, 38, 43, 47, 51, 56, 68, 93, 106, 111, 117, 136, 143, 148, 153, 158, 162, 168, 181, 186, 202, 212, 243]
SINGLE_FILE = '4b389e3458423ca759aaef70f8039614d5bd92ff0adef13d6334ef83adce3a9a'  # data/hunt-spawn-points-v1.json in 1.0.31.24
TEAMCRAFT = 'https://raw.githubusercontent.com/ffxiv-teamcraft/ffxiv-teamcraft/acc77d406cc50a78caf0210f805ec7b069607af0/'
LIVE_MAP = 'https://us-central1-ffxivteamcraft.cloudfunctions.net/getMappyData'
WIKI = 'https://ffxiv.consolegameswiki.com/mediawiki/index.php?title='
MIT_TEXT_SHA256 = '554788ad7daa43165289212641a3ee29b4c8dd14f51e73a77e1ba40ecf86db0b'  # LICENSE at acc77d4, 1072 bytes
MIT_TEXT_LENGTH = 1072
CHANGED = {  # the 27 targets 1.0.31.25 changes (PC hunt points 12-24): [map, points] in 1.0.31.24, then now
    '6': ([4,[10.0,17.1,10.0,18.7,11.8,16.8]],
           [4,[10.0,17.8,9.0,16.0]]),
    '18': ([5,[27.2,15.7,27.3,18.9,28.2,13.1,28.3,11.7,29.3,13.2,29.9,11.8,30.4,13.6,30.6,12.7,31.5,15.1,32.5,14.5,32.6,13.9]],
           [5,[26.0,18.0,32.0,14.0,29.0,12.0]]),
    '21': ([5,[23.3,15.1,23.8,14.9,24.1,14.6,24.3,15.3]],
           [5,[23.2,14.6,28.0,17.0]]),
    '38': ([5,[25.5,18.6,26.6,18.5,27.5,20.0,28.0,17.8,28.1,17.8,28.6,18.6]],
           [5,[28.0,17.0]]),
    '43': ([5,[25.6,23.7,26.4,23.1,26.9,24.3,27.2,25.0,27.4,24.9]],
           [5,[25.3,23.9]]),
    '47': ([4,[12.9,21.3,12.9,22.2,13.6,21.8,13.9,22.5]],
           [4,[12.6,22.3]]),
    '51': ([5,[29.0,20.7,29.1,20.9]],
           [5,[29.0,20.7]]),
    '56': ([4,[12.3,19.4,12.5,20.9,12.6,21.0,12.9,18.6,13.3,20.4,13.4,19.0,14.2,19.8,14.5,18.6]],
           [4,[14.0,19.0,13.0,20.0,15.0,17.0,12.1,19.3,15.0,24.0]]),
    '68': ([4,[11.3,19.9,11.8,20.3]],
           [4,[11.8,20.2]]),
    '93': ([5,[21.3,21.1,21.5,21.5,22.9,21.0,23.8,20.7,24.5,21.7,25.1,22.6,28.6,20.8]],
           [5,[28.5,20.9,28.6,20.8,24.5,21.6,23.7,20.6]]),
    '106': ([5,[21.1,21.8,21.5,21.4,22.9,21.0,23.1,21.8,23.7,20.6,25.0,21.4,28.3,20.7,28.7,21.3]],
           [5,[25.0,21.4,23.0,21.4]]),
    '111': ([5,[20.4,10.9,21.3,10.5,24.3,10.6,24.4,11.8,25.1,10.1]],
           [5,[20.4,10.9]]),
    '117': ([5,[29.1,20.8,32.6,20.6]],
           [5,[28.0,20.0,32.0,20.0]]),
    '136': ([5,[27.3,15.7,28.1,17.1,28.5,16.3,29.0,16.6,29.2,17.3]],
           [5,[27.0,16.0]]),
    '143': ([5,[21.4,21.1,21.5,21.5,22.9,21.0,23.7,20.6,25.0,22.7,25.1,22.6,28.1,20.7]],
           [5,[21.5,21.4,25.0,22.6]]),
    '148': ([5,[32.4,20.6]],
           [5,[32.0,20.0]]),
    '153': ([4,[9.9,16.7,9.9,19.0,10.0,17.0,10.1,18.8,10.8,17.0,10.8,17.5,11.5,18.3,11.8,17.2,11.9,15.5,11.9,16.9,12.0,15.1,12.4,17.5,12.5,16.9]],
           [4,[11.8,15.8,9.9,16.7]]),
    '158': ([5,[28.5,11.8,28.5,13.1,28.5,16.3,28.8,12.8,28.9,17.8,29.2,11.2,29.3,14.0,29.4,13.8,30.4,16.8,31.8,14.3,32.2,15.2,32.7,14.4]],
           [5,[27.0,21.0,27.0,24.0,26.0,21.0,32.0,15.0,28.0,17.0]]),
    '162': ([5,[25.2,14.0,25.8,13.5,26.6,12.7,26.6,13.6]],
           [5,[23.0,14.0,25.0,13.0]]),
    '168': ([4,[15.7,21.9,15.7,22.1,16.7,22.2,17.1,21.6,17.9,22.3]],
           [4,[17.0,22.0,16.0,22.0,15.0,21.0]]),
    '181': ([5,[22.9,17.9,23.7,18.7,23.9,17.1,24.4,17.1,24.7,17.0]],
           [5,[24.2,16.8]]),
    '186': ([5,[25.5,20.7,26.4,20.9,27.1,21.7,27.5,22.2,28.4,21.2]],
           [5,[25.6,20.6]]),
    '202': ([4,[10.8,22.5,10.9,23.5,11.3,22.3,11.6,23.3,12.3,22.8]],
           [4,[11.0,22.0,15.0,28.0]]),
    '212': ([5,[25.7,17.7,28.2,13.1,28.9,12.2,28.9,16.7,28.9,17.8,29.6,11.5,29.6,13.5,29.7,12.6,30.1,12.2,30.5,15.9,32.6,13.9,32.7,14.6]],
           [5,[27.0,21.0,27.0,24.0,26.0,21.0,28.0,17.0,21.0,10.0,30.4,15.9]]),
    '243': ([5,[21.5,21.6,22.9,20.6,23.0,20.5,23.2,21.0,24.0,20.4]],
           [5,[22.9,20.5]]),
    '573': ([492,[11.2,18.4,15.0,15.7,17.0,7.2,19.5,10.5,21.3,22.2,22.2,13.7,22.5,17.5,25.2,11.4,26.7,18.9]],
           [492,[11.2,18.4,15.0,15.7,17.0,7.2,19.5,10.5,21.3,22.2,22.2,13.7,22.5,17.5,25.2,11.4,26.7,18.9,31.6,20.2]]),
    '579': ([495,[8.5,35.0,9.5,18.6,10.2,24.2,12.5,35.7,14.5,22.3,15.0,30.1,17.0,24.0,17.5,35.0]],
           [495,[8.5,35.0,9.5,18.6,10.2,24.2,12.2,35.9,12.5,35.7,14.5,22.3,15.0,30.1,17.0,24.0,17.5,35.0]]),
}

EMBED = '<EmbeddedResource Include="data/hunt-spawn-points-v1.json" LogicalName="GillionsGameSync.HuntSpawnPoints.json" />'
NOTICE_COPY = '<None Include="THIRD-PARTY-NOTICES.txt" CopyToOutputDirectory="PreserveNewest" />'
WIKI_COPY = ('<None Include="data/hunt-spawn-points-wiki-v1.json" Condition="Exists(\'data/hunt-spawn-points-wiki-v1.json\')" '
             'Link="hunt-spawn-points-wiki-v1.json" CopyToOutputDirectory="PreserveNewest" />')
LICENSE_COPY = '<None Include="HUNT-POINTS-WIKI-LICENSE.txt" Condition="Exists(\'HUNT-POINTS-WIKI-LICENSE.txt\')" CopyToOutputDirectory="PreserveNewest" />'
PACK_NOTICE = "$packageFiles += (Join-Path $output 'THIRD-PARTY-NOTICES.txt')\n"
PACK_ONE = "if ($wikiInSource -eq 1) { throw "
PACK_BOTH = ("  if ($wikiInSource -eq 2) {\n"
             "    if (-not (Test-Path -LiteralPath $built -PathType Leaf)) { throw \"Missing package file: $built\" }\n"
             "    if ((Get-FileHash -LiteralPath $built -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath $wikiSources[$i] -Algorithm SHA256).Hash) {")
PACK_STALE = "  } elseif (Test-Path -LiteralPath $built) {\n    throw "
PACK_PARTS = ("$wikiParts = @('hunt-spawn-points-wiki-v1.json', 'HUNT-POINTS-WIKI-LICENSE.txt')\n"
              "$wikiSources = @((Join-Path $root 'data/hunt-spawn-points-wiki-v1.json'), (Join-Path $root 'HUNT-POINTS-WIKI-LICENSE.txt'))\n")
VERIFY = ("    if ([version]$assemblyVersion -lt [version]'1.0.31.25') { $allowed = @(, $expectedNames) } else {\n"
          "      $allowed = @((@($expectedNames + 'THIRD-PARTY-NOTICES.txt') | Sort-Object),\n"
          "        (@($expectedNames + 'THIRD-PARTY-NOTICES.txt' + 'hunt-spawn-points-wiki-v1.json' + 'HUNT-POINTS-WIKI-LICENSE.txt') | Sort-Object))\n"
          "    }\n"
          "    Assert-Condition (@($allowed | Where-Object { ($names -join '|') -ceq ($_ -join '|') }).Count -eq 1)")
LOAD = ("        var wiki = HuntSpawnFile.ReadWiki(pluginInterface.AssemblyLocation.DirectoryName, out var read);\n"
        "        spawns = HuntSpawnFile.Join(spawns, wiki, out var joined);\n")
JOIN_NONE = '        if (wiki is null) { state = "not used"; return main; }\n'
JOIN_OVERLAP = ('        if (wiki.Targets.Keys.Any(main.Targets.ContainsKey) || wiki.Fates.Keys.Any(main.Fates.ContainsKey)) '
                '{ state = "overlaps, not used"; return main; }\n')
WIKI_NAME = 'internal const string WikiFileName = "hunt-spawn-points-wiki-v1.json";'
USE = ('        spawns = HuntSpawnFile.Join(spawns, wiki, out var joined);\n'
       '        log.Information("Hunt spawn points: built-in file {Main}; wiki file {Read}, {Joined}.", main, read, joined);\n'
       '        return new(new TeleportFares(places, relays), [.. aetherytes], spawns);')


def between(text, start, end):
    at = text.find(start)
    if at < 0:
        return ''
    stop = text.find(end, at + len(start))
    return text[at:stop if stop >= 0 else len(text)]


def check(files):
    failed = []

    def need(ok, name):
        if not ok:
            failed.append(name)

    try:
        main, wiki = json.loads(files[NAMES[0]]), json.loads(files[NAMES[1]])
    except ValueError:
        return ['J1 a spawn file does not parse']
    targets, fates = dict(main['targets']), dict(main['fates'])
    overlap = set(targets) & set(wiki['targets']) or set(fates) & set(wiki['fates'])
    targets.update(wiki['targets'])
    fates.update(wiki['fates'])
    now = all(targets.get(key) == after for key, (before, after) in CHANGED.items())
    targets.update({key: before for key, (before, after) in CHANGED.items()})
    single = {'schemaVersion': 1, 'meaning': main.get('meaning'), 'source': main.get('source'),
              'provenance': [entry.get('url') for entry in main.get('provenance', [])[:2]],
              'targets': {key: targets[key] for key in sorted(targets, key=int)},
              'fates': {key: fates[key] for key in sorted(fates, key=int)}}
    rebuilt = json.dumps(single, ensure_ascii=True, separators=(',', ':')).encode('ascii')
    need(not overlap and now and len(CHANGED) == 27 and hashlib.sha256(rebuilt).hexdigest() == SINGLE_FILE
         and all('\n' not in files[name] and '\r' not in files[name] for name in NAMES[:2]),
         'J1 joined, the two one-line files are 1.0.31.24\'s single file except exactly the 27 listed targets')
    pages = wiki.get('provenance', [])
    named_targets = [str(t) for page in pages for t in page.get('targets', [])]
    named_fates = [str(f) for page in pages for f in page.get('fates', [])]
    need(sorted(named_targets) == sorted(wiki['targets']) and sorted(named_fates) == sorted(wiki['fates'])
         and len(set(named_targets)) == len(named_targets) and len(wiki['targets']) == 103 and list(wiki['fates']) == ['238']
         and all(page.get('url', '').startswith(WIKI) and page['url'].endswith('&oldid=%d' % page.get('revision', -1))
                 and (len(page.get('sha256', '')) == 64) != (page.get('from') == 'replacement points')
                 and page.get('attribution') == 'Final Fantasy XIV Online Wiki / ConsoleGamesWiki contributors'
                 for page in pages)
         and sorted(t for page in pages if page.get('from') == 'replacement points' for t in page['targets']) == REPLACED,
         'J2 the wiki file names a page revision for each of its targets and FATEs, and nothing else')
    sources = main.get('provenance', [])
    need([entry.get('url') for entry in sources] == [TEAMCRAFT + 'libs/data/src/lib/json/monsters.json', TEAMCRAFT + 'libs/data/src/lib/json/fates.json']
         and all(len(entry.get('sha256', '')) == 64 for entry in sources) and not any(str(t) in main['targets'] for t in REPLACED)
         and 'getMappyData' not in files[NAMES[0]] and 'getMappyData' not in files[NAMES[1]],
         'J3 the Teamcraft file names Teamcraft\'s published files and nothing else; no live map data ships')
    project = files['GillionsGameSync.csproj']
    need(project.count(EMBED) == 1 and project.count(NOTICE_COPY) == 1 and project.count(WIKI_COPY) == 1 and project.count(LICENSE_COPY) == 1
         and project.count('hunt-spawn-points-wiki-v1.json') == 3,
         'J4 Teamcraft\'s file in the DLL; the notice always and the wiki pair only when present beside it')
    package, verify = files['scripts/package.ps1'], files['scripts/verify-public-stable-release.ps1']
    need(PACK_NOTICE in package and PACK_PARTS in package and PACK_ONE in package and PACK_BOTH in package and PACK_STALE in package
         and package.find(PACK_NOTICE) < package.find('foreach ($file in $packageFiles) {') and VERIFY in verify,
         'J5 the package and the release check: the notice always, the wiki pair both or neither, three files before 1.0.31.25')
    notice = files['THIRD-PARTY-NOTICES.txt']
    start = notice.find('MIT License\n')
    mit = notice[start:start + MIT_TEXT_LENGTH].encode('ascii', 'replace') if start >= 0 else b''
    need(hashlib.sha256(mit).hexdigest() == MIT_TEXT_SHA256 and '\r' not in notice and 'HUNT-POINTS-WIKI-LICENSE.txt' in notice
         and 'getMappyData' not in notice and 'Console Games Wiki' in notice,
         'J6 the notice holds Teamcraft\'s license unchanged and names the other sources')
    license = files['HUNT-POINTS-WIKI-LICENSE.txt']
    def page_named(url):
        return url in license or url.replace('%28', '(').replace('%29', ')') in license
    need(hashlib.sha256(license.encode('utf-8')).hexdigest() == WIKI_LICENSE_SHA256 and '\r' not in license
         and all(page_named(page.get('url', '')) for page in pages) and 'GNU Free Documentation License' in license
         and 'Version 1.3, 3 November 2008' in license,
         'J8 the wiki license file is the PC\'s notice, names every page revision, and holds the license text')
    route, spawn = files['PluginHuntRoute.cs'], files['HuntRoute.cs']
    build = between(route, 'private HuntRouteGeography BuildHuntRouteGeography() {', '\n    }\n')
    join = between(spawn, 'internal static HuntSpawnFile? Join(', '\n    }\n')
    need(LOAD in build and build.find('spawns = HuntSpawnFile.Parse(bytes);') < build.find(LOAD) and route.count('HuntSpawnFile.ReadWiki(') == 1
         and JOIN_NONE in join and JOIN_OVERLAP in join and spawn.count(WIKI_NAME) == 1,
         'J7 the plugin reads the wiki file from its own folder and joins it, never in place of the built-in file')
    if not (build.endswith(USE) and build.count('spawns = ') == 3 and route.count('HuntSpawnFile.Join(') == 1) and not any(f.startswith('J7 ') for f in failed):
        failed.append('J7 the plugin reads the wiki file from its own folder and joins it, never in place of the built-in file (the planner gets the joined points)')
    return failed


def main():
    files = {name: next((ROOT / 'src').rglob(name), ROOT / name).read_text(encoding='utf-8') for name in NAMES}
    files = {name: (text if name.startswith('data/') or name.endswith('.txt') else text.replace('\r\n', '\n')) for name, text in files.items()}
    failed = check(files)
    if failed:
        raise SystemExit('Hunt spawn files FAILED: ' + '; '.join(failed))
    wiki_json, main_json = NAMES[1], NAMES[0]
    moved = json.loads(files[wiki_json])
    point = moved['targets']['251'][1]
    mutants = {
        'a wiki point changed': (wiki_json, json.dumps(point, separators=(',', ':')), json.dumps([point[0] + 1] + point[1:], separators=(',', ':')), 'J1'),
        'a wiki target in both files': (main_json, '"targets":{"1":', '"targets":{"251":[4,[10.0,17.0]],"1":', 'J1'),
        'a line ending': (wiki_json, '"schemaVersion":1,', '"schemaVersion":1,\n', 'J1'),
        'a Teamcraft FATE dropped': (main_json, '"366":[20,14.41,6.84]', '"99366":[20,14.41,6.84]', 'J1'),
        'a wiki target without its page': (wiki_json, '"targets":[251]', '"targets":[]', 'J2'),
        'a page that is not a revision': (wiki_json, '&oldid=1550833"', '"', 'J2'),
        'the attribution dropped': (wiki_json, '"attribution":"Final Fantasy XIV Online Wiki / ConsoleGamesWiki contributors","targets":[251]', '"attribution":"","targets":[251]', 'J2'),
        'a changed target not as listed': (wiki_json, '"143":[5,[21.5,21.4,25.0,22.6]]', '"143":[5,[25.0,22.6]]', 'J1'),
        'a listed change not made': (wiki_json, ',31.6,20.2]]', ']]', 'J1'),
        'a replacement page dropped': (wiki_json, '"from":"replacement points","targets":[143]', '"from":"replacement points","targets":[]', 'J2'),
        'a replacement page claims a sha': (wiki_json, '"from":"replacement points","targets":[143]', '"sha256":"%s","from":"replacement points","targets":[143]' % ('a' * 64), 'J2'),
        'live map source named again': (main_json, ',"targets":{"1":', ',"x":"getMappyData","targets":{"1":', 'J3'),
        'a third source': (main_json, '"provenance":[', '"provenance":[{"url":"https://example.invalid/","sha256":"%s"},' % ('b' * 64), 'J3'),
        'license file changed': ('HUNT-POINTS-WIKI-LICENSE.txt', 'Huntsalot\n', 'Somebody\n', 'J8'),
        'a page not in the license': ('HUNT-POINTS-WIKI-LICENSE.txt', 'title=Sylvan_Snarl&oldid=1600961', 'title=Sylvan_Snarl&oldid=1', 'J8'),
        'wiki points built in': ('GillionsGameSync.csproj', WIKI_COPY, '<EmbeddedResource Include="data/hunt-spawn-points-wiki-v1.json" />', 'J4'),
        'wiki file always copied': ('GillionsGameSync.csproj', " Condition=\"Exists('data/hunt-spawn-points-wiki-v1.json')\"", '', 'J4'),
        'notice not copied': ('GillionsGameSync.csproj', NOTICE_COPY, '', 'J4'),
        'notice not packed': ('scripts/package.ps1', PACK_NOTICE, '', 'J5'),
        'wiki without its license packed': ('scripts/package.ps1', PACK_ONE, 'if ($false) { throw ', 'J5'),
        'stale build copy packed': ('scripts/package.ps1', PACK_STALE, "  } elseif ($false) {\n    throw ", 'J5'),
        'built copy not compared': ('scripts/package.ps1', ' -cne (Get-FileHash', ' -and $false -cne (Get-FileHash', 'J5'),
        'old releases may hold more': ('scripts/verify-public-stable-release.ps1', "-lt [version]'1.0.31.25'", "-lt [version]'0.0.0.1'", 'J5'),
        'any list passes': ('scripts/verify-public-stable-release.ps1', '}).Count -eq 1)', '}).Count -ge 0)', 'J5'),
        'license text changed': ('THIRD-PARTY-NOTICES.txt', 'WITHOUT WARRANTY OF ANY KIND', 'WITHOUT ANY WARRANTY', 'J6'),
        'copyright line dropped': ('THIRD-PARTY-NOTICES.txt', 'Copyright (c) 2017', 'Copyright 2017', 'J6'),
        'wiki file unnamed': ('THIRD-PARTY-NOTICES.txt', 'principal authors and the license text are in\nHUNT-POINTS-WIKI-LICENSE.txt', 'principal authors and the license text are elsewhere', 'J6'),
        'wiki file never read': ('PluginHuntRoute.cs', LOAD, '        string read = "missing", joined = "not used";\n', 'J7'),
        'wiki read before the built-in file': ('PluginHuntRoute.cs', LOAD, '', 'J7'),
        'a missing wiki file empties the routes': ('HuntRoute.cs', JOIN_NONE, '        if (wiki is null) { state = "not used"; return null; }\n', 'J7'),
        'an overlapping wiki file joined': ('HuntRoute.cs', JOIN_OVERLAP, '', 'J7'),
        'another file name': ('HuntRoute.cs', WIKI_NAME, 'internal const string WikiFileName = "hunt-spawn-points-v1.json";', 'J7'),
        'joined, then the built-in file returned': ('PluginHuntRoute.cs', '        var main = spawns is null ? "refused" : "read";\n' + LOAD + USE.split('\n', 1)[1],
                                                    '        var main = spawns is null ? "refused" : "read";\n        var builtIn = spawns;\n' + LOAD
                                                    + USE.split('\n', 1)[1].replace('[.. aetherytes], spawns);', '[.. aetherytes], builtIn);'), 'J7'),
        'join result dropped': ('PluginHuntRoute.cs', '[.. aetherytes], spawns);', '[.. aetherytes], null);', 'J7'),
        'spawns replaced after the join': ('PluginHuntRoute.cs', '        return new(new TeleportFares(places, relays), [.. aetherytes], spawns);',
                                           '        spawns = HuntSpawnFile.Join(null, wiki, out _);\n        return new(new TeleportFares(places, relays), [.. aetherytes], spawns);', 'J7'),
        'join thrown away': ('PluginHuntRoute.cs', '        spawns = HuntSpawnFile.Join(spawns, wiki, out var joined);', '        _ = HuntSpawnFile.Join(spawns, wiki, out var joined);', 'J7'),
    }
    for label, (name, old, new, expect) in mutants.items():
        if files[name].count(old) != 1:
            raise SystemExit(f'Hunt spawn files: mutant "{label}" does not apply (its text is not in {name} exactly once)')
        changed = dict(files, **{name: files[name].replace(old, new)})
        if label == 'wiki read before the built-in file':
            changed['PluginHuntRoute.cs'] = files['PluginHuntRoute.cs'].replace(LOAD, '').replace(
                '        HuntSpawnFile? spawns = null;\n', '        HuntSpawnFile? spawns = null;\n' + LOAD)
        hit = check(changed)
        if not any(line.startswith(expect + ' ') for line in hit):
            raise SystemExit(f'Hunt spawn files: mutant "{label}" survived {expect} (failed: {hit})')
    print(f'Hunt spawn files PASS: 8 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
