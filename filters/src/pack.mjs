import { compileNetworkRule, compileCosmeticRule } from './parse.mjs';

// Safety bound only: EasyList + EasyPrivacy currently carry ~13.7k generic
// element-hiding selectors and the commonly matched ad placeholders (such as
// .banner-ad-skeleton-box) only appear past 8.6k, so the old 8000 cap dropped
// them and left empty ad skeletons visible on sites like globo.com.
const GENERIC_CAP = 14000;

export function buildPack(lines, sources) {
  const hosts = new Set();
  const patterns = [];
  const exceptionHosts = new Set();
  const exceptionPatterns = [];
  const genericSet = new Set();
  const cosmeticByDomain = new Map();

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

  const esc = (s) => String(s).replaceAll('\t', ' ').replaceAll('\n', ' ');
  const patternLine = (p, kind) => [
    kind, p.literal, p.regex, p.thirdParty === true ? '1' : p.thirdParty === false ? '0' : '',
    (p.types || []).join(','), (p.domains || []).join(','), (p.excludeDomains || []).join(',')
  ].map(esc).join('\t');

  const patternLines = [
    ...patterns.map(p => patternLine(p, 'b')),
    ...exceptionPatterns.map(p => patternLine(p, 'e'))
  ];
  const cosmeticLines = Object.entries(byDomain).flatMap(([d, sels]) => sels.map(s => `${d}\t${esc(s)}`));

  const files = {
    'hosts.txt': hostList.join('\n') + '\n',
    'exceptions.txt': exceptionHostList.join('\n') + '\n',
    'patterns.tsv': patternLines.join('\n') + (patternLines.length ? '\n' : ''),
    'cosmetic_generic.txt': generic.join('\n') + '\n',
    'cosmetic_domains.tsv': cosmeticLines.join('\n') + (cosmeticLines.length ? '\n' : ''),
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
