import { createHash } from 'node:crypto';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildPack } from './pack.mjs';

const HERE = dirname(fileURLToPath(import.meta.url));
const ROOT = resolve(HERE, '..');
const CACHE = resolve(ROOT, 'cache');
const OUT = resolve(ROOT, 'out');
const SOURCES = [
  { name: 'EasyList', url: 'https://easylist.to/easylist/easylist.txt', license: 'GPL-3.0' },
  { name: 'EasyPrivacy', url: 'https://easylist.to/easylist/easyprivacy.txt', license: 'GPL-3.0' }
];

const offline = process.argv.includes('--offline');

async function loadSource(src) {
  await mkdir(CACHE, { recursive: true });
  const file = resolve(CACHE, `${src.name}.txt`);
  let bytes;
  if (offline) {
    if (!existsSync(file)) throw new Error(`missing cached list ${file}`);
    bytes = await readFile(file);
  } else {
    const res = await fetch(src.url, { redirect: 'follow' });
    if (!res.ok) throw new Error(`${src.url} -> HTTP ${res.status}`);
    bytes = Buffer.from(await res.arrayBuffer());
    await writeFile(file, bytes);
  }
  const sha256 = createHash('sha256').update(bytes).digest('hex');
  const text = bytes.toString('utf8');
  const lines = text.split(/\r?\n/).filter(line => line.trim());
  return { meta: { ...src, sha256 }, lines };
}

const loaded = [];
for (const src of SOURCES) loaded.push(await loadSource(src));
const lines = loaded.flatMap(s => s.lines);
const sources = loaded.map(s => s.meta);
const { blocklist, pack } = buildPack(lines, sources);

await mkdir(resolve(OUT, 'pack'), { recursive: true });
await writeFile(resolve(OUT, 'blocklist.json'), JSON.stringify(blocklist));
for (const [name, content] of Object.entries(pack.files)) {
  await writeFile(resolve(OUT, 'pack', name), content);
}
console.log(`hosts=${blocklist.hosts.length} patterns=${blocklist.patterns.length} ` +
  `exceptions=${blocklist.exceptions.hosts.length} cosmetic=${blocklist.cosmetic.generic.length}`);
