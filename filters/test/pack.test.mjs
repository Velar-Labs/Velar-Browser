import test from 'node:test';
import assert from 'node:assert/strict';
import { buildPack } from '../src/pack.mjs';

const lines = [
  '||ads.example.com^',
  '||tracker.example.net^$third-party',
  '||example.com/path/ad.js',
  '@@||good.example.com^',
  '##.generic-ad',
  'example.com##.ad-banner',
  'example.com#@#.generic-ad'
];

test('pack separates hosts, patterns, exceptions and cosmetics', () => {
  const { blocklist, pack } = buildPack(lines, [{ name: 'fixture', url: 'local', sha256: 'x', license: 'GPL-3.0' }]);
  assert.ok(blocklist.hosts.includes('ads.example.com'));
  assert.ok(blocklist.hosts.includes('tracker.example.net'));
  assert.equal(blocklist.exceptions.hosts.includes('good.example.com'), true);
  assert.equal(blocklist.patterns.length, 1);
  assert.ok(pack.files['hosts.txt'].includes('ads.example.com'));
  assert.ok(pack.files['cosmetic_generic.txt'].includes('.generic-ad'));
  assert.equal(pack.files['cosmetic_domains.tsv'].includes('example.com\t.ad-banner'), true);
  assert.equal(pack.files['meta.json'].includes('"hosts"'), true);
});
