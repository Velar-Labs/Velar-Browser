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
  const hostAnchor = work.startsWith('||');
  const anchoredStart = work.startsWith('|') && !hostAnchor;
  const anchoredEnd = work.endsWith('|') && !work.endsWith('||');
  if (hostAnchor) work = work.slice(2);
  else if (anchoredStart) work = work.slice(1);
  if (anchoredEnd) work = work.slice(0, -1);

  const placeholderStar = '\u0000';
  const placeholderSep = '\u0001';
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
