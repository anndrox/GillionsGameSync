"""Stable 1.0.31.25 / Testing 0.0.129.8 (PC credits review 12-24, 3.1 and 3.2; PP 12-24): the hunt spawn points ship as two files,
each with its own sources and license, and players see no difference. Source only: no network, game or build.
  J1 Joined, the two files rebuild 1.0.31.24's single file byte for byte (sha256 4b389e34): no flag can change.
  J2 The wiki file names a Console Games Wiki page revision for each of its targets and FATEs, and nothing else.
  J3 The Teamcraft file names Teamcraft's two published files and the live map data, with that source's targets listed.
  J4 The build puts Teamcraft's file in the DLL, and THIRD-PARTY-NOTICES.txt and the wiki pair (only when present) beside it.
  J5 The package packs the notice always and the wiki pair both or neither, as the source tree has them; a stale build copy stops
     it. The public release check takes exactly those lists from 1.0.31.25, and only the three files before.
  J6 THIRD-PARTY-NOTICES.txt holds Teamcraft's license at commit acc77d4 unchanged.
  J7 The plugin reads the wiki file from its own folder and joins it; missing or damaged, every other point is used (HuntRouteTests W1).
Every check has a mutant below that must make it fail on that check.
"""
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
NAMES = ('data/hunt-spawn-points-v1.json', 'data/hunt-spawn-points-wiki-v1.json', 'GillionsGameSync.csproj', 'scripts/package.ps1',
         'scripts/verify-public-stable-release.ps1', 'THIRD-PARTY-NOTICES.txt', 'PluginHuntRoute.cs', 'HuntRoute.cs')
SINGLE_FILE = '4b389e3458423ca759aaef70f8039614d5bd92ff0adef13d6334ef83adce3a9a'  # data/hunt-spawn-points-v1.json in 1.0.31.24
TEAMCRAFT = 'https://raw.githubusercontent.com/ffxiv-teamcraft/ffxiv-teamcraft/acc77d406cc50a78caf0210f805ec7b069607af0/'
LIVE_MAP = 'https://us-central1-ffxivteamcraft.cloudfunctions.net/getMappyData'
WIKI = 'https://ffxiv.consolegameswiki.com/mediawiki/index.php?title='
MIT_TEXT_SHA256 = '554788ad7daa43165289212641a3ee29b4c8dd14f51e73a77e1ba40ecf86db0b'  # LICENSE at acc77d4, 1072 bytes
MIT_TEXT_LENGTH = 1072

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
VERIFY = ("    $allowed = if ([version]$assemblyVersion -lt [version]'1.0.31.25') { @(, $expectedNames) } else {\n"
          "      @((@($expectedNames + 'THIRD-PARTY-NOTICES.txt') | Sort-Object),\n"
          "        (@($expectedNames + 'THIRD-PARTY-NOTICES.txt' + 'hunt-spawn-points-wiki-v1.json' + 'HUNT-POINTS-WIKI-LICENSE.txt') | Sort-Object))\n"
          "    }\n"
          "    Assert-Condition (@($allowed | Where-Object { ($names -join '|') -ceq ($_ -join '|') }).Count -eq 1)")
LOAD = ("        var wiki = HuntSpawnFile.ReadWiki(pluginInterface.AssemblyLocation.DirectoryName, out var read);\n"
        "        spawns = HuntSpawnFile.Join(spawns, wiki, out var joined);\n")
JOIN_NONE = '        if (wiki is null) { state = "not used"; return main; }\n'
JOIN_OVERLAP = ('        if (wiki.Targets.Keys.Any(main.Targets.ContainsKey) || wiki.Fates.Keys.Any(main.Fates.ContainsKey)) '
                '{ state = "overlaps, not used"; return main; }\n')
WIKI_NAME = 'internal const string WikiFileName = "hunt-spawn-points-wiki-v1.json";'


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
    single = {'schemaVersion': 1, 'meaning': main.get('meaning'), 'source': main.get('source'),
              'provenance': [entry.get('url') for entry in main.get('provenance', [])[:2]],
              'targets': {key: targets[key] for key in sorted(targets, key=int)},
              'fates': {key: fates[key] for key in sorted(fates, key=int)}}
    rebuilt = json.dumps(single, ensure_ascii=True, separators=(',', ':')).encode('ascii')
    need(not overlap and hashlib.sha256(rebuilt).hexdigest() == SINGLE_FILE
         and all('\n' not in files[name] and '\r' not in files[name] for name in NAMES[:2]),
         'J1 joined, the two one-line files are 1.0.31.24\'s single file byte for byte')
    pages = wiki.get('provenance', [])
    named_targets = [str(t) for page in pages for t in page.get('targets', [])]
    named_fates = [str(f) for page in pages for f in page.get('fates', [])]
    need(sorted(named_targets) == sorted(wiki['targets']) and sorted(named_fates) == sorted(wiki['fates'])
         and len(set(named_targets)) == len(named_targets) and len(wiki['targets']) == 78 and list(wiki['fates']) == ['238']
         and all(page.get('url', '').startswith(WIKI) and page['url'].endswith('&oldid=%d' % page.get('revision', -1))
                 and len(page.get('sha256', '')) == 64 and page.get('attribution') == 'Final Fantasy XIV Online Wiki / ConsoleGamesWiki contributors'
                 for page in pages),
         'J2 the wiki file names a page revision for each of its targets and FATEs, and nothing else')
    sources = main.get('provenance', [])
    live = [entry for entry in sources if entry.get('url') == LIVE_MAP]
    need([entry.get('url') for entry in sources] == [TEAMCRAFT + 'libs/data/src/lib/json/monsters.json', TEAMCRAFT + 'libs/data/src/lib/json/fates.json', LIVE_MAP]
         and len(live) == 1 and len(live[0].get('targets', [])) == 25 and all(str(t) in main['targets'] for t in live[0]['targets'])
         and all(len(entry.get('sha256', '')) == 64 for entry in sources),
         'J3 the Teamcraft file names Teamcraft\'s published files and the live map data with its targets')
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
         and 'getMappyData' in notice,
         'J6 the notice holds Teamcraft\'s license unchanged and names the other sources')
    route, spawn = files['PluginHuntRoute.cs'], files['HuntRoute.cs']
    build = between(route, 'private HuntRouteGeography BuildHuntRouteGeography() {', '\n    }\n')
    join = between(spawn, 'internal static HuntSpawnFile? Join(', '\n    }\n')
    need(LOAD in build and build.find('spawns = HuntSpawnFile.Parse(bytes);') < build.find(LOAD) and route.count('HuntSpawnFile.ReadWiki(') == 1
         and JOIN_NONE in join and JOIN_OVERLAP in join and spawn.count(WIKI_NAME) == 1,
         'J7 the plugin reads the wiki file from its own folder and joins it, never in place of the built-in file')
    return failed


def main():
    files = {name: (ROOT / name).read_text(encoding='utf-8') for name in NAMES}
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
        'live map targets unlisted': (main_json, '"targets":[6,', '"targets":[', 'J3'),
        'live map source unnamed': (main_json, LIVE_MAP, 'https://example.invalid/', 'J3'),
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
        'wiki file unnamed': ('THIRD-PARTY-NOTICES.txt', 'its notice, history and license text are in HUNT-POINTS-WIKI-LICENSE.txt', 'its notice is elsewhere', 'J6'),
        'wiki file never read': ('PluginHuntRoute.cs', LOAD, '        string read = "missing", joined = "not used";\n', 'J7'),
        'wiki read before the built-in file': ('PluginHuntRoute.cs', LOAD, '', 'J7'),
        'a missing wiki file empties the routes': ('HuntRoute.cs', JOIN_NONE, '        if (wiki is null) { state = "not used"; return null; }\n', 'J7'),
        'an overlapping wiki file joined': ('HuntRoute.cs', JOIN_OVERLAP, '', 'J7'),
        'another file name': ('HuntRoute.cs', WIKI_NAME, 'internal const string WikiFileName = "hunt-spawn-points-v1.json";', 'J7'),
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
    print(f'Hunt spawn files PASS: 7 checks; {len(mutants)} mutants caught, each on its named check.')


if __name__ == '__main__':
    main()
