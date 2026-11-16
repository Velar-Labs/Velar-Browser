import test from 'node:test';
import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { loadPack, hostBlocked, patternBlocked, cosmeticFor } from '../src/verify.mjs';

test('golden fixture pack is enforced', () => {
  const pack = loadPack(fileURLToPath(new URL('../../shared-tests/fixture-pack', import.meta.url)));
  assert.equal(hostBlocked(pack, 'ads.example.com'), true);
  assert.equal(hostBlocked(pack, 'good.example.com'), false);
  assert.equal(patternBlocked(pack, 'https://example.com/path/ad.js', 'example.com'), true);
  assert.equal(cosmeticFor(pack, 'example.com').includes('.ad-banner'), true);
});
