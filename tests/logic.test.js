'use strict';
// Tests for the plugin's pure logic and drawing. Nothing to install:  node --test tests/*.test.js
const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('path');
const fs = require('fs');
const bin = path.join(__dirname, '..', 'com.nimloft.obscura.sdPlugin', 'bin');
const L = require(path.join(bin, 'logic'));
const { renderKey, renderStrip, wrap, fit, dataUrl } = require(path.join(bin, 'render'));
const { GRID, PALETTES, logoRects } = require(path.join(bin, 'logo'));

test('versions: helper lines, tags, and which is newer', () => {
  assert.deepEqual(L.parseVersion('v1.2.3'), [1, 2, 3]);
  assert.equal(L.isNewer('v1.10.0', '1.9.0.0'), true);
  assert.equal(L.isNewer('v1.0.0', '1.0.0.0'), false);
  assert.equal(L.isNewer('nightly', '1.0.0.0'), false);
  // A release that changes the helper has to carry its own number, or the app and plugin replace each other's.
  const read = (f) => fs.readFileSync(path.join(bin, '..', f), 'utf8');
  // The fourth part is the plugin's own build number: Stream Deck only installs a file with a higher version.
  assert.equal(/<Version>([\d.]+)</.exec(read('../src/Directory.Build.props'))[1], JSON.parse(read('manifest.json')).Version.split('.').slice(0, 3).join('.'));
});

test('normalizeCountries: codes, separators, UK, regions, junk', () => {
  assert.equal(L.normalizeCountries('de, nl;UK  de'), 'DE,NL,GB');
  assert.equal(L.normalizeCountries(''), '');
  assert.equal(L.normalizeCountries('eu'), L.REGIONS.EU);
  assert.equal(L.normalizeCountries('north america'), L.REGIONS['NORTH-AMERICA']);
  assert.equal(L.normalizeCountries('DEU'), null);
  assert.equal(L.normalizeCountries('D1'), null);
});

test('region presets are valid two-letter codes, and match the settings panel', () => {
  const pi = fs.readFileSync(path.join(bin, '..', 'ui', 'pi.html'), 'utf8');
  for (const [name, list] of Object.entries(L.REGIONS)) {
    assert.match(list, /^[A-Z]{2}(,[A-Z]{2})*$/, name);
    assert.ok(pi.includes(list), `pi.html has the same ${name} list`);
  }
});

test('buildRequest: defaults to the fastest exit abroad', () => {
  assert.deepEqual(L.buildRequest('connect', {}), { action: 'connect', where: 'International', method: 'fastest', samples: 5, countries: '', exclude: '' });
});

test('buildRequest: settings map onto the request the helper accepts', () => {
  const r = L.buildRequest('connect', { where: 'Countries', countries: 'de nl', exclude: 'us', method: 'test', speed: 'quick' });
  assert.deepEqual(r, { action: 'connect', where: 'International', method: 'test', samples: 3, countries: 'DE,NL', exclude: 'US' });
  assert.equal(L.buildRequest('connect', { where: 'Local' }).where, 'Local');
  assert.equal(L.buildRequest('connect', { where: 'Local', countries: 'DE' }).countries, '', 'countries only with "Only these countries"');
  assert.deepEqual(L.buildRequest('disconnect', {}), { action: 'disconnect' });
  assert.deepEqual(L.buildRequest('connectExit', {}, { exit: 'mullvad-nl-ams-wg-005' }), { action: 'connectExit', exit: 'mullvad-nl-ams-wg-005' });
});

test('buildRequest: an entry server and a switch within the city', () => {
  assert.equal(L.buildRequest('connect', { relayMode: 'entry', entryServer: ' bru-001 ' }).entryServer, 'BRU-001');
  for (const entryServer of ['', 'a b', "x'; calc", undefined]) assert.throws(() => L.buildRequest('connect', { relayMode: 'entry', entryServer }), /BRU-001/);
  assert.equal(L.buildRequest('connect', { relayMode: 'inherit', entryServer: 'BRU-001' }).entryServer, undefined, 'only when chosen');
  const r = L.buildRequest('connect', { method: 'test' }, { sameCity: true });
  assert.equal(r.sameCity, true);
  assert.equal(r.method, 'fastest', 'no test of several exits');
});

test('buildRequest: refuses bad settings with a short message', () => {
  assert.throws(() => L.buildRequest('connect', { where: 'Countries', countries: '' }), /Choose countries/);
  assert.throws(() => L.buildRequest('connect', { where: 'Countries', countries: 'Germany' }), /codes/);
  assert.throws(() => L.buildRequest('connect', { exclude: 'U$' }), /codes/);
  for (const reason of ['Rollback', 'Pause ended', 'Recovery']) assert.equal(L.buildRequest('connectExit', {}, { exit: 'mullvad-nl-ams-wg-005', reason }).back, true);
  assert.equal(L.buildRequest('connectExit', {}, { exit: 'mullvad-nl-ams-wg-005', back: true }).back, true);
  assert.equal(L.buildRequest('connectExit', {}, { exit: 'mullvad-nl-ams-wg-005', reason: 'Sustained slowdown' }).back, undefined);
  assert.throws(() => L.buildRequest('connectExit', {}, { exit: '../evil' }), /exit id/);
  assert.throws(() => L.buildRequest('connectExit', {}, { exit: 'A' }), /exit id/);
});

// route print -4 output, trimmed, from a real connected and disconnected Obscura.
const CONNECTED = `
          0.0.0.0          0.0.0.0      192.168.1.1     192.168.1.20     25
          0.0.0.0        128.0.0.0         On-link     10.171.19.129    257
        128.0.0.0        128.0.0.0         On-link     10.171.19.129    257
        224.0.0.0        240.0.0.0         On-link     10.171.19.129    257`;
const DISCONNECTED = `
          0.0.0.0          0.0.0.0      192.168.1.1     192.168.1.20     25
        224.0.0.0        240.0.0.0         On-link     10.171.19.129    261`;

test('routesConnected: the half routes on Obscura\'s address mean connected', () => {
  assert.equal(L.routesConnected(CONNECTED, ['10.171.19.129']), true);
  assert.equal(L.routesConnected(CONNECTED.replace(/\n/g, '\r\n'), ['10.171.19.129']), true, 'CRLF');
  assert.equal(L.routesConnected(DISCONNECTED, ['10.171.19.129']), false);
  assert.equal(L.routesConnected(CONNECTED, ['10.9.9.9']), false, 'another VPN\'s half routes');
  assert.equal(L.routesConnected(CONNECTED, []), false, 'no Obscura adapter');
});

test('processAlive: no such process, alive, and alive but elevated', () => {
  const err = (code) => () => { const e = new Error(code); e.code = code; throw e; };
  assert.equal(L.processAlive(0), false);
  assert.equal(L.processAlive(42, err('ESRCH')), false);
  assert.equal(L.processAlive(42, () => true), true);
  assert.equal(L.processAlive(42, err('EPERM')), true);
  assert.equal(L.processAlive(process.pid), true);
});

test('clock', () => {
  assert.equal(L.clock(0), '0:00');
  assert.equal(L.clock(7400), '0:07');
  assert.equal(L.clock(125000), '2:05');
  assert.equal(L.clock(-5), '0:00');
});

test('stageView: each stage of a run', () => {
  const job = (status, more = {}) => ({ kind: 'connect', method: 'fastest', phase: 'run', status, ...more });
  assert.equal(L.stageView(job(null), 0).label, 'LOCATING');
  assert.equal(L.stageView(job({ stage: 'lists' }), 0).label, 'SERVERS');
  assert.equal(L.stageView(job({ stage: 'service' }), 0).label, 'STARTING');
  const ping = L.stageView(job({ stage: 'ping', round: 3, of: 5, ms: 18, city: 'Amsterdam' }), 7000);
  assert.deepEqual([ping.label, ping.line1, ping.line2, ping.timer], ['PING 3/5', '18 ms', 'Amsterdam', '0:07']);
  assert.equal(L.stageView(job({ stage: 'ping', round: 0, of: 5, count: 542 }), 0).label, 'PING 1/5', 'round 0 shows as 1');
  assert.equal(L.stageView(job({ stage: 'connecting', ms: 24, city: 'Paris' }), 0).label, 'CONNECTING');
  const t = L.stageView(job({ stage: 'test', round: 2, rounds: 3, visit: 1, of: 5, best: 22, city: 'Berlin' }, { method: 'test' }), 0);
  assert.deepEqual([t.label, t.line1], ['TEST 2/3', 'best 22 ms']);
  assert.equal(L.stageView(job(null, { phase: 'setup' }), 0).label, 'SETUP');
  assert.equal(L.stageView(job(null, { cancelling: true }), 0).label, 'CANCELLING');
  assert.equal(L.stageView({ kind: 'disconnect', phase: 'run' }, 0).label, 'DISCONNECT');
  const pick = L.stageView({ kind: 'connectExit', phase: 'run', status: { stage: 'connecting' }, exitLabel: { ms: 31, city: 'Frankfurt' } }, 0);
  assert.deepEqual([pick.label, pick.line1, pick.line2], ['CONNECTING', '31 ms', 'Frankfurt']);
});

test('stageView: the progress bar only moves forward through a run', () => {
  for (const method of ['fastest', 'test']) {
    const steps = [null, { stage: 'lists' }, { stage: 'ping', round: 1, of: 5 }, { stage: 'ping', round: 5, of: 5 }, { stage: 'ranked', ms: 20 }];
    if (method === 'test') steps.push({ stage: 'test', round: 1, rounds: 3, visit: 1, of: 5 }, { stage: 'test', round: 3, rounds: 3, visit: 5, of: 5 });
    steps.push({ stage: 'connecting' });
    let last = -1;
    for (const s of steps) {
      const p = L.stageView({ kind: 'connect', method, phase: 'run', status: s }, 0).progress;
      assert.ok(p >= last && p <= 1, `${method} ${JSON.stringify(s)}: ${p} after ${last}`);
      last = p;
    }
  }
});

test('badgeText', () => {
  assert.equal(L.badgeText('NL', 24, false), 'NL 24 ms');
  assert.equal(L.badgeText('NL', null, false), 'NL');
  assert.equal(L.badgeText(undefined, 24, false), '24 ms');
  assert.equal(L.badgeText('NL', 36, { reason: 'latency', recent: 140 }), 'SLOW 140 ms');
  assert.equal(L.badgeText('NL', 36, { reason: 'loss', failedProbes: 3, probeWindow: 5 }), 'LOSS 3/5');
  assert.equal(L.badgeText('NL', 36, {}), 'SLOW 36 ms');   // a helper that does not report a reason
});

test('logo grid is 24x24 and uses only palette colours', () => {
  assert.equal(GRID.length, 24);
  for (const row of GRID) {
    assert.equal(row.length, 24);
    for (const c of row) for (const p of Object.values(PALETTES)) assert.ok(p[c], `colour ${c}`);
  }
  assert.match(logoRects(PALETTES.on, 144), /^<rect/);
});

test('every key view draws a 144x144 SVG', () => {
  const views = [{ mode: 'on' }, { mode: 'on', badge: 'NL 24 ms' }, { mode: 'on', badge: 'SLOW 140 ms', slow: true }, { mode: 'off' },
    { mode: 'connecting', pulse: true }, { mode: 'busy', label: 'PING 1/5', timer: '0:01', progress: 0.3 },
    { mode: 'ok', line1: '24 ms', line2: 'Amsterdam' }, { mode: 'error', lines: ['a', 'b'] }];
  for (const v of views) {
    const s = renderKey(v);
    assert.match(s, /^<svg [^>]*width="144" height="144"/, v.mode);
    assert.ok(s.endsWith('</svg>'));
  }
});

test('every touch strip view draws a 200x100 SVG, and marks the selection and current exit', () => {
  const exits = [1, 2, 3, 4].map((n) => ({ id: `x${n}`, server: `s${n}`, city: `City ${n}`, country: 'NL', ms: 20 + n }));
  const list = renderStrip({ mode: 'list', exits, selected: 2, current: 'x3' });
  assert.match(list, /^<svg [^>]*width="200" height="100"/);
  assert.ok(list.includes('City 3 s3 \u25CF'), 'current exit marked, with its server number');
  assert.ok(list.includes('City 2') && list.includes('City 4') && !list.includes('City 1'), 'three rows around the selection');
  assert.match(renderStrip({ mode: 'busy', label: 'RANKING', timer: '0:03' }), /RANKING/);
  assert.match(renderStrip({ mode: 'message', title: 'NO LIST', lines: ['x'] }), /NO LIST/);
});

test('text is escaped, shortened and wrapped', () => {
  assert.ok(renderKey({ mode: 'error', lines: ['<b>&"'] }).includes('&lt;b&gt;&amp;&quot;'));
  assert.equal(fit('Amsterdam-Zuidoost', 10), 'Amsterdam\u2026');
  assert.deepEqual(wrap('The Obscura VPN service is not responding.', 15, 4), ['The Obscura VPN', 'service is not', 'responding.']);
  assert.match(dataUrl('<svg/>'), /^data:image\/svg\+xml;base64,/);
});

test('manifest: all ten actions, images and layouts exist', () => {
  const root = path.join(bin, '..');
  const m = JSON.parse(fs.readFileSync(path.join(root, 'manifest.json'), 'utf8'));
  const ids = ['connect', 'picker', 'stats', 'instant', 'favorite', 'timer', 'privacy', 'firewall', 'dns', 'graph'];
  assert.deepEqual(m.Actions.map((a) => a.UUID), ids.map(id => 'com.nimloft.obscura.' + id));
  const images = [m.Icon, m.CategoryIcon, ...m.Actions.flatMap((a) => [a.Icon, ...a.States.map((s) => s.Image)])];
  for (const img of images) assert.ok(fs.existsSync(path.join(root, img + '.png')), img);
  for (const a of m.Actions) if (a.Encoder) assert.ok(fs.existsSync(path.join(root, a.Encoder.layout)), a.Encoder.layout);
  assert.ok(fs.existsSync(path.join(root, m.CodePath)));
});

test('shared latency limit accepts only whole numbers in range', () => {
  assert.deepEqual(L.slowLimits({ percent: '100', extra: 40 }), { percent: 100, extra: 40 });
  for (const bad of [null, {}, { percent: -1, extra: 20 }, { percent: 50, extra: 4 }, { percent: 301, extra: 20 },
    { percent: 50.5, extra: 20 }, { percent: "1'; calc", extra: 20 }]) assert.equal(L.slowLimits(bad), null);
});

test('DNS key: press, hold and requests',()=>{
  const {dnsPress,buildRequest}=require('../com.nimloft.obscura.sdPlugin/bin/logic');
  const live={provider:'quad9',health:'ok'};
  assert.deepEqual(dnsPress({},live,false),{mode:'pause'});
  assert.deepEqual(dnsPress({dnsAction:'set',dnsProvider:'quad9'},{provider:'quad9',health:'paused'},true),{mode:'resume'});
  assert.deepEqual(dnsPress({dnsAction:'set',dnsProvider:'nextdns'},live,false),{mode:'set',provider:'nextdns'});
  assert.deepEqual(dnsPress({dnsAction:'set',dnsProvider:'quad9'},live,false),{mode:'set',provider:'obscura'});
  assert.deepEqual(dnsPress({dnsAction:'set',dnsProvider:'quad9'},live,true),{mode:'pause'});
  assert.equal(dnsPress({dnsAction:'set',dnsProvider:'obscura'},{provider:'obscura',health:'ok'},false),null);
  assert.deepEqual(buildRequest('dns',{},{mode:'pause'}),{action:'dns',mode:'pause',minutes:5});
  assert.throws(()=>buildRequest('dns',{dnsMinutes:90},{mode:'pause'}));
  assert.throws(()=>buildRequest('dns',{},{mode:'set',provider:'x;y'}));
  assert.throws(()=>buildRequest('dns',{},{mode:'speed'}));
});

test('the hare runs, hops onto two servers and lands',()=>{
  const {BEATS,pose}=require('../com.nimloft.obscura.sdPlugin/bin/hop');
  const busy={mode:'busy',label:'CONNECTING',timer:'12:34',line1:'31 ms',line2:'Amsterdam',progress:0.5};
  const lifts=[];
  for(let beat=0;beat<BEATS;beat++){
    lifts.push(pose(beat).lift);
    assert.ok(pose(beat).grid.every(r=>r.length===24) && pose(beat).grid.length===17);
    for(const svg of [renderKey({...busy,beat}),renderKey({mode:'connecting',beat}),renderStrip({...busy,beat})])
      assert.doesNotMatch(svg,/undefined|NaN/);
    assert.match(renderKey({...busy,beat}),/CONNECTING.*12:34.*31 ms.*Amsterdam/);
  }
  assert.deepEqual([14,20,26,0].map(b=>lifts[b]),[0,5,9,0]);
  assert.deepEqual(pose(BEATS),pose(0));
  // Without a beat the still key is unchanged.
  assert.doesNotMatch(renderKey(busy),/<rect width="144" height="144" fill="#000000"\/>/);
  // The colours of the app: orange, cream and amber on black, and red for a failure. No teal, blue or purple.
  const own=new Set('ff6a33 fff4d9 ffb98c ffc94a ff5a4f 000000 ffffff a8a29a cfc9c0 2a2827 6b6660 1b1918 45413d'.split(' '));
  for(const f of ['logo','hop','render','dashboard','plugin','logic'])
    for(const c of fs.readFileSync(path.join(bin,f+'.js'),'utf8').match(/#[0-9a-f]{6}\b/gi)||[])assert.ok(own.has(c.slice(1).toLowerCase()),f+' uses '+c);
});

test('buildRequest: hosting companies to avoid', () => {
  assert.equal(L.buildRequest('connect', { excludeHosts: ' datacamp; m247, DataPacket ' }).excludeHosts, 'DataPacket,m247');
  assert.equal('excludeHosts' in L.buildRequest('connect', { excludeHosts: '' }), false);
  assert.equal(L.buildRequest('connectExit', { excludeHosts: 'xtom' }, { exit: 'mullvad-nl-ams-wg-005', reason: 'x' }).excludeHosts, 'xtom');
  assert.throws(() => L.buildRequest('connect', { excludeHosts: "x';calc" }), /Avoid hosts/);
});
test('buildRequest: only servers Mullvad owns', () => {
  assert.equal(L.buildRequest('connect', { ownedOnly: true }).ownedOnly, true);
  assert.equal(L.buildRequest('connect', { ownedOnly: true, bothHops: 'Abroad' }).ownedOnly, true);
  assert.equal(L.buildRequest('connectExit', { ownedOnly: true }, { exit: 'mullvad-nl-ams-wg-005' }).ownedOnly, true);
  assert.equal('ownedOnly' in L.buildRequest('connect', { ownedOnly: false }), false);
  assert.equal('ownedOnly' in L.buildRequest('connect', { ownedOnly: true, profile: 'Work' }), false);
});
test('buildRequest: profile names', () => {
  for (const good of ['Max Privacy', 'Max-privacy', 'a b c', 'x'.repeat(32)]) assert.equal(L.buildRequest('connect', { profile: ' ' + good + ' ' }).profile, good);
  for (const bad of ['Max  Privacy', '../evil', 'a.b', 'a\tb', 'x'.repeat(33)]) assert.throws(() => L.buildRequest('connect', { profile: bad }), /Invalid profile name/);
});
test('stageView: going back to the earlier connection', () => {
  const v = L.stageView({ kind: 'connect', phase: 'run', status: { stage: 'connecting', back: true } }, 5000);
  assert.equal(v.label, 'GOING BACK');
});
