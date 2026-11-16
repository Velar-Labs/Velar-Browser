import { readFileSync } from 'node:fs';
import { join } from 'node:path';

export function loadPack(dir) {
  const read = (f) => readFileSync(join(dir, f), 'utf8');
  const byDomain = new Map();
  for (const line of read('cosmetic_domains.tsv').split('\n').filter(Boolean)) {
    const tab = line.indexOf('\t');
    if (tab === -1) continue;
    const domain = line.slice(0, tab);
    const selector = line.slice(tab + 1);
    if (!byDomain.has(domain)) byDomain.set(domain, []);
    byDomain.get(domain).push(selector);
  }
  return {
    hosts: new Set(read('hosts.txt').split('\n').filter(Boolean)),
    exceptions: new Set(read('exceptions.txt').split('\n').filter(Boolean)),
    patterns: read('patterns.tsv').split('\n').filter(Boolean).map(line => {
      const [kind, literal, regex, thirdParty, types, domains, excludeDomains] = line.split('\t');
      return { kind, literal, regex, thirdParty, types, domains, excludeDomains };
    }),
    generic: read('cosmetic_generic.txt').split('\n').filter(Boolean),
    cosmeticDomains: byDomain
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
    if (pack.cosmeticDomains.has(d)) out.push(...pack.cosmeticDomains.get(d));
  }
  return out;
}

if (process.argv[1] && process.argv[1].replaceAll('\\', '/').endsWith('/verify.mjs')) {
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
