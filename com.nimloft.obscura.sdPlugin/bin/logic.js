'use strict';
// Pure functions used by plugin.js, kept apart so they can be tested (StreamDeck/tests).

// The names a profile can have, as in the engine (ProfilePattern in src/Engine/Route.cs). Single spaces between words.
const PROFILE_NAME = /^(?=.{1,32}$)[a-z0-9_-]+( [a-z0-9_-]+)*$/i;

// Region presets for the settings panel and the "countries" setting.
const REGIONS = {
  EU: 'AT,BE,BG,HR,CY,CZ,DK,EE,FI,FR,DE,GR,HU,IE,IT,LV,LT,LU,MT,NL,PL,PT,RO,SK,SI,ES,SE',
  NORDICS: 'DK,FI,NO,SE,IS',
  'NORTH-AMERICA': 'US,CA,MX',
  'ASIA-PACIFIC': 'AU,NZ,JP,SG,HK,KR,MY,ID,PH,TH',
};

// "de, nl" or "EU" -> "DE,NL" ; anything that is not two-letter codes or a region -> null.
function normalizeCountries(input) {
  const t = String(input || '').trim().toUpperCase();
  if (!t) return '';
  if (REGIONS[t.replace(/\s+/g, '-')]) return REGIONS[t.replace(/\s+/g, '-')];
  const parts = t.split(/[\s,;]+/).filter(Boolean).map((c) => (c === 'UK' ? 'GB' : c));
  if (!parts.every((c) => /^[A-Z]{2}$/.test(c))) return null;
  return [...new Set(parts)].join(',');
}

// "datacamp; m247" -> "DataPacket,m247". Null when it cannot be a list of hosting companies. The helper knows the names.
function normalizeHosts(input) {
  const parts = String(input || '').split(/[,;]/).map((h) => h.trim()).filter(Boolean)
    .map((h) => (/^(datacamp( limited)?|cdn77)$/i.test(h) ? 'DataPacket' : h));
  if (parts.length > 30 || !parts.every((h) => /^[a-z0-9][a-z0-9 ._&-]{0,39}$/i.test(h))) return null;
  return parts.filter((h, i) => parts.findIndex((x) => x.toLowerCase() === h.toLowerCase()) === i).join(',');
}

// Settings -> the request the helper accepts. Throws a short message for the key when a setting is wrong.
function buildRequest(kind, settings = {}, extra = {}) {
  if (kind === 'firewall') {
    const mode = settings.firewallMode || 'inspect';
    if (!['inspect','refresh','reset'].includes(mode)) throw new Error('Invalid firewall operation');
    return {action:kind,mode};
  }
  if (kind === 'privacy') return { action: kind };
  if (kind === 'dns') {
    if (extra.mode === 'resume') return { action: kind, mode: 'resume' };
    if (extra.mode === 'pause') {
      const minutes = Number(settings.dnsMinutes || 5);
      if (!Number.isInteger(minutes) || minutes < 1 || minutes > 60) throw new Error('Pause for 1-60 minutes');
      return { action: kind, mode: 'pause', minutes };
    }
    if (extra.mode !== 'set' || !/^[a-z0-9-]{3,40}$/.test(extra.provider || '')) throw new Error('Choose a DNS provider');
    return { action: kind, mode: 'set', provider: extra.provider };
  }
  if (kind === 'disconnect') return { action: 'disconnect' };
  const route = {};
  const profile = String(settings.profile || '').trim();
  if (profile) {
    if (!PROFILE_NAME.test(profile)) throw new Error('Invalid profile name');
    route.profile = profile;
    settings = {};
  } else {
    if (settings.separateCountries) route.separateCountries = true;
    if (settings.strictCountries) route.strictCountries = true;
    if (settings.privacyMode) route.privacyMode = true;
    const hosts = normalizeHosts(settings.excludeHosts);
    if (hosts === null) throw new Error('Avoid hosts: use names like DataPacket');
    if (hosts) route.excludeHosts = hosts;
    if (settings.ownedOnly) route.ownedOnly = true;
    if (settings.bothHops && settings.bothHops !== 'Separate') {
      if (!['Abroad','Exclude'].includes(settings.bothHops)) throw new Error('Invalid route mode');
      const avoid = normalizeCountries(settings.avoidCountries);
      if (avoid === null || (!avoid && settings.bothHops === 'Exclude'))
        throw new Error('Enter countries to exclude from both hops');
      route.bothHops = settings.bothHops;
      route.avoidCountries = avoid;
      settings = {method:settings.method,speed:settings.speed};
    }
    if (settings.relayMode === 'clear') route.clearRelayFilter = true;
    if (settings.relayMode === 'entry') {
      const entry = String(settings.entryServer || '').trim();
      if (!/^[a-z0-9][a-z0-9-]{1,31}$/i.test(entry)) throw new Error('Set an entry server like BRU-001');
      route.entryServer = entry.toUpperCase();
    }
    if (settings.relayMode === 'filter') {
      const only = normalizeCountries(settings.relayCountries);
      const deny = normalizeCountries(settings.excludeRelays);
      if (only === null || deny === null || (!only && !deny)) throw new Error('Set entry server countries');
      if (only && only.split(',').some(c => deny.split(',').includes(c))) throw new Error('Conflicting entry server countries');
      route.relayCountries = only;
      route.excludeRelays = deny;
    }
  }
  const only = settings.where === 'Countries' ? normalizeCountries(settings.countries) : '';
  const exclude = normalizeCountries(settings.exclude);
  if (only === null) throw new Error('Countries: use codes like DE, NL');
  if (exclude === null) throw new Error('Never use: use codes like US, GB');
  if (settings.where === 'Countries' && !only) throw new Error('Choose countries in the key settings');
  if (kind === 'connectExit') {
    if (!/^[a-z0-9][a-z0-9-]{2,63}$/.test(extra.exit || '')) throw new Error('Not an exit id');
    if (settings.where || exclude) {
      route.where = settings.where === 'Local' ? 'Local' : 'International';
      route.countries = only;
      route.exclude = exclude;
    }
    // Going back to an earlier exit. If the person blocked it since, the helper takes another one nearby.
    const back = extra.back || ['Rollback','Pause ended','Recovery'].includes(extra.reason) ? { back: true } : {};
    return { action: 'connectExit', exit: extra.exit, ...route, ...back };
  }
  return {
    action: 'connect', ...route,
    where: settings.where === 'Local' ? 'Local' : 'International',
    method: !extra.sameCity && ['compare','test'].includes(settings.method) ? settings.method : 'fastest',
    samples: settings.speed === 'quick' ? 3 : 5,
    countries: only,
    exclude,
    ...(extra.sameCity ? { sameCity: true } : {}),
  };
}

// route print -4 output + Obscura's IPv4 addresses -> connected? Obscura sends all traffic through its adapter
// with two half routes, 0.0.0.0/1 and 128.0.0.0/1, only while connected. The adapter itself stays up.
function routesConnected(routeOutput, obscuraIps) {
  if (!obscuraIps || !obscuraIps.length) return false;
  return String(routeOutput).split(/\r?\n/).some((line) => {
    const f = line.trim().split(/\s+/);
    return f[0] === '0.0.0.0' && f[1] === '128.0.0.0' && obscuraIps.includes(f[3]);
  });
}

// Is a process alive? An elevated process answers EPERM to a non-elevated caller, which still means alive.
function processAlive(pid, kill = process.kill) {
  if (!pid) return false;
  try { kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; }
}

function clock(ms) {
  const s = Math.max(0, Math.floor(ms / 1000));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
}

// The tool's status (status.json) -> what the key shows while working.
// job: { kind, method, phase, status, cancelling, exitLabel }
function stageView(job, elapsedMs) {
  const v = { mode: 'busy', timer: clock(elapsedMs), label: 'STARTING', line1: '', line2: '', progress: 0 };
  if (job.cancelling) return { ...v, label: 'CANCELLING', labelColor: '#ffc94a', line1: 'Stopping', line2: 'restoring' };
  if (job.phase === 'setup') return { ...v, label: 'SETUP', line1: 'Approve the', line2: 'Windows prompt' };
  if (job.kind === 'firewall') return {...v,label:'FIREWALL',line1:'Entry rules',progress:0.5};
  if (job.kind === 'dns') return {...v,label:'DNS',line1:job.extra?.mode==='set'?'Switching':job.extra?.mode==='pause'?'Pausing':'Resuming',progress:0.5};
  if (job.kind === 'privacy') return {...v,label:'PRIVACY',line1:'Exit + DNS',progress:0.5};
  if (job.kind === 'disconnect') return { ...v, label: 'DISCONNECT', line1: 'Obscura', progress: 0.5 };
  if (job.status?.back) return { ...v, hop: true, label: 'GOING BACK', labelColor: '#ffc94a', line1: 'Earlier', line2: 'connection', progress: 0.8 };
  v.hop = true;                 // Finding or making a connection: the hare may run.
  const s = job.status;
  if (job.kind === 'connectExit') {
    const name = job.exitLabel || {};
    return { ...v, label: s && s.stage === 'connecting' ? 'CONNECTING' : 'STARTING', line1: name.ms != null ? `${name.ms} ms` : '',
      line2: name.city || name.server || '', progress: s && s.stage === 'connecting' ? 0.6 : 0.2 };
  }
  const test = ['compare','test'].includes(job.method) || s?.stage === 'test';
  const span = test ? { lists: 0.03, ping: [0.05, 0.2], ranked: 0.23, test: [0.25, 0.95], connecting: 0.97 }
    : { lists: 0.1, ping: [0.15, 0.75], ranked: 0.8, connecting: 0.88 };
  if (!s || s.stage === 'start') return { ...v, label: 'LOCATING', line1: 'Home', line2: 'country', progress: 0.03 };
  switch (s.stage) {
    case 'service': return { ...v, label: 'STARTING', line1: 'Obscura', line2: 'service', progress: 0.05 };
    case 'lists': return { ...v, label: 'SERVERS', line1: 'Reading', line2: 'server lists', progress: span.lists };
    case 'ping': {
      const f = s.of ? s.round / s.of : 0;
      return { ...v, label: `PING ${Math.max(1, s.round)}/${s.of}`, line1: s.ms != null ? `${s.ms} ms` : `${s.count || ''} servers`,
        line2: s.city || '', progress: span.ping[0] + (span.ping[1] - span.ping[0]) * f };
    }
    case 'ranked': return { ...v, label: test ? 'TESTING' : s.ms == null ? 'SHORTLIST' : 'FASTEST', line1: s.ms == null ? '' : s.ms + ' ms', line2: s.city || s.server, progress: span.ranked };
    case 'test': {
      const done = ((s.round - 1) * s.of + (s.visit - 1)) / (s.rounds * s.of);
      return { ...v, label: `TEST ${s.round}/${s.rounds}`, line1: Number.isFinite(s.best) && s.best >= 0 ? `best ${s.best} ms` : `${s.visit} of ${s.of}`,
        line2: s.city || s.server, progress: span.test[0] + (span.test[1] - span.test[0]) * done };
    }
    case 'connecting': return { ...v, label: 'CONNECTING', line1: s.ms ? `${s.ms} ms` : '', line2: s.city || s.server, progress: span.connecting };
    case 'disconnecting': return { ...v, label: 'DISCONNECT', line1: 'Obscura', progress: 0.5 };
    default: return v;
  }
}

// Badge on the lit key: "NL 24 ms". With a warning (the monitor's report): "LOSS 3/5" when probes fail,
// or "SLOW 140 ms" with the median that crossed the limit, not the latest single reading.
function badgeText(country, ms, warning) {
  if (warning) {
    if (warning.reason === 'loss') return warning.probeWindow ? `LOSS ${warning.failedProbes}/${warning.probeWindow}` : 'LOSS';
    const shown = warning.recent ?? ms;
    return shown != null ? `SLOW ${shown} ms` : 'SLOW';
  }
  return [country, ms != null ? `${ms} ms` : ''].filter(Boolean).join(' ');
}

// The latency limit both the app and the keys share: baseline + percent + extra ms. Null when out of range.
function slowLimits(value) {
  const percent = Number(value?.percent), extra = Number(value?.extra);
  return Number.isInteger(percent) && percent >= 0 && percent <= 300 && Number.isInteger(extra) && extra >= 5 && extra <= 500
    ? { percent, extra } : null;
}

// "v1.2.0" or a longer text holding "Helper version: 1.2.0" -> [1,2,0]; null when there is none.
function parseVersion(text) {
  const m = /^v?(\d+)\.(\d+)\.(\d+)(?:\.\d+)?$/.exec(String(text || '').trim()) || /Helper version: (\d+)\.(\d+)\.(\d+)/.exec(String(text || ''));
  return m ? m.slice(1, 4).map(Number) : null;
}
function isNewer(a, b) {
  const x = parseVersion(a), y = parseVersion(b);
  if (!x || !y) return false;
  const i = x.findIndex((v, n) => v !== y[n]);
  return i >= 0 && x[i] > y[i];
}

// What a press or a hold on the DNS key does, from the monitor's report. Null: nothing to do.
function dnsPress(settings, dns, held) {
  if (dns?.health === 'paused') return { mode: 'resume' };
  if (settings.dnsAction !== 'set' || held) return { mode: 'pause' };
  const provider = settings.dnsProvider || 'quad9';
  if (dns?.provider !== provider) return { mode: 'set', provider };
  return provider === 'obscura' ? null : { mode: 'set', provider: 'obscura' };
}

module.exports = { PROFILE_NAME, dnsPress, parseVersion, isNewer, REGIONS, normalizeCountries, normalizeHosts, buildRequest, routesConnected, processAlive, clock, stageView, badgeText, slowLimits };
