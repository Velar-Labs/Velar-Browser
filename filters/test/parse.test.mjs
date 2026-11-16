import test from 'node:test';
import assert from 'node:assert/strict';
import { parseOptions, compileNetworkRule, compileCosmeticRule } from '../src/parse.mjs';

test('host-only blocking rule', () => {
  const r = compileNetworkRule('||ads.example.com^');
  assert.equal(r.host, 'ads.example.com');
  assert.equal(r.exception, false);
});

test('third-party option and exception', () => {
  const r = compileNetworkRule('@@||good.example.com^$document');
  assert.equal(r.exception, true);
  assert.equal(r.host, 'good.example.com');
  assert.deepEqual(parseOptions('third-party,script').types, ['script']);
  assert.equal(parseOptions('third-party').thirdParty, true);
});

test('path rule becomes regex with literal', () => {
  const r = compileNetworkRule('||example.com/path/ad.js');
  assert.equal(r.host, null);
  assert.match(r.pattern.regex, /example\\\.com/);
  assert.equal(r.pattern.literal, 'example.com/path/ad.js');
});

test('unsupported options are skipped', () => {
  assert.equal(compileNetworkRule('||x.com^$redirect=noop.js'), null);
  assert.equal(compileNetworkRule('||x.com^$csp=script-src none'), null);
});

test('cosmetic generic and domain rule', () => {
  assert.deepEqual(compileCosmeticRule('##.generic-ad').domains, []);
  const r = compileCosmeticRule('example.com,~shop.example.com##.ad-banner');
  assert.deepEqual(r.domains, ['example.com']);
  assert.deepEqual(r.excludeDomains, ['shop.example.com']);
});

test('procedural and scriptlet cosmetics are skipped', () => {
  assert.equal(compileCosmeticRule('example.com##div:has-text(Sponsored)'), null);
  assert.equal(compileCosmeticRule('example.com#%#//scriptlet("abort")'), null);
  assert.equal(compileCosmeticRule('example.com#@#.ad'), null);
});
