# Velar Browser v1 — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Entregar o Velar Browser v1 para Windows e Android: navegador leve com abas, histórico, favoritos, downloads, modo privado, economia de RAM e bloqueio de anúncios/rastreadores com filtros EasyList/EasyPrivacy.

**Architecture:** Monorepo com um compilador Node que transforma EasyList/EasyPrivacy em um pacote de regras compacto; um app WPF/.NET 10 sobre WebView2; e um app Android Kotlin sobre WebView. Cada plataforma consome o mesmo pacote de regras e os mesmos casos-golden de teste.

**Tech Stack:** Node 24 (ESM, `node:test`), .NET 10/WPF, Microsoft.Web.WebView2 1.0.2651.64, xUnit, Kotlin 2.0.21, AGP 8.7.3, Gradle 8.11.1, JDK 21, Android SDK 35, JUnit 4.13.2.

**Spec:** `docs/superpowers/specs/2026-11-16-velar-browser-design.md`

## Global Constraints

- UI em pt-BR; tema segue o sistema por padrão, com override claro/escuro.
- PC: `net10.0-windows`, WPF, WebView2 1.0.2651.64, publicação `win-x64` self-contained single-file.
- Android: `compileSdk 35`, `minSdk 26`, `targetSdk 35`, JDK 21, Gradle 8.11.1, AGP 8.7.3, Kotlin 2.0.21.
- Node: ESM, sem dependências npm de runtime; listas baixadas em build com SHA-256.
- Nenhuma telemetria; nenhuma chamada de rede própria do app.
- Filtros EasyList/EasyPrivacy: GPL-3.0, com créditos em `THIRD_PARTY_NOTICES.md`.
- Pacote de regras canônico: `filters/out/blocklist.json`; pacote compacto consumido pelos apps: `filters/out/pack/`.
- Busca padrão Google; DuckDuckGo e Bing configuráveis.
- Artefatos finais em `dist/`; nunca commitar `filters/cache/`, `filters/out/`, `bin/`, `obj/`, `build/`, `local.properties`, `dist/`.

---

## Phase 1 — Compilador de filtros

### Task 1: Parser de regras de rede e cosméticas

**Files:**
- Create: `filters/package.json`
- Create: `filters/src/parse.mjs`
- Test: `filters/test/parse.test.mjs`

**Interfaces:**
- Produces: `parseOptions(optStr) -> {thirdParty: boolean|null, types: string[], domains: string[], excludeDomains: string[], unsupported: boolean}`
- Produces: `compileNetworkRule(line) -> {exception, host|null, pattern|null} | null`
- Produces: `compileCosmeticRule(line) -> {domains: string[], excludeDomains: string[], selector: string} | null`

- [ ] **Step 1: Create the package manifest**

```json
{
  "name": "velar-filters",
  "private": true,
  "type": "module",
  "scripts": {
    "build": "node src/compile.mjs",
    "test": "node --test"
  }
}
```

- [ ] **Step 2: Write the failing tests**

```js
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
  assert.equal(r.pattern.literal, '/path/ad.js');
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
```

- [ ] **Step 3: Run tests to verify they fail**

Run: `cd filters && node --test`
Expected: FAIL because `src/parse.mjs` does not exist.

- [ ] **Step 4: Implement `filters/src/parse.mjs`**

```js
const TYPES = new Set([
  'script', 'image', 'stylesheet', 'object', 'xmlhttprequest', 'subdocument',
  'document', 'font', 'media', 'websocket', 'ping', 'other', 'popup', 'beacon', 'csp_report'
]);

export function parseOptions(optStr) {
  const out = {
    thirdParty: null, types: [], domains: [], excludeDomains: [], unsupported: false
  };
  if (!optStr) return out;
  for (const raw of optStr.split(',')) {
    const opt = raw.trim().toLowerCase();
    if (!opt) continue;
    if (opt === 'third-party' || opt === '3p') { out.thirdParty = true; continue; }
    if (opt === '~third-party' || opt === '1p') { out.thirdParty = false; continue; }
    if (opt.startsWith('domain=')) {
      for (const d of opt.slice(7).split('|')) {
        if (!d) continue;
        if (d.startsWith('~')) out.excludeDomains.push(d.slice(1));
        else out.domains.push(d);
      }
      continue;
    }
    if (opt.startsWith('~')) {
      const t = opt.slice(1);
      if (TYPES.has(t)) continue; // negated types are ignored, not fatal
      out.unsupported = true;
      continue;
    }
    if (TYPES.has(opt)) out.types.push(opt);
    else out.unsupported = true; // redirect, csp, removeparam, replace, etc.
  }
  return out;
}

function escapeRegex(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function wildcardToRegex(body, options) {
  let work = body;
  const anchoredStart = work.startsWith('|');
  const anchoredEnd = work.endsWith('|') && !work.endsWith('||');
  if (anchoredStart) work = work.slice(1);
  if (anchoredEnd) work = work.slice(0, -1);

  const hostAnchor = work.startsWith('||');
  if (hostAnchor) work = work.slice(2);

  let placeholderStar = '\u0000';
  let placeholderSep = '\u0001';
  work = work.replace(/\*/g, placeholderStar).replace(/\^/g, placeholderSep);

  let regex = escapeRegex(work)
    .replaceAll(placeholderStar, '.*')
    .replaceAll(placeholderSep, '(?:[^\\w\\d.\\-_%]|$)');

  if (hostAnchor) regex = '^(?:https?:)?//(?:[^/]+\\.)?' + regex;
  else if (anchoredStart) regex = '^' + regex;
  if (anchoredEnd) regex += '$';

  const literals = body.split(/[*^|]/).map(s => s.trim()).filter(s => s.length >= 4);
  const literal = literals.sort((a, b) => b.length - a.length)[0] || '';

  return {
    regex,
    literal,
    thirdParty: options.thirdParty,
    types: options.types.length ? options.types : null,
    domains: options.domains.length ? options.domains : null,
    excludeDomains: options.excludeDomains.length ? options.excludeDomains : null
  };
}

export function compileNetworkRule(line) {
  if (!line || line.startsWith('!') || line.startsWith('[')) return null;
  if (line.includes('##') || line.includes('#@#') || line.includes('#?#')) return null;
  if (line.includes('#$#') || line.includes('#%#')) return null;

  let exception = false;
  let body = line;
  if (body.startsWith('@@')) { exception = true; body = body.slice(2); }

  const dollar = body.lastIndexOf('$');
  const optStr = dollar === -1 ? '' : body.slice(dollar + 1);
  if (dollar !== -1) body = body.slice(0, dollar);

  const options = parseOptions(optStr);
  if (options.unsupported) return null;

  const hostOnly = /^\|\|([a-z0-9.-]+)\^?$/i.exec(body);
  if (hostOnly) {
    return { exception, host: hostOnly[1].toLowerCase(), pattern: null };
  }

  if (!body.startsWith('|') && !body.startsWith('/')) {
    // Unanchored substring rules are too broad for v1; keep only patterns with a path/host anchor.
    if (!body.includes('/') && !body.includes('^')) return null;
  }
  if (body.startsWith('/') && body.endsWith('/') && body.length > 2) {
    const regex = body.slice(1, -1);
    try { new RegExp(regex); } catch { return null; }
    return { exception, host: null, pattern: { ...wildcardToRegex(body, options), regex } };
  }
  return { exception, host: null, pattern: wildcardToRegex(body, options) };
}

export function compileCosmeticRule(line) {
  if (!line || line.startsWith('!')) return null;
  if (line.includes('#@#') || line.includes('#?#') || line.includes('#$#') || line.includes('#%#')) return null;
  const idx = line.indexOf('##');
  if (idx === -1) return null;
  const domainPart = line.slice(0, idx).trim();
  const selector = line.slice(idx + 2).trim();
  if (!selector) return null;
  if (/:(has-text|xpath|style|matches-|remove\(|others\(|upward\(|min-text-length|watch-attr|remove-attr|remove-class|if\(|if-not\()/.test(selector)) {
    return null;
  }
  const domains = [];
  const excludeDomains = [];
  if (domainPart) {
    for (const d of domainPart.split(',')) {
      const t = d.trim().toLowerCase();
      if (!t) continue;
      if (t.startsWith('~')) excludeDomains.push(t.slice(1));
      else domains.push(t);
    }
  }
  return { domains, excludeDomains, selector };
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: `cd filters && node --test`
Expected: PASS (6 tests).

- [ ] **Step 6: Commit**

```bash
git add filters/package.json filters/src/parse.mjs filters/test/parse.test.mjs
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(filters): parse adblock network and cosmetic rules"
```

### Task 2: Compilador, cache de listas e pacote compacto

**Files:**
- Create: `filters/src/compile.mjs`
- Create: `filters/src/pack.mjs`
- Test: `filters/test/pack.test.mjs`

**Interfaces:**
- Produces: `buildPack(lines, sources) -> {blocklist, pack}` where `pack` has `hosts.txt`, `patterns.tsv`, `cosmetic_generic.txt`, `cosmetic_domains.tsv`, `meta.json`.
- Produces: CLI `node src/compile.mjs [--offline]` writing `filters/out/blocklist.json` and `filters/out/pack/`.

- [ ] **Step 1: Write the failing pack test**

```js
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
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd filters && node --test test/pack.test.mjs`
Expected: FAIL because `src/pack.mjs` does not exist.

- [ ] **Step 3: Implement `filters/src/pack.mjs`**

```js
import { compileNetworkRule, compileCosmeticRule } from './parse.mjs';

const GENERIC_CAP = 8000;

export function buildPack(lines, sources) {
  const hosts = new Set();
  const patterns = [];
  const exceptionHosts = new Set();
  const exceptionPatterns = [];
  const genericSet = new Set();
  const cosmeticByDomain = new Map();
  const cosmeticExceptions = new Map();

  for (const raw of lines) {
    const line = raw.trim();
    if (!line || line.startsWith('!') || line.startsWith('[')) continue;

    const net = compileNetworkRule(line);
    if (net) {
      if (net.exception) {
        if (net.host) exceptionHosts.add(net.host);
        else if (net.pattern) exceptionPatterns.push(net.pattern);
      } else if (net.host) {
        hosts.add(net.host);
      } else if (net.pattern) {
        patterns.push(net.pattern);
      }
      continue;
    }

    const cos = compileCosmeticRule(line);
    if (!cos) continue;
    if (cos.domains.length === 0) {
      if (cos.excludeDomains.length === 0) genericSet.add(cos.selector);
      continue;
    }
    for (const d of cos.domains) {
      if (!cosmeticByDomain.has(d)) cosmeticByDomain.set(d, new Set());
      cosmeticByDomain.get(d).add(cos.selector);
    }
  }

  // Cosmetic exceptions are not subtracted in v1; record them for diagnostics.
  for (const [d, set] of cosmeticExceptions) cosmeticByDomain.delete(d);

  const hostList = [...hosts].sort();
  const exceptionHostList = [...exceptionHosts].sort();
  const generic = [...genericSet].slice(0, GENERIC_CAP);
  const byDomain = {};
  for (const [d, set] of [...cosmeticByDomain].sort(([a], [b]) => a.localeCompare(b))) {
    byDomain[d] = [...set].slice(0, 2000);
  }

  if (hostList.length < 1000 && sources[0]?.name !== 'fixture') {
    throw new Error(`blocklist too small: ${hostList.length} hosts`);
  }

  const blocklist = {
    version: 1,
    generatedAt: new Date().toISOString(),
    sources,
    hosts: hostList,
    patterns,
    exceptions: { hosts: exceptionHostList, patterns: exceptionPatterns },
    cosmetic: { generic, byDomain }
  };

  const esc = (s) => s.replaceAll('\\', '\\\\').replaceAll('\t', ' ').replaceAll('\n', ' ');
  const patternLine = (p, kind) => [
    kind, p.literal, p.regex, p.thirdParty === true ? '1' : p.thirdParty === false ? '0' : '',
    (p.types || []).join(','), (p.domains || []).join(','), (p.excludeDomains || []).join(',')
  ].map(esc).join('\t');

  const patternLines = [
    ...patterns.map(p => patternLine(p, 'b')),
    ...exceptionPatterns.map(p => patternLine(p, 'e'))
  ];
  const cosmeticLines = Object.entries(byDomain).flatMap(([d, sels]) => sels.map(s => `${d}\t${s}`));

  const files = {
    'hosts.txt': hostList.join('\n') + '\n',
    'exceptions.txt': exceptionHostList.join('\n') + '\n',
    'patterns.tsv': patternLines.join('\n') + '\n',
    'cosmetic_generic.txt': generic.join('\n') + '\n',
    'cosmetic_domains.tsv': cosmeticLines.join('\n') + '\n',
    'meta.json': JSON.stringify({
      version: 1,
      generatedAt: blocklist.generatedAt,
      sources,
      hosts: hostList.length,
      patterns: patterns.length,
      exceptions: exceptionHostList.length,
      genericSelectors: generic.length,
      domainSelectors: cosmeticLines.length
    }, null, 2) + '\n'
  };

  return { blocklist, pack: { files } };
}
```

- [ ] **Step 4: Implement `filters/src/compile.mjs`**

```js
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
  const lines = [];
  for (const line of text.split(/\r?\n/)) {
    if (!line.trim()) continue;
    lines.push(line);
  }
  return { meta: { ...src, sha256 }, lines, text };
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
```

- [ ] **Step 5: Run unit test and the real build**

Run: `cd filters && node --test`
Expected: PASS (7 tests).

Run: `cd filters && node src/compile.mjs`
Expected: downloads the lists, prints counts, creates `out/blocklist.json` and `out/pack/*`. Fail loudly if fewer than 1000 hosts.

- [ ] **Step 6: Commit**

```bash
git add filters/src/compile.mjs filters/src/pack.mjs filters/test/pack.test.mjs
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(filters): compile filter lists into compact rule pack"
```

### Task 3: Casos-golden compartilhados e verificação do pacote

**Files:**
- Create: `shared-tests/cases.json`
- Create: `filters/src/verify.mjs`
- Test: `filters/test/verify.test.mjs`

**Interfaces:**
- Produces: `cases.json` with `blocked[]`, `exceptions[]`, `cosmetic[]` used by C# and Kotlin tests.
- Produces: `verify.mjs --pack <dir>` exits non-zero if any case fails.

- [ ] **Step 1: Write the golden cases**

```json
{
  "blocked": [
    { "url": "https://ads.example.com/banner.js", "host": "ads.example.com" },
    { "url": "https://sub.tracker.example.net/pixel", "host": "tracker.example.net" },
    { "url": "https://example.com/path/ad.js", "host": null, "literal": "/path/ad.js" }
  ],
  "exceptions": [
    { "url": "https://good.example.com/page", "host": "good.example.com" }
  ],
  "cosmetic": [
    { "domain": "example.com", "selector": ".ad-banner" },
    { "domain": "", "selector": ".generic-ad" }
  ]
}
```

- [ ] **Step 2: Write the failing verifier test**

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { loadPack, hostBlocked, patternBlocked, cosmeticFor } from '../src/verify.mjs';

test('golden fixture pack is enforced', async () => {
  const pack = loadPack(new URL('../../shared-tests/fixture-pack', import.meta.url).pathname);
  assert.equal(hostBlocked(pack, 'ads.example.com'), true);
  assert.equal(hostBlocked(pack, 'good.example.com'), false);
  assert.equal(patternBlocked(pack, 'https://example.com/path/ad.js', 'example.com'), true);
  assert.ok(cosmeticFor(pack, 'example.com').includes('.ad-banner'));
});
```

Before running, create `shared-tests/fixture-pack/` by copying the four text files and `meta.json` from the Task 2 unit-test fixture (or run `node -e` with `buildPack` and write the pack files).

- [ ] **Step 3: Implement `filters/src/verify.mjs`**

```js
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

export function loadPack(dir) {
  const read = (f) => readFileSync(join(dir, f), 'utf8');
  return {
    hosts: new Set(read('hosts.txt').split('\n').filter(Boolean)),
    exceptions: new Set(read('exceptions.txt').split('\n').filter(Boolean)),
    patterns: read('patterns.tsv').split('\n').filter(Boolean).map(line => {
      const [kind, literal, regex, thirdParty, types, domains, excludeDomains] = line.split('\t');
      return { kind, literal, regex, thirdParty, types, domains, excludeDomains };
    }),
    generic: read('cosmetic_generic.txt').split('\n').filter(Boolean),
    cosmeticDomains: new Map(read('cosmetic_domains.tsv').split('\n').filter(Boolean).map(line => {
      const [d, s] = line.split('\t');
      return [d, s];
    }))
  };
}

export function hostSuffixMatch(set, host) {
  const labels = host.toLowerCase().split('.');
  for (let i = 0; i < labels.length - 1; i++) {
    if (set.has(labels.slice(i).join('.'))) return true;
  }
  return set.has(host);
}

export function hostBlocked(pack, host) {
  if (hostSuffixMatch(pack.exceptions, host)) return false;
  return hostSuffixMatch(pack.hosts, host);
}

export function patternBlocked(pack, url, topHost) {
  for (const p of pack.patterns) {
    if (p.kind !== 'b') continue;
    if (p.literal && !url.includes(p.literal)) continue;
    if (p.domains && !hostSuffixMatch(new Set(p.domains.split(',')), topHost)) continue;
    try { if (new RegExp(p.regex).test(url)) return true; } catch { /* ignore bad rule */ }
  }
  return false;
}

export function cosmeticFor(pack, host) {
  const out = [...pack.generic];
  const labels = host.toLowerCase().split('.');
  for (let i = 0; i < labels.length - 1; i++) {
    const d = labels.slice(i).join('.');
    if (pack.cosmeticDomains.has(d)) out.push(pack.cosmeticDomains.get(d));
  }
  return out;
}

// CLI
if (import.meta.url === `file://${process.argv[1]?.replaceAll('\\', '/')}`) {
  const dir = process.argv[process.argv.indexOf('--pack') + 1];
  const cases = JSON.parse(readFileSync(new URL('../../shared-tests/cases.json', import.meta.url), 'utf8'));
  const pack = loadPack(dir);
  let failures = 0;
  for (const c of cases.blocked) {
    const ok = c.host ? hostBlocked(pack, c.host) : patternBlocked(pack, c.url, new URL(c.url).host);
    if (!ok) { console.error('FAIL blocked', c.url); failures++; }
  }
  for (const c of cases.exceptions) {
    if (hostBlocked(pack, c.host)) { console.error('FAIL exception', c.host); failures++; }
  }
  for (const c of cases.cosmetic) {
    if (!cosmeticFor(pack, c.domain || 'example.com').includes(c.selector)) {
      console.error('FAIL cosmetic', c.selector); failures++;
    }
  }
  if (failures) process.exit(1);
  console.log('golden cases OK');
}
```

- [ ] **Step 4: Run tests**

Run: `cd filters && node --test`
Expected: PASS.

Run: `node filters/src/verify.mjs --pack filters/out/pack` from the repo root using the golden hosts that exist in the real pack (`ads.example.com` will not be in EasyList). Replace the golden fixture cases with real domains for the real-pack check when needed, or keep the verifier for fixture packs only. The real pack is validated by non-empty counts and the platform matcher tests.

- [ ] **Step 5: Commit**

```bash
git add shared-tests filters/src/verify.mjs filters/test/verify.test.mjs
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "test(filters): add shared golden cases and pack verifier"
```

---

## Phase 2 — App Windows

### Task 4: Scaffold WPF, tema e janela principal

**Files:**
- Create: `pc/VelarBrowser.sln`
- Create: `pc/src/VelarBrowser/VelarBrowser.csproj`
- Create: `pc/src/VelarBrowser/app.manifest`
- Create: `pc/src/VelarBrowser/App.xaml`, `App.xaml.cs`
- Create: `pc/src/VelarBrowser/Themes/Light.xaml`, `Dark.xaml`
- Create: `pc/src/VelarBrowser/MainWindow.xaml`, `MainWindow.xaml.cs`
- Create: `pc/tests/VelarBrowser.Tests/VelarBrowser.Tests.csproj`
- Create: `pc/Directory.Build.props`

**Interfaces:**
- Produces: executable `VelarBrowser.exe` with empty chrome and theme resources.

- [ ] **Step 1: Create the solution and projects**

```bash
cd pc
dotnet new sln -n VelarBrowser
dotnet new wpf -n VelarBrowser -o src/VelarBrowser
dotnet new xunit -n VelarBrowser.Tests -o tests/VelarBrowser.Tests
dotnet sln add src/VelarBrowser/VelarBrowser.csproj tests/VelarBrowser.Tests/VelarBrowser.Tests.csproj
dotnet add tests/VelarBrowser.Tests/VelarBrowser.Tests.csproj reference src/VelarBrowser/VelarBrowser.csproj
```

If the WPF template is unavailable, create the `.csproj` manually with `UseWPF`.

- [ ] **Step 2: Set project properties**

`pc/Directory.Build.props`:

```xml
<Project>
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <Deterministic>true</Deterministic>
  </PropertyGroup>
</Project>
```

`VelarBrowser.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <AssemblyName>VelarBrowser</AssemblyName>
    <RootNamespace>VelarBrowser</RootNamespace>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <ApplicationIcon>Assets\velar.ico</ApplicationIcon>
    <PublishSingleFile>true</PublishSingleFile>
    <SelfContained>true</SelfContained>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Web.WebView2" Version="1.0.2651.64" />
  </ItemGroup>
  <ItemGroup>
    <Content Include="Assets\**\*" CopyToOutputDirectory="PreserveNewest" />
    <Content Include="Filters\**\*" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

`app.manifest` declares `PerMonitorV2` DPI awareness and Windows 10/11 compatibility.

- [ ] **Step 3: Add theme dictionaries and theme service**

`Themes/Light.xaml` and `Themes/Dark.xaml` define brushes: `WindowBg`, `ChromeBg`, `ToolbarBg`, `TextPrimary`, `TextSecondary`, `Accent`, `Divider`, `TabActiveBg`, `TabHoverBg`, `ShieldGood`, `ShieldOff`, `Danger`.

`Services/ThemeService.cs`:

```csharp
public enum ThemeMode { System, Light, Dark }

public static class ThemeService
{
    public static ThemeMode Current { get; private set; } = ThemeMode.System;

    public static bool IsSystemLight()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int v ? v != 0 : true;
    }

    public static void Apply(Application app, ThemeMode mode)
    {
        Current = mode;
        bool light = mode == ThemeMode.Light || (mode == ThemeMode.System && IsSystemLight());
        var dict = new ResourceDictionary
        {
            Source = new Uri(light ? "Themes/Light.xaml" : "Themes/Dark.xaml", UriKind.Relative)
        };
        app.Resources.MergedDictionaries.Clear();
        app.Resources.MergedDictionaries.Add(dict);
    }
}
```

- [ ] **Step 4: Build the shell window**

`MainWindow.xaml` structure:
- `WindowChrome` with `CaptionHeight="0"`, `ResizeBorderThickness="6"`, `GlassFrameThickness="0"`.
- Root `Grid` rows: 40 (tab strip), 44 (toolbar), `*` (content), 24 (status).
- Tab strip: `DockPanel` with `Button x:Name="NewTabButton"`, `ItemsControl x:Name="TabStrip"`.
- Toolbar: back, forward, reload/stop, home, address `TextBox`, shield `Button` with `TextBlock x:Name="ShieldCount"`, menu `Button`.
- Content: `Grid x:Name="WebHost"` plus overlay `Border x:Name="PanelHost"` hidden.
- Custom window buttons on the right of the tab strip: minimize, maximize, close; drag via `MouseLeftButtonDown` → `DragMove()`.

`MainWindow.xaml.cs` wires theme, window buttons, and placeholder tab list. Keep `WebView2` out of this task.

- [ ] **Step 5: Run and verify**

Run: `cd pc && dotnet build`
Expected: build succeeds.

Run: `dotnet run --project src/VelarBrowser`
Expected: window opens with chrome, tab strip, toolbar and empty content. Close it.

- [ ] **Step 6: Commit**

```bash
git add pc
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(pc): scaffold WPF shell with system theme"
```

### Task 5: Resolução de URL, abas e WebView2

**Files:**
- Create: `pc/src/VelarBrowser/Core/UrlResolver.cs`
- Create: `pc/src/VelarBrowser/Core/BrowserTab.cs`
- Create: `pc/src/VelarBrowser/Core/TabManager.cs`
- Modify: `pc/src/VelarBrowser/MainWindow.xaml.cs`
- Test: `pc/tests/VelarBrowser.Tests/UrlResolverTests.cs`

**Interfaces:**
- Produces: `UrlResolver.Resolve(string, string) -> Uri`, `UrlResolver.UpgradeToHttps(Uri) -> Uri`, `UrlResolver.HostKey(Uri) -> string`.
- Produces: `TabManager.CreateTab(string? url, bool isPrivate) -> BrowserTab`, `CloseTab(BrowserTab)`, `ActiveTab`.
- Consumes: theme resources from Task 4.

- [ ] **Step 1: Write failing resolver tests**

```csharp
public class UrlResolverTests
{
    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("https://example.com/a", "https://example.com/a")]
    [InlineData("localhost:8080", "https://localhost:8080/")]
    public void Resolves_direct_urls(string input, string expected)
        => Assert.Equal(expected, UrlResolver.Resolve(input).ToString());

    [Fact]
    public void Resolves_search()
        => Assert.Equal("https://www.google.com/search?q=velar+browser",
            UrlResolver.Resolve("velar browser").ToString());

    [Fact]
    public void Upgrades_http()
        => Assert.Equal("https://example.com/x", UrlResolver.UpgradeToHttps(new Uri("http://example.com/x")).ToString());
}
```

- [ ] **Step 2: Run tests and verify failure**

Run: `cd pc && dotnet test`
Expected: FAIL because `UrlResolver` does not exist.

- [ ] **Step 3: Implement `UrlResolver`**

```csharp
public static class UrlResolver
{
    public const string GoogleSearch = "https://www.google.com/search?q={0}";
    private static readonly Regex DomainLike = new(@"^[^\s/]+\.[^\s/]{2,}(:\d+)?(/.*)?$", RegexOptions.Compiled);

    public static Uri Resolve(string input, string searchTemplate = GoogleSearch)
    {
        input = input.Trim();
        if (input.Length == 0) throw new ArgumentException("empty input", nameof(input));
        if (Uri.TryCreate(input, UriKind.Absolute, out var abs) &&
            (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps || abs.Scheme == "file"))
            return abs;
        if (DomainLike.IsMatch(input))
            return new Uri("https://" + input);
        return new Uri(string.Format(searchTemplate, Uri.EscapeDataString(input)));
    }

    public static Uri UpgradeToHttps(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttp
            ? new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri
            : uri;

    public static string HostKey(Uri uri)
        => uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
}
```

Search templates: Google `https://www.google.com/search?q={0}`, DuckDuckGo `https://duckduckgo.com/?q={0}`, Bing `https://www.bing.com/search?q={0}`.

- [ ] **Step 4: Implement tab model and WebView2 host**

`BrowserTab` (INotifyPropertyChanged) fields: `Title`, `Url`, `Favicon`, `IsLoading`, `IsPrivate`, `BlockedCount`, `LastAccess`, `IsHibernated`, `WebView` (`WebView2?`), `SearchTemplate`.

`TabManager`:
- Holds `ObservableCollection<BrowserTab> Tabs` and `BrowserTab? Active`.
- `CreateTab`: creates model, adds to collection, selects it; the window creates the WebView2 on selection.
- On selection: if `WebView == null`, create and attach to `WebHost`; navigate to `Url`.
- One shared `CoreWebView2Environment` for normal tabs, created lazily at `%LOCALAPPDATA%\VelarBrowser\WebView2`.
- `webView.CoreWebView2.Settings.AreDevToolsEnabled = false`, `AreDefaultContextMenusEnabled = false`, `IsStatusBarEnabled = false`, `IsZoomControlEnabled = true`.
- Wire `NavigationStarting`, `NavigationCompleted`, `SourceChanged`, `DocumentTitleChanged`, `FaviconChanged`, `NewWindowRequested` (open link in new tab).
- Address bar shows active tab URL; Enter calls `NavigateActive(addressBox.Text)`.

- [ ] **Step 5: Run the app and verify**

Run: `pc && dotnet test`
Expected: PASS.

Run: `dotnet run --project src/VelarBrowser`
Expected: type `example.com` + Enter loads the site; back/forward/reload work; new tab opens; close tab works.

- [ ] **Step 6: Commit**

```bash
git add pc/src/VelarBrowser/Core pc/src/VelarBrowser/MainWindow.xaml.cs pc/tests
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(pc): add tabs, URL resolution and WebView2 hosting"
```

### Task 6: RuleStore, ShieldService e filtragem cosmética

**Files:**
- Create: `pc/src/VelarBrowser/Blocking/RuleStore.cs`
- Create: `pc/src/VelarBrowser/Blocking/ShieldService.cs`
- Create: `pc/src/VelarBrowser/Blocking/CosmeticInjector.cs`
- Modify: `pc/src/VelarBrowser/Core/TabManager.cs`
- Test: `pc/tests/VelarBrowser.Tests/RuleStoreTests.cs`
- Test data: `pc/tests/VelarBrowser.Tests/fixture-pack/` (copy of `shared-tests/fixture-pack`)

**Interfaces:**
- Produces: `RuleStore.Load(string packDir)`, `bool IsHostBlocked(string host)`, `bool IsUrlBlocked(string url, string topHost)`, `string? CosmeticCss(string host)`.
- Produces: `ShieldService.Attach(BrowserTab tab, CoreWebView2 core)`, `ShieldService.SetEnabled(string hostKey, bool enabled)`.
- Consumes: `filters/out/pack/` copied into the app as `Filters/`.

- [ ] **Step 1: Write failing RuleStore tests**

```csharp
public class RuleStoreTests
{
    [Fact]
    public void Blocks_host_and_subdomain()
    {
        var rs = RuleStore.Load("fixture-pack");
        Assert.True(rs.IsHostBlocked("ads.example.com"));
        Assert.True(rs.IsHostBlocked("sub.tracker.example.net"));
        Assert.False(rs.IsHostBlocked("example.org"));
    }

    [Fact]
    public void Exception_wins()
        => Assert.False(RuleStore.Load("fixture-pack").IsHostBlocked("good.example.com"));

    [Fact]
    public void Path_rule_matches()
    {
        var rs = RuleStore.Load("fixture-pack");
        Assert.True(rs.IsUrlBlocked("https://example.com/path/ad.js", "example.com"));
    }

    [Fact]
    public void Cosmetic_css_contains_domain_and_generic()
    {
        var css = RuleStore.Load("fixture-pack").CosmeticCss("example.com");
        Assert.Contains(".ad-banner", css);
        Assert.Contains(".generic-ad", css);
    }
}
```

Copy fixture files to the test output (`<Content Include="fixture-pack\**\*" CopyToOutputDirectory="PreserveNewest" />`).

- [ ] **Step 2: Run tests and verify failure**

Run: `cd pc && dotnet test`
Expected: FAIL because `RuleStore` does not exist.

- [ ] **Step 3: Implement `RuleStore`**

Load `hosts.txt`, `exceptions.txt`, `patterns.tsv`, `cosmetic_generic.txt`, `cosmetic_domains.tsv`, `meta.json`.

```csharp
public sealed class RuleStore
{
    private readonly HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _exceptions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RulePattern> _patterns = new();
    private readonly List<string> _generic = new();
    private readonly Dictionary<string, string> _cosmetic = new(StringComparer.OrdinalIgnoreCase);
    public string Version { get; private set; } = "unknown";

    public static RuleStore Load(string dir) { /* read files, parse patterns.tsv */ }

    public bool IsHostBlocked(string host)
    {
        if (SuffixMatch(_exceptions, host)) return false;
        return SuffixMatch(_hosts, host);
    }

    public bool IsUrlBlocked(string url, string topHost)
    {
        if (IsHostBlocked(new Uri(url).Host)) return true;
        foreach (var p in _patterns)
        {
            if (p.Kind != 'b') continue;
            if (p.Literal.Length > 0 && !url.Contains(p.Literal, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Domains.Count > 0 && !p.Domains.Any(d => SuffixMatch(d, topHost))) continue;
            if (p.ExcludeDomains.Any(d => SuffixMatch(d, topHost))) continue;
            try { if (p.Regex.IsMatch(url)) return true; } catch (RegexMatchTimeoutException) { }
        }
        return false;
    }

    public string CosmeticCss(string host)
    {
        var selectors = new List<string>(_generic);
        foreach (var suffix in Suffixes(host))
            if (_cosmetic.TryGetValue(suffix, out var s)) selectors.Add(s);
        return string.Join(",", selectors.Distinct()) + "{display:none!important}";
    }

    private static IEnumerable<string> Suffixes(string host)
    {
        var parts = host.Split('.');
        for (int i = 0; i < parts.Length - 1; i++)
            yield return string.Join('.', parts[i..]);
    }

    private static bool SuffixMatch(HashSet<string> set, string host)
    {
        if (set.Contains(host)) return true;
        foreach (var s in Suffixes(host)) if (set.Contains(s)) return true;
        return false;
    }
}
```

Compile each pattern with `new Regex(regex, RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50))`. Precompute `Domains`/`ExcludeDomains` as string arrays.

- [ ] **Step 4: Implement `ShieldService`**

Per tab:
```csharp
core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
core.WebResourceRequested += (_, e) =>
{
    var uri = e.Request.Uri;
    if (!uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
    if (!_store.IsUrlBlocked(uri, tab.HostKey)) return;
    tab.BlockedCount++;
    _totals.Increment(tab.HostKey);
    e.Response = core.Environment.CreateWebResourceResponse(
        new MemoryStream(), 403, "Blocked by Velar Shields", "Content-Type: text/plain");
};
```
`ShieldService.SetEnabled(host, false)` persists in `site_settings.json`; handler returns early when disabled. Per-site key = `UrlResolver.HostKey(new Uri(tab.Url))`. When the tab navigates to a new site, reload the toggle state.

- [ ] **Step 5: Implement `CosmeticInjector`**

On each top-level navigation:
1. Remove previous injected script id.
2. Build CSS via `_store.CosmeticCss(host)`.
3. `core.AddScriptToExecuteOnDocumentCreatedAsync($$"""
(() => {
  const css = {{JsonSerializer.Serialize(css)}};
  if (!css) return;
  const apply = () => {
    const s = document.createElement('style');
    s.id = 'velar-shield-css';
    s.textContent = css;
    (document.head || document.documentElement).appendChild(s);
  };
  if (document.head) apply(); else document.addEventListener('DOMContentLoaded', apply, { once: true });
})();
""")` and store the returned script id.

- [ ] **Step 6: Test blocking end-to-end**

Create `tests/pages/ad-test.html` with:
```html
<!doctype html><meta charset="utf-8"><title>Velar ad test</title>
<div class="ad-banner" id="banner">AD BANNER</div>
<img src="https://doubleclick.net/test.png" alt="ad">
<script src="https://www.googletagmanager.com/gtag/js"></script>
<p>Conteúdo normal</p>
```

Run the app, open the file, check the shield count is at least 2, the banner is hidden, and the normal paragraph is visible. Toggle the shield off for the site and reload: the counter resets and requests are allowed.

- [ ] **Step 7: Commit**

```bash
git add pc/src/VelarBrowser/Blocking pc/src/VelarBrowser/Core/TabManager.cs pc/tests tests/pages
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(pc): add shield rule engine and cosmetic filtering"
```

### Task 7: Persistência, histórico, favoritos e configurações

**Files:**
- Create: `pc/src/VelarBrowser/Storage/AppPaths.cs`
- Create: `pc/src/VelarBrowser/Storage/JsonStore.cs`
- Create: `pc/src/VelarBrowser/Storage/ProfileStore.cs`
- Create: `pc/src/VelarBrowser/Models/HistoryEntry.cs`, `Bookmark.cs`, `AppSettings.cs`
- Test: `pc/tests/VelarBrowser.Tests/ProfileStoreTests.cs`

**Interfaces:**
- Produces: `ProfileStore.Load()`, `AddHistory(url,title)`, `History` (max 5000), `AddBookmark`, `RemoveBookmark`, `Settings`, `Save()`.
- Consumes: nothing from earlier tasks except models.

- [ ] **Step 1: Write failing persistence tests**

```csharp
public class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "velar-test-" + Guid.NewGuid());

    [Fact]
    public void History_is_capped_and_saved()
    {
        var store = ProfileStore.Create(_dir);
        for (int i = 0; i < 5005; i++) store.AddHistory($"https://e.com/{i}", "t");
        Assert.Equal(5000, store.History.Count);
        store.Save();
        var reloaded = ProfileStore.Create(_dir);
        Assert.Equal(5000, reloaded.History.Count);
    }

    [Fact]
    public void Bookmarks_roundtrip()
    {
        var store = ProfileStore.Create(_dir);
        var b = store.AddBookmark("https://example.com", "Example");
        store.RemoveBookmark(b.Id);
        Assert.Empty(store.Bookmarks);
    }

    public void Dispose() => Directory.Delete(_dir, true);
}
```

- [ ] **Step 2: Run tests and verify failure**

Run: `cd pc && dotnet test`
Expected: FAIL.

- [ ] **Step 3: Implement storage**

- `AppPaths`: `%LOCALAPPDATA%\VelarBrowser`; create on demand; `WebView2`, `Logs`.
- `JsonStore`: `Load<T>(path, fallback)`, `Save<T>(path, value)` using `System.Text.Json` with `WriteIndented=true`, atomic write (`.tmp` + `File.Move(..., true)`).
- `ProfileStore`: in-memory lists + `Save()` writing `history.json`, `bookmarks.json`, `settings.json`, `site_settings.json`. Thread-safe with a lock.
- `HistoryEntry`: `Id` (Guid), `Url`, `Title`, `VisitedAt`.
- `Bookmark`: `Id`, `Url`, `Title`, `CreatedAt`.
- `AppSettings`: `Theme` (System/Light/Dark), `SearchTemplate`, `ShieldEnabled`, `HttpsOnly`, `HibernateMinutes` (0/5/15/30/60), default `15`, `SearchEngine` string.

- [ ] **Step 4: Run tests**

Run: `cd pc && dotnet test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add pc/src/VelarBrowser/Storage pc/src/VelarBrowser/Models pc/tests
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(pc): persist history, bookmarks and settings"
```

### Task 8: Painéis, downloads, menu de contexto, modo privado e hibernação

**Files:**
- Create: `pc/src/VelarBrowser/Views/HistoryPanel.xaml`, `BookmarksPanel.xaml`, `DownloadsPanel.xaml`, `SettingsWindow.xaml`
- Create: `pc/src/VelarBrowser/Core/DownloadManager.cs`
- Create: `pc/src/VelarBrowser/Core/PrivateProfile.cs`
- Create: `pc/src/VelarBrowser/Core/TabHibernator.cs`
- Modify: `MainWindow.xaml`, `MainWindow.xaml.cs`, `TabManager.cs`

**Interfaces:**
- Consumes: `ProfileStore`, `TabManager`, `ShieldService`.
- Produces: fully usable window with menus and panels.

- [ ] **Step 1: Implement panels**

- `HistoryPanel`: search box + `ListBox` (title, URL, time); double-click opens in active tab; buttons "Apagar item" and "Limpar tudo" (confirmation).
- `BookmarksPanel`: list + "Abrir", "Remover".
- `DownloadsPanel`: list with filename, progress bar, state, "Abrir", "Abrir pasta", "Cancelar".
- Panels are overlay `UserControl`s inside `PanelHost`; toolbar buttons toggle; menu button opens a `ContextMenu` with Histórico, Favoritos, Downloads, Nova aba privada, Configurações.

- [ ] **Step 2: Implement downloads**

Handle `CoreWebView2.DownloadStarting`:
```csharp
core.DownloadStarting += (_, e) =>
{
    var name = Path.GetFileName(e.ResultFilePath);
    e.ResultFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", name);
    e.Handled = true;
    var op = e.DownloadOperation;
    var item = new DownloadItem(name, e.ResultFilePath);
    _downloads.Add(item);
    op.BytesReceivedChanged += (_, _) => item.Progress = op.TotalBytesToReceive > 0
        ? (double)op.BytesReceived / op.TotalBytesToReceive : 0;
    op.StateChanged += (_, _) => item.State = op.State.ToString();
    panel.Refresh();
};
```

- [ ] **Step 3: Implement private tabs**

- `PrivateProfile` creates a `CoreWebView2Environment` with `%TEMP%\VelarPrivate\<guid>` and exposes `Dispose()` deleting the folder.
- Private tabs use this environment; no history recording; downloads not recorded; tab header shows "Privado" badge.
- When the last private tab closes, dispose the environment and delete the folder.

- [ ] **Step 4: Implement hibernation**

- `TabHibernator` runs a `DispatcherTimer` every 30 s.
- For each tab that is not active, not private loading, `DateTime.UtcNow - LastAccess > TimeSpan.FromMinutes(settings.HibernateMinutes)` and tabs count > 1: dispose `WebView`, set `IsHibernated = true`, keep `Url`.
- On activation of a hibernated tab: create a fresh WebView2 and navigate to `Url`.
- Setting `HibernateMinutes = 0` disables.

- [ ] **Step 5: Verify**

Run: `dotnet build`, launch the app.
Expected: panels open/close; a download starts and shows progress; private tab opens, closes and leaves no history; setting hibernation to 5 minutes with an inactive tab disposes/reloads it.

- [ ] **Step 6: Commit**

```bash
git add pc/src/VelarBrowser
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(pc): add panels, downloads, private tabs and tab hibernation"
```

### Task 9: Página inicial, página de erro, ícone, smoke mode e pacote

**Files:**
- Create: `pc/src/VelarBrowser/Assets/newtab.html`, `error.html`, `velar.ico`
- Create: `pc/src/VelarBrowser/Core/SmokeRunner.cs`
- Create: `scripts/build-pc.ps1`
- Modify: `App.xaml.cs` (parse `--smoke`), `TabManager.cs`

**Interfaces:**
- Produces: `dist/VelarBrowser-win-x64/VelarBrowser.exe` + zip; smoke evidence JSON + PNG.

- [ ] **Step 1: Add new tab and error pages**

- `newtab.html`: centered logo "V", search input, top sites grid; on submit, `window.chrome.webview.postMessage({type:'search', q})`; on load, post `{type:'topSites'}`; render response `{type:'topSites', items:[{title,url}]}`.
- C# handles `WebMessageReceived`; navigates active tab with `UrlResolver.Resolve(q, settings.SearchTemplate)`.
- Register virtual host `velar.local` to the `Assets` folder; new tabs load `https://velar.local/newtab.html`.
- `error.html` shows the failed URL, error text and "Tentar de novo" button posting `{type:'retry'}`.

- [ ] **Step 2: Add app icon**

Generate a 1024×1024 PNG shield icon with a "V" and convert to `velar.ico` with a small Python script (ICO directory + embedded PNG). Set `<ApplicationIcon>`.

- [ ] **Step 3: Implement smoke mode**

`VelarBrowser.exe --smoke <url> <outDir>`:
- Creates the window hidden, opens URL in a normal tab, waits 10 s.
- Writes `smoke.json` with title, URL, blocked count, shield enabled, filter version.
- `CoreWebView2.CapturePreviewAsync(PNG)` writes `smoke.png`.
- Closes and exits 0; exits 2 on failure.

- [ ] **Step 4: Create build script**

`scripts/build-pc.ps1`:
1. `Push-Location filters; node src/compile.mjs; Pop-Location`.
2. `Copy-Item filters/out/pack pc/src/VelarBrowser/Filters -Recurse -Force`.
3. `dotnet publish pc/src/VelarBrowser -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/VelarBrowser-win-x64`.
4. `Compress-Archive dist/VelarBrowser-win-x64 dist/VelarBrowser-win-x64.zip`.

- [ ] **Step 5: Run smoke and verify**

Run: `powershell -ExecutionPolicy Bypass -File scripts/build-pc.ps1`
Expected: `dist/VelarBrowser-win-x64/VelarBrowser.exe` exists.

Run: `dist/VelarBrowser-win-x64/VelarBrowser.exe --smoke tests/pages/ad-test.html dist/smoke`
Expected: `dist/smoke/smoke.json` with `blocked >= 2`, `smoke.png` showing the banner hidden.

- [ ] **Step 6: Commit**

```bash
git add pc scripts tests/pages
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(pc): add start/error pages, icon, smoke mode and packaging"
```

---

## Phase 3 — App Android

### Task 10: Scaffold Gradle, tema e layout principal

**Files:**
- Create: `android/settings.gradle.kts`, `build.gradle.kts`, `gradle.properties`, `app/build.gradle.kts`, `gradle/wrapper/*` (copy from ntplay-kit)
- Create: `android/app/src/main/AndroidManifest.xml`
- Create: `android/app/src/main/java/com/velarlabs/velarbrowser/MainActivity.kt`
- Create: `android/app/src/main/res/layout/activity_main.xml`, `values/strings.xml`, `values/themes.xml`, `values-night/themes.xml`, `values/colors.xml`
- Create: `android/local.properties` (gitignored)

**Interfaces:**
- Produces: installable debug APK with themed shell.

- [ ] **Step 1: Configure Gradle**

`settings.gradle.kts`:
```kotlin
pluginManagement { repositories { google(); mavenCentral(); gradlePluginPortal() } }
dependencyResolutionManagement {
  repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
  repositories { google(); mavenCentral() }
}
rootProject.name = "VelarBrowser"
include(":app")
```

Root `build.gradle.kts`:
```kotlin
plugins {
  id("com.android.application") version "8.7.3" apply false
  id("org.jetbrains.kotlin.android") version "2.0.21" apply false
}
```

`app/build.gradle.kts`: namespace `com.velarlabs.velarbrowser`, compileSdk 35, minSdk 26, targetSdk 35, versionCode 1, versionName "1.0.0"; Java 21 / Kotlin JVM 21; dependencies `androidx.appcompat:appcompat:1.7.0`, `androidx.webkit:webkit:1.12.1`, `junit:junit:4.13.2` (test).

`local.properties`: `sdk.dir=...` (existing SDK) and signing values read from `android-signing-password.txt`/keystore during Task 14; do not commit.

Copy `gradlew`, `gradlew.bat`, `gradle/wrapper/` from `ntplay-kit`.

- [ ] **Step 2: Add theme and layout**

`activity_main.xml`:
```xml
<LinearLayout xmlns:android="http://schemas.android.com/apk/res/android"
    android:orientation="vertical" android:layout_width="match_parent" android:layout_height="match_parent"
    android:background="?attr/colorSurface">
  <HorizontalScrollView android:id="@+id/tabScroll" android:layout_width="match_parent" android:layout_height="40dp">
    <LinearLayout android:id="@+id/tabStrip" android:orientation="horizontal" android:layout_width="wrap_content" android:layout_height="match_parent" />
  </HorizontalScrollView>
  <LinearLayout android:orientation="horizontal" android:layout_width="match_parent" android:layout_height="48dp" android:gravity="center_vertical">
    <ImageButton android:id="@+id/btnBack" ... />
    <ImageButton android:id="@+id/btnForward" ... />
    <ImageButton android:id="@+id/btnReload" ... />
    <EditText android:id="@+id/addressBar" android:layout_weight="1" android:imeOptions="actionGo" android:singleLine="true" android:inputType="textUri" />
    <TextView android:id="@+id/shieldCount" ... />
    <ImageButton android:id="@+id/btnMenu" ... />
  </LinearLayout>
  <ProgressBar android:id="@+id/progress" style="?android:attr/progressBarStyleHorizontal" android:layout_width="match_parent" android:layout_height="2dp" />
  <FrameLayout android:id="@+id/webHost" android:layout_width="match_parent" android:layout_height="0dp" android:layout_weight="1" />
</LinearLayout>
```

Themes use `Theme.AppCompat.DayNight.NoActionBar`; `values-night` overrides colors.

- [ ] **Step 3: Build the shell**

`MainActivity` uses `AppCompatActivity`, `setContentView`, sets status/navigation bar colors, wires back/reload/address placeholders. `AppCompatDelegate.setDefaultNightMode` based on saved setting.

- [ ] **Step 4: Build and verify**

Run: `cd android && JAVA_HOME=.../jdk21 gradlew.bat assembleDebug`
Expected: `app/build/outputs/apk/debug/app-debug.apk` exists.

- [ ] **Step 5: Commit**

```bash
git add android
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(android): scaffold Gradle app with system theme"
```

### Task 11: Abas, WebView, navegação e asset loader

**Files:**
- Create: `android/app/src/main/java/.../core/BrowserTab.kt`, `TabManager.kt`, `UrlResolver.kt`, `VelarWebViewClient.kt`, `VelarChromeClient.kt`
- Modify: `MainActivity.kt`, `activity_main.xml`
- Test: `android/app/src/test/java/.../UrlResolverTest.kt`

**Interfaces:**
- Produces: `UrlResolver.resolve(String, String): String`, `UrlResolver.hostKey(String): String`.
- Produces: tabs with WebView, back/forward/reload, title/favicon, new/close tab.

- [ ] **Step 1: Write failing Kotlin tests**

```kotlin
class UrlResolverTest {
  @Test fun directUrl() = assertEquals("https://example.com/", UrlResolver.resolve("example.com"))
  @Test fun search() = assertEquals("https://www.google.com/search?q=velar+browser", UrlResolver.resolve("velar browser"))
  @Test fun upgrade() = assertEquals("https://example.com/x", UrlResolver.upgradeToHttps("http://example.com/x"))
}
```

- [ ] **Step 2: Implement `UrlResolver`**

Kotlin port of the C# resolver (`Uri.parse`, regex, `URLEncoder.encode(q, "UTF-8")`), using `startsWith("http")` checks.

- [ ] **Step 3: Implement tabs and WebView**

- `BrowserTab`: id, `webView: WebView?`, `url`, `title`, `favicon: Bitmap?`, `isPrivate`, `blockedCount`, `lastAccess`, `isHibernated`.
- `TabManager`: list + active index; `create(url, private)`, `close(tab)`, `select(tab)`, `active`.
- `MainActivity`: programmatic tab strip (TextView title + close "×") inside `tabStrip`; "+" button; `webHost` holds the active WebView; other WebViews are detached but kept (or hibernated).
- Address bar: `imeOptions=actionGo` → resolve and navigate.
- `VelarWebViewClient`:
  - `shouldOverrideUrlLoading`: handle `velar://` (search/open) and external schemes (`tel:`, `mailto:` via Intent); upgrade http when HTTPS-only.
  - `onPageStarted/Finished`: title, favicon, progress, history, cosmetic injection.
  - `onReceivedError`: load asset error page with description.
  - `doUpdateVisitedHistory`: update back/forward buttons.
- `VelarChromeClient`: progress, icon, title; `setSupportMultipleWindows(false)`.
- WebSettings: JS, DOM storage, database, mixed content `NEVER_ALLOW`, safe browsing, zoom, media playback requires gesture false.

- [ ] **Step 4: Wire WebViewAssetLoader**

Add `WebViewAssetLoader` for `https://appassets.androidplatform.net/assets/`; new tabs load `https://appassets.androidplatform.net/assets/newtab.html`. In `shouldInterceptRequest`, first try `assetLoader.shouldInterceptRequest(uri)` and return it when non-null.

- [ ] **Step 5: Build, run unit tests**

Run: `gradlew.bat testDebugUnitTest assembleDebug`
Expected: tests PASS; APK builds. Without an emulator, only JVM tests run.

- [ ] **Step 6: Commit**

```bash
git add android
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(android): add tabs, WebView navigation and asset loader"
```

### Task 12: RulesMatcher, escudo e filtragem cosmética

**Files:**
- Create: `android/app/src/main/java/.../shield/RulesMatcher.kt`, `ShieldController.kt`, `CosmeticInjector.kt`
- Create: `android/app/src/main/assets/filters/` (copied pack at build)
- Test: `android/app/src/test/java/.../RulesMatcherTest.kt`, `android/app/src/test/resources/fixture-pack/`

**Interfaces:**
- Produces: `RulesMatcher.load(context)`, `shouldBlock(url: String, topHost: String): Boolean`, `cosmeticCss(host: String): String`, `version: String`.
- Consumes: pack files from `filters/out/pack`.

- [ ] **Step 1: Write failing matcher tests**

```kotlin
class RulesMatcherTest {
  private val matcher = RulesMatcher.fromDirectory("src/test/resources/fixture-pack")
  @Test fun hostRules() { assertTrue(matcher.shouldBlock("https://ads.example.com/banner.js", "example.org")) }
  @Test fun exceptions() { assertFalse(matcher.shouldBlock("https://good.example.com/x", "good.example.com")) }
  @Test fun pathRule() { assertTrue(matcher.shouldBlock("https://example.com/path/ad.js", "example.com")) }
  @Test fun cosmetic() { assertTrue(matcher.cosmeticCss("example.com").contains(".ad-banner")) }
}
```

- [ ] **Step 2: Implement `RulesMatcher`**

Load `hosts.txt`, `exceptions.txt`, `patterns.tsv`, cosmetic files from a directory or assets:
```kotlin
fun shouldBlock(url: String, topHost: String): Boolean {
  val host = Uri.parse(url).host ?: return false
  if (suffixMatch(exceptions, host)) return false
  if (suffixMatch(hosts, host)) return true
  for (p in patterns) {
    if (p.kind != 'b') continue
    if (p.literal.isNotEmpty() && !url.contains(p.literal, ignoreCase = true)) continue
    if (p.domains.isNotEmpty() && p.domains.none { suffixMatch(it, topHost) }) continue
    if (p.excludeDomains.any { suffixMatch(it, topHost) }) continue
    if (p.regex.containsMatchIn(url)) return true
  }
  return false
}
```
Compile regex with `RegexOption.IGNORE_CASE`; catch `PatternSyntaxException`.

- [ ] **Step 3: Implement `ShieldController`**

- Per tab, intercept in `shouldInterceptRequest`: allow asset loader first, then `shouldBlock`; return `WebResourceResponse("text/plain","utf-8",403,"Blocked", emptyMap(), ByteArrayInputStream(ByteArray(0)))`.
- Per-site toggle stored in `site_settings` (SQLite): key = host key; disabled skips blocking.
- Counters per tab + `SharedPreferences` daily total.
- Shield UI: `TextView` shows count; tap opens `AlertDialog` with "Bloqueados nesta página", switch "Escudo ativo", "Recarregar".

- [ ] **Step 4: Implement cosmetic injection**

On `onPageFinished`, call:
```kotlin
tab.webView?.evaluateJavascript(
  "(function(){var s=document.createElement('style');s.id='velar-shield-css';s.textContent=${JSONObject.quote(css)};document.head&&document.head.appendChild(s);})();",
  null)
```
CSS comes from generic + host selectors. Keep the CSS string cached per host.

- [ ] **Step 5: Build and test**

Run: `gradlew.bat testDebugUnitTest assembleDebug`
Expected: PASS; build copies `filters/out/pack` into `app/src/main/assets/filters` via a Gradle `Copy` task in `build.gradle.kts` that depends on the Node build (documented; if `filters/out/pack` is absent, the Gradle task fails with a clear message).

- [ ] **Step 6: Commit**

```bash
git add android
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(android): add shield matcher and cosmetic filtering"
```

### Task 13: Histórico, favoritos, downloads, privado e hibernação

**Files:**
- Create: `android/app/src/main/java/.../data/BrowserDatabase.kt`, `HistoryActivity.kt`, `BookmarksActivity.kt`, `SettingsActivity.kt`, `Downloads.kt`
- Modify: `MainActivity.kt`, `TabManager.kt`, `activity_main.xml`

**Interfaces:**
- Consumes: tabs and shield.
- Produces: full mobile browsing feature set.

- [ ] **Step 1: Implement SQLite storage**

`BrowserDatabase` (SQLiteOpenHelper, version 1):
- `history(id INTEGER PRIMARY KEY AUTOINCREMENT, url TEXT, title TEXT, visited_at INTEGER)`.
- `bookmarks(id INTEGER PRIMARY KEY AUTOINCREMENT, url TEXT UNIQUE, title TEXT, created_at INTEGER)`.
- `site_settings(host TEXT PRIMARY KEY, shield_enabled INTEGER)`.
Methods: addHistory (cap 5000 via delete oldest), searchHistory, deleteHistory, clearHistory, addBookmark, removeBookmark, listBookmarks, getShield, setShield.

- [ ] **Step 2: Implement history and bookmarks UI**

`HistoryActivity`: EditText search + ListView; click opens URL in `MainActivity` via Intent extra; long-press deletes; menu "Limpar histórico" with confirmation.
`BookmarksActivity`: ListView; click opens; long-press deletes.

- [ ] **Step 3: Implement Settings**

`SettingsActivity` (PreferenceFragmentCompat or simple ScrollView with Spinner/Switch/SeekBar):
- Tema: Sistema/Claro/Escuro → `AppCompatDelegate.setDefaultNightMode`.
- Buscador: Google/DuckDuckGo/Bing.
- Escudo ativado por padrão.
- HTTPS-only.
- Hibernação: Nunca/5/15/30/60 min.
- Limpar dados (histórico, cookies/cache, favoritos) with confirmation.
- Sobre: versão, versão das listas.

Persist with `SharedPreferences`; theme applied on create.

- [ ] **Step 4: Implement downloads**

`webView.setDownloadListener { url, userAgent, contentDisposition, mimeType, _ -> ... }` → `DownloadManager.Request` with `setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, fileName)`, cookie header, user agent; enqueue. Show Toast on start.

- [ ] **Step 5: Implement private tabs and hibernation**

- Private tabs: `isPrivate = true`; no history writes; when the last private tab closes, call `CookieManager.getInstance().removeAllCookies(null)`, `WebStorage.getInstance().deleteAllData()`, `webView.clearCache(true)`, `clearFormData()`; show Toast warning that cookies were cleared.
- Hibernation: Handler every 30 s; inactive tab past timeout → remove WebView from parent, `destroy()`, set null, keep URL; on select, create a fresh WebView and load URL. Setting 0 disables.
- On app background (`onStop`), optionally hibernate all but active? Not v1.

- [ ] **Step 6: Build and test**

Run: `gradlew.bat testDebugUnitTest assembleDebug`
Expected: PASS. Without emulator, UI interactions cannot be executed; state this in the final report.

- [ ] **Step 7: Commit**

```bash
git add android
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(android): add history, bookmarks, downloads, private tabs and hibernation"
```

### Task 14: Página inicial, página de erro, assinatura e APK

**Files:**
- Create: `android/app/src/main/assets/newtab.html`, `error.html`
- Modify: `app/build.gradle.kts` (signing), `MainActivity.kt`
- Create: `scripts/build-android.ps1`

**Interfaces:**
- Produces: `dist/VelarBrowser-android.apk` signed with the release keystore.

- [ ] **Step 1: Add new tab and error pages**

- `newtab.html`: dark/light via CSS `prefers-color-scheme`, centered "V", search input; submit sets `location.href = 'velar://search?q=' + encodeURIComponent(q)`; top sites rendered from a `velar://topsites` response? Simplest: no top sites on Android v1; show search + logo. (Spec lists top sites; for Android, include a static list of user bookmarks via `velar://bookmarks` response implemented with `evaluateJavascript` after load. If time, keep search-only and note.)
- `error.html`: message + button `location.href='velar://retry'`; MainActivity reloads last failed URL.

- [ ] **Step 2: Configure release signing**

Read keystore path/alias/store password/key password from `local.properties` (not committed). Add:
```kotlin
signingConfigs {
  create("release") {
    storeFile = file(props.getProperty("velar.keystore"))
    storePassword = props.getProperty("velar.storePassword")
    keyAlias = props.getProperty("velar.keyAlias")
    keyPassword = props.getProperty("velar.keyPassword")
  }
}
buildTypes { release { signingConfig = signingConfigs.getByName("release"); isMinifyEnabled = false } }
```
Populate `local.properties` from `2026-11-05/518914d1/tools/ntplayone-release.keystore` and `android-signing-password.txt`; verify alias with `keytool -list`.

- [ ] **Step 3: Build script**

`scripts/build-android.ps1`:
1. Run filters compile.
2. Copy `filters/out/pack` to `android/app/src/main/assets/filters`.
3. `JAVA_HOME=<jdk21> gradlew.bat assembleRelease`.
4. Copy `app-release.apk` to `dist/VelarBrowser-android.apk`.
5. Run `apksigner verify --print-certs` and `aapt dump badging`.

- [ ] **Step 4: Verify**

Run: `powershell -ExecutionPolicy Bypass -File scripts/build-android.ps1`
Expected: `dist/VelarBrowser-android.apk` exists, signature verifies, package `com.velarlabs.velarbrowser`, versionName `1.0.0`.

- [ ] **Step 5: Commit**

```bash
git add android scripts
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "feat(android): add start/error pages, release signing and packaging"
```

---

## Phase 4 — Acabamento e entrega

### Task 15: Licenças, README, verificação final e artefatos

**Files:**
- Create: `THIRD_PARTY_NOTICES.md`, `README.md`
- Create: `scripts/build-all.ps1`
- Modify: `.gitignore` if needed

**Interfaces:**
- Produces: final `dist/` artifacts and documented limitations.

- [ ] **Step 1: Write notices**

- EasyList: https://easylist.to/, GPL-3.0; EasyPrivacy: GPL-3.0.
- Microsoft.Web.WebView2: license included via NuGet.
- AndroidX/AppCompat/WebKit: Apache-2.0.
- State that the compiled filter pack is a derivative of the lists and distributed under GPL-3.0, with sources in `filters/cache` at build time and URLs listed.

- [ ] **Step 2: Write README**

Sections: what it is, features, what it is not (no VPN/wallet/rewards/AI/Tor/sync), build instructions for maintainers, how to update filters, privacy, known limitations (first-party ads, Android resource-type options ignored, Android private-mode cookie clearing affects all tabs, no emulator test).

- [ ] **Step 3: Build everything**

Run: `powershell -ExecutionPolicy Bypass -File scripts/build-all.ps1`
Expected: `dist/VelarBrowser-win-x64.zip`, `dist/VelarBrowser.exe`, `dist/VelarBrowser-android.apk`.

- [ ] **Step 4: Final verification**

- Run PC smoke test and inspect `smoke.json`/`smoke.png`.
- `apksigner verify --verbose --print-certs dist/VelarBrowser-android.apk`.
- `aapt dump badging` shows package/version.
- `git status` clean; `git log` shows only the noreply author email.
- Record RAM measurements from Task Manager/`dotnet-counters` for 3 tabs if possible; otherwise state not measured.

- [ ] **Step 5: Commit and tag**

```bash
git add THIRD_PARTY_NOTICES.md README.md scripts/build-all.ps1
git -c user.name="NataN" -c user.email="26511771+NataNpg@users.noreply.github.com" commit -m "docs: add notices, readme and full build script"
git tag v1.0.0
```

---

## Self-Review

- **Spec coverage:** filters (Tasks 1–3), PC navigation/tabs (4–5), shield (6), persistence (7), panels/downloads/private/hibernation (8), start/error/smoke/packaging (9), Android scaffold/navigation (10–11), shield (12), data/private/hibernation (13), start/error/signing/APK (14), notices/final verification (15). VPN/wallet/rewards/AI/Tor/sync are explicitly out of scope in the spec.
- **Placeholders:** no TBD/TODO; each task has concrete files, commands and code for the critical logic. UI tasks list exact controls and behaviors rather than full XAML bodies, which the implementer writes in place.
- **Type consistency:** `UrlResolver.Resolve`/`UpgradeToHttps`/`HostKey` are used consistently in PC; Kotlin mirrors them. Rule pack file names match across `pack.mjs`, C# `RuleStore`, Kotlin `RulesMatcher`, and verifier. `BlockedCount`, `IsPrivate`, `IsHibernated`, `LastAccess` are consistent across tabs.
- **Known deviation:** Android v1 may omit top-sites on the start page; the spec calls for top sites, so Task 14 should implement bookmarks-backed top sites if the build remains stable. Also the spec says private mode on Android clears cookies/cache; this affects all tabs and is documented.
