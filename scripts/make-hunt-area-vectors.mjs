// Make tests/GillionsGameSync.HuntRouteTests/hunt-area-vectors-v1.json: the Site's own spawn areas for every target in
// data/hunt-spawn-points-v1.json, so HuntSpawnArea (HuntRoute.cs) is tested against the Site's code, not a copy of it.
// #1382 (PP 12-14). Read-only on its inputs. Stable 1.0.31.25 (PP 12-24): the spawn points are two files, joined as the plugin
// joins them (HuntSpawnFile.Join: a target in both stops).
// Usage: node scripts/make-hunt-area-vectors.mjs <Site checkout at SITE_COMMIT> <data/hunt-spawn-points-v1.json>
//        <data/hunt-spawn-points-wiki-v1.json> <output>
import {createHash} from 'node:crypto';
import {readFileSync, writeFileSync, existsSync} from 'node:fs';
import {join} from 'node:path';
import {pathToFileURL} from 'node:url';

const SITE_COMMIT = 'bb65444bcd7eeefe78e3c59497fc47d55dcf9deb';
const MODEL_PATH = 'apps/web/src/hunt-area-model.mjs';
const MODEL_SHA256 = '8133bac553e771a0ad689937188a95bc74f7e49f636b3decd661dae1a256c51a';
const [site, spawnPath, wikiPath, output] = process.argv.slice(2);
const stop = message => { console.error('STOP: ' + message); process.exit(1); };
if (!site || !spawnPath || !wikiPath || !output || process.argv.length !== 6) stop('usage: make-hunt-area-vectors.mjs <site> <spawn file> <wiki spawn file> <output>');
if (existsSync(output)) stop('output exists: ' + output);
const modelFile = join(site, MODEL_PATH);
const modelBytes = readFileSync(modelFile);
const modelSha = createHash('sha256').update(modelBytes).digest('hex');
if (modelSha !== MODEL_SHA256) stop(`model sha256 ${modelSha} is not ${MODEL_SHA256}`);
const {huntReferenceClusters, huntLocationCandidates, HUNT_AREA_MODEL} = await import(pathToFileURL(modelFile).href);
const spawnBytes = readFileSync(spawnPath);
const wikiBytes = readFileSync(wikiPath);
const spawn = JSON.parse(spawnBytes.toString('utf8'));
const wiki = JSON.parse(wikiBytes.toString('utf8'));
for (const key of Object.keys(wiki.targets)) if (key in spawn.targets) stop('target ' + key + ' is in both spawn files');
spawn.targets = Object.fromEntries(Object.entries({...spawn.targets, ...wiki.targets}).sort((a, b) => Number(a[0]) - Number(b[0])));
const order = (a, b) => b.sourceCount - a.sourceCount || a.compactness - b.compactness || a.mapX - b.mapX || a.mapY - b.mapY
  || a.candidateId.localeCompare(b.candidateId); // the Site's order (huntLocationCandidates)
const targets = {};
for (const [key, [map, flat]] of Object.entries(spawn.targets)) {
  const referenceCandidates = [];
  for (let i = 0; i < flat.length; i += 2) referenceCandidates.push({mapX: flat[i], mapY: flat[i + 1]});
  const s = {route: {target: {targetId: Number(key)}, reference: {locationSemantic: 'ORDINARY_AREA', Map: map, map: {TerritoryType: 1}}},
    mapId: map, territoryId: 1, referenceCandidates};
  const areas = huntReferenceClusters(s).sort(order);
  const first = huntLocationCandidates({...s, referenceCandidates: [...referenceCandidates]});
  if (!areas.length || first.length !== 1 || first[0].mapX !== areas[0].mapX || first[0].mapY !== areas[0].mapY) stop('site order differs for target ' + key);
  targets[key] = areas.map(a => [a.mapX, a.mapY, a.sourceCount]);
}
const result = {schemaVersion: 1, meaning: 'The Site\'s spawn areas (anchor X, anchor Y, point count) for every target of the plugin\'s spawn file, in the Site\'s order.',
  source: {siteCommit: SITE_COMMIT, model: HUNT_AREA_MODEL, path: MODEL_PATH, sha256: modelSha,
    spawnFileSha256: createHash('sha256').update(spawnBytes).digest('hex'), wikiFileSha256: createHash('sha256').update(wikiBytes).digest('hex')}, targets};
writeFileSync(output, JSON.stringify(result) + '\n');
console.log(`${Object.keys(targets).length} targets, ${Object.values(targets).reduce((n, a) => n + a.length, 0)} areas; model ${modelSha}`);
