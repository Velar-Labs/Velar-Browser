import { mkdirSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { buildPack } from './pack.mjs';

const lines = [
  '||ads.example.com^',
  '||tracker.example.net^$third-party',
  '||example.com/path/ad.js',
  '@@||good.example.com^',
  '##.generic-ad',
  'example.com##.ad-banner',
  'example.com#@#.generic-ad'
];

const out = resolve(import.meta.dirname, '../../shared-tests/fixture-pack');
mkdirSync(out, { recursive: true });
const { pack } = buildPack(lines, [{ name: 'fixture', url: 'local', sha256: 'x', license: 'GPL-3.0' }]);
for (const [name, content] of Object.entries(pack.files)) {
  writeFileSync(resolve(out, name), content);
}
console.log('fixture pack written to', out);
