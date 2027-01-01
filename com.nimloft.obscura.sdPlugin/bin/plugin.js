'use strict';
/*
 * Hopscura for Stream Deck.
 *
 * Obscura's service only takes commands from an Administrator, so the plugin asks its helper, hopscura-engine.exe.
 * A one-time setup (one Windows prompt) copies it into C:\ProgramData\Hopscura, which only Administrators can change,
 * and registers two scheduled tasks: "Hopscura" does what request.json asks, "Hopscura Monitor" writes state.json.
 *
 * Actions: the key (com.nimloft.obscura.connect) and the Stream Deck + dial (com.nimloft.obscura.picker).
 * The plugin id keeps its original name: Stream Deck ties every placed key and dial to it.
 * No npm packages: the WebSocket client is in ws.js.
 */
const fs = require('fs');
const os = require('os');
const path = require('path');
const https = require('https');
const crypto = require('crypto');
const { execFile } = require('child_process');
const { Socket } = require('./ws');
const { renderKey, renderStrip, wrap, dataUrl } = require('./render');
const L = require('./logic');
const { BEATS } = require('./hop');

const UUID = 'com.nimloft.obscura';
const KEY = `${UUID}.connect`;
const DIAL = `${UUID}.picker`;
const STATS = UUID+'.stats';
const {Sessions,idOK}=require('./session');
const {dashboard,utilityKey,privacy,isPrivate,favorite,pageCount}=require('./dashboard');
const TASK = 'Hopscura';
const MONITOR_TASK = 'Hopscura Monitor';
const ROOT = path.join(__dirname, '..');
const BUNDLED = path.join(ROOT, 'elevated');
const INSTALLED = path.join(process.env.ProgramData || 'C:\\ProgramData', 'Hopscura');
const DATA = path.join(process.env.LOCALAPPDATA || os.tmpdir(), 'Hopscura');
const F = (n) => path.join(DATA, n);
const STATUS = F('status.json'), REQUEST = F('request.json'), CANCEL = F('cancel'), RUNINFO = F('run.json');
const STATE = F('state.json'), HEARTBEAT = F('heartbeat');
const PICKER = F('picker.json'), PICKER_STATUS = F('picker-status.json'), PICKER_CANCEL = F('picker-cancel');
const ENGINE = path.join(BUNDLED, 'hopscura-engine.exe');
const SETTINGS = F('settings');
const SYS = process.env.SystemRoot || 'C:\\Windows';
const SCHTASKS = path.join(SYS, 'System32', 'schtasks.exe');
const ROUTE = path.join(SYS, 'System32', 'ROUTE.EXE');
const LONG_PRESS_MS = 700;
const AUTO_SWITCH_COOLDOWN_MS = 10 * 60000;
const TERMINAL = ['dns', 'firewall','leak', 'connected', 'disconnected', 'error', 'cancelled'];

const args = {};
for (let i = 2; i < process.argv.length; i += 2) args[process.argv[i].replace(/^-+/, '')] = process.argv[i + 1];

/* ------------------------------------------------------------------ state */
const actions = new Map();    // context -> { action, settings, selected }
const pressedAt = new Map();  // context -> time of keyDown, and the earliest it can have been
// Stream Deck does not say when a key went down. When this process could not run for a moment, that was up to so much earlier.
let tickedAt = Date.now(), stuck = { from: 0, to: 0 };
function pressTime() {
  const now = Date.now(), from = now - tickedAt > 90 ? tickedAt : now - stuck.to < 50 ? stuck.from : now;
  return { now, from: Math.max(from, now - 1500) };
}
// A hold must not pass for a short press, which disconnects. A press that was over at once is short either way.
function heldFor(press) { const held = press ? Date.now() - press.now : 0; return held > 100 ? Date.now() - press.from : held; }
const lastImage = new Map();  // context -> last image sent
let obscura = { state: 'unknown', source: 'none' };   // what Obscura is doing now
let lastConnect = null;       // { exit, server, city, country, ms, at } from our last connect
let job = null;               // the elevated run in progress (key or dial)
let flash = null;             // result shown for a few seconds after a run
let setupOk = false;          // tasks registered and installed files current
let lastMonitorStart = 0;
let lastAutoSwitch = 0;
let animate = true;           // shared by every key and dial, set on any settings page
let beat = 0;                 // current frame of the running hare
const picker = { exits: [], time: 0, ranking: null, error: null };

// An earlier build used another folder name. Renaming it keeps the session history.
const LEGACY_DATA = path.join(path.dirname(DATA), 'ObscuraStreamDeck');
if (!fs.existsSync(DATA) && fs.existsSync(LEGACY_DATA)) {
  try { fs.renameSync(LEGACY_DATA, DATA); }
  catch (e) {
    log('Could not rename the old data folder, copying history', e.code);
    fs.mkdirSync(DATA, { recursive: true });
    try { fs.copyFileSync(path.join(LEGACY_DATA, 'sessions.json'), F('sessions.json')); } catch (_) { /* no history */ }
  }
}
fs.mkdirSync(DATA, { recursive: true });
const historyFile=F('sessions.json');
const sessions=new Sessions(readJson(historyFile));
let commandNumber=0, pending=null;
function saveSessions(){
  try {
    fs.writeFileSync(historyFile+'.tmp',JSON.stringify(sessions.db));
    fs.renameSync(historyFile+'.tmp',historyFile);
    sessions.lastSave=Date.now();
  } catch(e){ log('History save failed',e.code); }
}
function record(m){
  if(job || m.source!=='monitor') return;
  const last=readJson(STATUS);
  // The monitor can report the disconnect first, and that ends the session. One from before that session is an old one.
  const since=(sessions.active||sessions.db.history[0])?.start||0;
  if(m.blocked || (last?.stage==='disconnected' && last.origin==='desktop' && last.time>=since))
    sessions.stop();
  const now=Date.now();
  if(pending && now-pending.at>30000) pending=null;
  if(pending && m.time<pending.at && now-pending.at<6000) return;
  const previous=sessions.active?.exit;
  const sample=sessions.sample;
  const matched=pending && (pending.exit ? pending.exit===m.exit : m.state==='disconnected');
  sessions.observe(m,now,matched?pending.reason:null);
  if(matched){
    sessions.trial=pending.trial;
    pending=null;
  }
  if(previous!==sessions.active?.exit || sample!==sessions.sample || now-sessions.lastSave>20000) saveSessions();
}
// Stream Deck keeps this in its own logs, so only fixed words, codes and versions. Never a request, a name or an error's text.
function log(...a) { console.log(new Date().toISOString(), ...a); }
function readJson(file) {
  try {
    // Older helpers wrote {} for a missing latency, including cached status.
    return JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''), (key, value) =>
      key === 'ms' && (!Number.isFinite(value) || value < 0) ? null : value);
  } catch (_) { return null; }
}
function remove(file) { try { fs.unlinkSync(file); } catch (_) { /* not there */ } }

function run(file, argv, timeout = 15000) {
  return new Promise((resolve) => {
    execFile(file, argv, { windowsHide: true, timeout }, (err, stdout, stderr) => {
      resolve({ code: err ? (typeof err.code === 'number' ? err.code : 1) : 0, stdout: String(stdout || ''), stderr: String(stderr || '') });
    });
  });
}

/* ------------------------------------------------------------------ setup */
let compared = { look: '', same: false };
const hash = (f) => new Promise((resolve, reject) => {
  const h = crypto.createHash('sha256');
  fs.createReadStream(f).on('error', reject).on('data', (d) => h.update(d)).on('end', () => resolve(h.digest('hex')));
});
async function setupIsCurrent() {
  for (const t of [TASK, MONITOR_TASK]) if ((await run(SCHTASKS, ['/query', '/tn', t])).code !== 0) return false;
  const files = [ENGINE, path.join(INSTALLED, 'hopscura-engine.exe')];
  try {
    // Versions before 1.6.0 have this file. If it is back, so is their helper, and Windows runs that one.
    if (fs.existsSync(path.join(INSTALLED, 'Hopscura.cmd'))) return false;
    // The app and the plugin share the helper. Keep one installed by a newer version of either.
    if (fs.existsSync(files[1]) && L.isNewer(fs.readFileSync(path.join(INSTALLED, 'version.txt'), 'utf8'), VERSION)) return true;
    const at = files.map((f) => fs.statSync(f));
    if (at[0].size !== at[1].size) return false;
    // The file is large, so it is only read again when one of them changed.
    const look = at.map((s) => s.size + ' ' + s.mtimeMs).join(' ');
    if (look !== compared.look) compared = { look, same: await hash(files[0]) === await hash(files[1]) };
    return compared.same;
  } catch (_) { return false; }
}

// The helper installs itself after one Windows prompt.
// Resolves true if it finished without error.
let installing=false;
async function refreshSetup(){
  if(installing || job) return;
  installing=true;
  try {
    setupOk=await setupIsCurrent() || (await runSetup() && await setupIsCurrent());
    if(setupOk) await keepMonitor();
    else showError('SETUP','Setup cancelled');
  } finally { installing=false; }
}
async function runSetup() {
  const r = await run(ENGINE, ['--ask-setup'], 180000);
  log('setup exit', r.code);
  return r.code === 0;
}

/* ------------------------------------------------------------------ Obscura's state */
// The monitor's report, when fresh; otherwise the routing table.
async function refreshState() {
  const m = readJson(STATE);
  if (m && m.stage === 'monitor' && Date.now() - m.time < 12000) {
    obscura = { ...m, source: 'monitor' };
    return;
  }
  const ifaces = os.networkInterfaces();
  const ips = Object.keys(ifaces).filter((n) => /obscura/i.test(n)).flatMap((n) => ifaces[n])
    .filter((a) => a.family === 'IPv4' || a.family === 4).map((a) => a.address);
  const up = ips.length ? L.routesConnected((await run(ROUTE, ['print', '-4'])).stdout, ips) : false;
  const keep = up && lastConnect && obscura.state === 'connected';
  obscura = keep ? { ...obscura, source: 'routes' } : { state: up ? 'connected' : 'disconnected', source: 'routes' };
  if (up && lastConnect && !obscura.country) Object.assign(obscura, { exit: lastConnect.exit, country: lastConnect.country, city: lastConnect.city });
}

// Keep the monitor task running while Stream Deck runs. It stops by itself when the heartbeat goes stale.
async function keepMonitor() {
  try { fs.writeFileSync(HEARTBEAT, String(Date.now())); } catch (_) { /* next time */ }
  if (!setupOk && Date.now()-lastMonitorStart>=15000) setupOk=await setupIsCurrent();
  if (!setupOk || Date.now() - lastMonitorStart < 15000) return;
  const m = readJson(STATE);
  if (m && m.stage === 'monitor' && Date.now() - m.time < 14000) return;
  lastMonitorStart = Date.now();
  const r = await run(SCHTASKS, ['/run', '/tn', MONITOR_TASK]);
  log('monitor start', r.code);
}

/* ------------------------------------------------------------------ elevated runs */
function busyElsewhere(){
  const info=readJson(RUNINFO);
  if(!info?.pid || Date.now()-info.time>=1200000) return false;
  if(info.done) return Math.abs(Date.now()-info.done)<1500;     // Windows needs a moment to mark the task ready again.
  if(info.time<Date.now()-os.uptime()*1000-5000) return false;  // From before a restart. The id may be another program's now.
  return L.processAlive(info.pid);
}
// A request nobody picked up would block every later one.
function dropStaleRequest(){
  try { if(Math.abs(Date.now()-fs.statSync(REQUEST).mtimeMs)>20000) remove(REQUEST); } catch(_){ /* none waiting */ }
}
async function start(kind, settings, extra = {}) {
  if (job || installing) return;
  let request;
  try { request = L.buildRequest(kind, settings, extra); } catch (e) { showError('CHECK SETTINGS', e.message); return; }
  commandNumber++;
  if(!['privacy','firewall','dns'].includes(kind) && !extra.reason) sessions.stop();
  if(kind==='disconnect') {
    sessions.recovery=null;
    if(extra.reason!=='Pause') sessions.stop();
  }
  saveSessions();
  job = { kind, extra, method: request.method, pressed: Date.now(), started: 0, phase: 'prepare', status: null,
    exitLabel: extra.label || null, pid: 0, cancelling: false };
  flash = null;
  renderAll();
  try {
    setupOk = await setupIsCurrent();
    if (!setupOk) {
      job.phase = 'setup';
      renderAll();
      if (!(await runSetup())) throw new Error('Setup was cancelled or failed');
      setupOk = await setupIsCurrent();
      if (!setupOk) throw new Error('Setup did not finish');
      keepMonitor();
    }
    for (let i = 0; i < 8 && busyElsewhere(); i++) await new Promise((r) => setTimeout(r, 250));
    if (busyElsewhere()) throw new Error('Another VPN task is running');
    dropStaleRequest();
    remove(CANCEL);
    try { fs.writeFileSync(REQUEST, JSON.stringify(request), {flag:'wx'}); }
    catch (e) { throw e.code === 'EEXIST' ? new Error('Another VPN task is starting') : e; }
    remove(STATUS);
    job.started = Date.now();
    job.phase = 'run';
    const r = await run(SCHTASKS, ['/run', '/tn', TASK]);
    if (r.code !== 0) { remove(REQUEST); throw new Error('Could not start the task: ' + (r.stderr || r.stdout).trim()); }
    log('started', request.action);
  } catch (e) {
    finish({ stage: 'error', text: e.message });
  }
}

function cancel() {
  if (!job || job.phase !== 'run' || job.kind === 'disconnect' || job.cancelling) return;
  try { fs.writeFileSync(CANCEL, ''); job.cancelling = true; log('cancel'); } catch (e) { log('cancel failed', e.code); }
}

function showError(label, message, color) {
  flash = { until: Date.now() + 8000, view: { mode: 'error', label, color, lines: wrap(message) } };
  renderAll();
}

function finish(status) {
  const was = job;
  job = null;
  if(was?.extra.reason==='Pause' && status.stage!=='disconnected') sessions.stop();
  if(was?.extra.reason==='Pause ended' && status.stage==='cancelled'){ sessions.stop(); saveSessions(); }
  if(status.stage==='firewall'){
    flash={until:Date.now()+6000,view:{mode:'error',label:'FIREWALL',lines:[status.enabled?'Enabled':'Inactive',(status.count||0)+' IPs'],color:'#55e3be'}};
  } else if(status.stage==='dns'){
    const label={set:'DNS SET',pause:'PAUSED',resume:'RESUMED'}[status.mode]||'DNS';
    flash={until:Date.now()+4000,view:{mode:'error',label:status.ok?label:'CHECK DNS',color:status.ok?'#55e3be':'#ffb020',lines:wrap(status.ok?'Filter: '+(status.mode==='pause'?'off':'on'):'Lookups are failing')}};
    if(status.mode==='set' && status.ok) flash.view.lines=wrap(String(status.text||'').replace(/^DNS set to /,''));
  } else if(status.stage==='leak'){
    // The monitor may not have seen a new exit yet. The result is for the exit it names, see Sessions.move.
    sessions.privacy=status.connected && status.exit && obscura.source==='monitor' ? status : null;
    const ok=isPrivate(sessions.privacy);
    flash={until:Date.now()+7000,view:{mode:'error',label:ok?'CHECKED':'REVIEW',color:ok?'#55e3be':'#ffb020',lines:privacy(sessions.privacy)}};
  } else if (status.stage === 'connected') {
    pending={at:Date.now(),exit:status.exit,reason:was.extra.reason || (was.method==='test'?'Top five test':'Manual selection'),trial:was.extra.trial};
    lastConnect = { exit: status.exit, server: status.server, city: status.city, country: status.country,
      ms: status.ms != null ? status.ms : (was && was.exitLabel ? was.exitLabel.ms : null), at: Date.now() };
    obscura = { ...obscura, state: 'connected', exit:status.exit, server: status.server, city: status.city, country: status.country };
    const ms = lastConnect.ms != null ? `${lastConnect.ms} ms` : 'Connected';
    flash = { until: Date.now() + 5000, view: { mode: 'ok', line1: ms, line2: status.city || status.server || '' } };
    if (status.dnsError) flash = { until: Date.now() + 8000, view: { mode: 'error', label: 'CHECK DNS', color: '#ffb020', lines: wrap('Connected, but the DNS was not applied') } };
    if (status.killError) flash = { until: Date.now() + 8000, view: { mode: 'error', label: 'NO KILL SW.', color: '#ffb020', lines: wrap('Connected, but the kill switch did not start') } };
  } else if (status.stage === 'disconnected') {
    sessions.end(Date.now(),was.extra.reason||'Manual disconnect');
    pending={at:Date.now(),reason:was.extra.reason||'Manual disconnect'};
    saveSessions();
    obscura = { state: 'disconnected', source: obscura.source };
    flash = null;
  } else if (status.stage === 'cancelled') {
    flash = { until: Date.now() + 4000, view: { mode: 'error', label: 'CANCELLED', color: '#ffb020', lines: wrap(status.moved ? 'Connected to another exit' : status.connected ? 'Previous connection kept' : 'Nothing changed') } };
  } else {
    if(was?.extra.trial){
      sessions.penalize(was.extra.trial.target,Date.now());
      if(was.phase==='run') sessions.failed=was.extra.trial;
    }
    saveSessions();
    showError(was && was.kind === 'disconnect' ? 'NOT STOPPED' : 'FAILED', status.text || 'Unknown error');
    log('failed', was ? was.kind : '');
    return;
  }
  renderAll();
}

function readStatus() {
  const s = readJson(STATUS);
  return s && s.time >= job.started - 2000 ? s : null;
}

function pollJob() {
  if (!job || job.phase !== 'run') return;
  const s = readStatus();
  if (s) job.status = s;
  if (s && TERMINAL.includes(s.stage)) { finish(s); return; }
  const now = Date.now();
  // Follow the helper's process id: language-independent, and it notices a run that dies without a word.
  const info = readJson(RUNINFO);
  // Not one that started before this: a short task may have ended a moment ago.
  if (info && info.time >= job.started - 100) job.pid = info.pid;
  if (job.pid && !L.processAlive(job.pid)) {
    const again = readStatus();
    finish(again && TERMINAL.includes(again.stage) ? again : { stage: 'error', text: 'The tool stopped before finishing. Try again' });
  } else if (!job.pid && now - job.started > 15000) {
    remove(REQUEST);
    finish({ stage: 'error', text: 'The task did not start. Press again to repeat setup' });
    setupOk = false;
  } else if (now - job.started > 20 * 60000) {
    finish({ stage: 'error', text: 'Timed out' });
  }
}

// Only act on fresh service data. Route fallback is display-only for automation.
function automate(){
  const now=Date.now();
  if(job || obscura.source!=='monitor' || !setupOk || obscura.blocked || busyElsewhere()) return;
  const keys=[...actions.values()].filter(a=>a.action===KEY);
  // Not in sessions.rollback, which ends with the session. While Obscura still tries the new exit, the monitor names none.
  if(sessions.failed){
    const {exit,target}=sessions.failed;
    sessions.failed=null;
    if(['connecting','disconnected'].includes(obscura.state) || obscura.exit===target){
      start('connectExit',{},{exit,reason:'Rollback'});
      return;
    }
  }
  const due=sessions.due(obscura,now,keys.some(a=>a.settings.recover));
  if(due){
    saveSessions();
    start(due.exit?'connectExit':'disconnect',{},due);
    return;
  }
  if(obscura.state!=='connected' || sessions.slow<3 || sessions.db.timer || picker.ranking ||
     now-lastAutoSwitch<AUTO_SWITCH_COOLDOWN_MS || now-(lastConnect?.at||0)<AUTO_SWITCH_COOLDOWN_MS) return;
  const key=keys.find(a=>a.settings.slowAction==='switch');
  if(!key) return;
  lastAutoSwitch=now;
  const original=sessions.active;
  const generation=commandNumber;
  const settings=key.settings;
  startRanking(settings,exits=>{
    const time=Date.now();
    if(job || generation!==commandNumber || original!==sessions.active || sessions.db.timer ||
       ![...actions.values()].includes(key) || key.settings!==settings ||
       obscura.source!=='monitor' || obscura.state!=='connected' || time-obscura.time>12000) return;
    const trial=sessions.candidate(exits,time);
    if(trial) start('connectExit',settings,{exit:trial.target,reason:'Sustained slowdown',trial});
  });
}

/* ------------------------------------------------------------------ dial: ranking list */
function startRanking(settings,onRanked) {
  if (picker.ranking) return;
  let req;
  try { req = L.buildRequest('connect', settings); } catch (e) { picker.error = e.message; return; }
  const options = ['-Where', req.where, '-RankOnly', '-Learned', '-Top', '10', '-Samples', String(req.samples)];
  const give = (name, value) => { if (value === true) options.push(name); else if (value) options.push(name, String(value)); };
  give('-SeparateCountries', req.separateCountries); give('-StrictCountries', req.strictCountries); give('-PrivacyMode', req.privacyMode);
  if (req.bothHops) { give('-BothHops', req.bothHops); give('-AvoidCountries', req.avoidCountries); }
  give('-ProfileName', req.profile); give('-ClearRelayFilter', req.clearRelayFilter); give('-EntryServer', req.entryServer);
  give('-ExcludeProvider', req.excludeHosts); give('-OwnedOnly', req.ownedOnly); give('-RelayCountries', req.relayCountries); give('-ExcludeRelays', req.excludeRelays);
  give('-ExitCountries', req.countries); give('-ExcludeCountries', req.exclude);
  const signature = JSON.stringify(settings);
  remove(PICKER_STATUS); remove(PICKER_CANCEL);
  const resultFile=onRanked?F('automatic.json'):PICKER;
  const started = Date.now();
  picker.ranking = { started, status: null };
  picker.error = null;
  run(ENGINE, [...options, '-ResultFile', resultFile, '-StatusFile', PICKER_STATUS, '-CancelFile', PICKER_CANCEL], 180000).then(() => {
    picker.ranking = null;
    const r = readJson(resultFile);
    const s = readJson(PICKER_STATUS);
    if (r && r.time >= started - 1000 && Array.isArray(r.exits) && r.exits.length) {
      if(onRanked){ onRanked(r.exits); return; }
      picker.signature = signature; picker.exits = r.exits; picker.time = r.time;
      for (const a of actions.values()) if (a.action === DIAL) a.selected = 0;
    } else if(!onRanked) picker.error = (s && s.text) || 'Ranking failed';
    renderAll();
  });
}

/* ------------------------------------------------------------------ views */
function keyView(a) {
  if (job) return L.stageView(job, Date.now() - job.pressed);
  if (flash && Date.now() < flash.until) return flash.view;
  if(a.action!==KEY) return utilityKey(a.action.split('.').pop(),a,sessions,obscura,Date.now());
  if (obscura.missing) return {mode:'error',label:'OBSCURA',lines:['Not','installed'],color:'#ffb020'};
  if (obscura.blocked) return {mode:'error',label:'STRICT',lines:['Blocked',obscura.blocked],color:'#ff5a4f'};
  if (obscura.state === 'connecting') {
    return { mode: 'connecting', hop: true, pulse: Math.floor(Date.now() / 600) % 2 === 0, label: obscura.killSwitch === 'blocking' ? 'BLOCKED' : obscura.connectError ? 'RETRYING' : 'CONNECTING' };
  }
  if (obscura.killSwitch === 'blocking') return {mode:'error',label:'BLOCKED',lines:['Kill switch is on','Tap to reconnect'],color:'#ffb020'};
  if (obscura.state === 'connected') {
    if (obscura.route && /mismatch|Incomplete|Same country/.test(obscura.route))
      return {mode:'error',label:'ROUTE',lines:obscura.route.split(' '),color:'#ff5a4f'};
    const slow = obscura.health === 'slow' && a.settings.slowAction !== 'off';
    const ms = obscura.ms ?? (lastConnect?.exit === obscura.exit ? lastConnect?.ms : null);
    if (a.settings.showRoute && !slow && obscura.source==='monitor') {
      const transport = /quic/i.test(obscura.transport) ? 'QUIC' : /tcp/i.test(obscura.transport) ? 'TCP' : '?';
      return {mode:'on',badge:(obscura.relayCountry||'?')+'→'+(obscura.country||'?')+' '+transport};
    }
    const badge = a.settings.showExit === false && !slow ? null : L.badgeText(obscura.country, ms, slow ? obscura : null);
    return { mode: 'on', badge, slow };
  }
  return { mode: 'off' };
}

function age(ms) {
  const m = Math.floor(ms / 60000);
  return m < 1 ? 'now' : m < 60 ? `${m}m ago` : `${Math.floor(m / 60)}h ago`;
}

function stripView(a) {
  if (job) return L.stageView(job, Date.now() - job.pressed);
  if (flash && Date.now() < flash.until) {
    const v = flash.view;
    if (v.mode === 'ok') return { mode: 'message', title: 'CONNECTED', lines: [v.line1, v.line2] };
    return { mode: 'message', title: v.label, color: v.color || '#ff5a4f', lines: v.lines.slice(0, 3) };
  }
  if (picker.ranking) {
    const s = picker.ranking.status = readJson(PICKER_STATUS) || picker.ranking.status;
    const v = L.stageView({ kind: 'connect', method: 'fastest', status: s && s.stage !== 'ranked' ? s : { stage: 'start' } },
      Date.now() - picker.ranking.started);
    return { ...v, label: v.label === 'LOCATING' || v.label === 'SERVERS' ? 'RANKING' : v.label };
  }
  if (picker.error) return { mode: 'message', title: 'NO LIST', color: '#ff5a4f', lines: [...wrap(picker.error, 24, 2), 'Tap to try again'] };
  const connected = obscura.state === 'connected';
  if (!picker.exits.length || picker.signature !== JSON.stringify(a.settings)) {
    return { mode: 'message', title: 'FASTEST EXITS', dim: !connected, lines: ['Tap the strip to', 'find the fastest exits'] };
  }
  const where = a.settings.bothHops === 'Exclude' ? 'FILTERED' : a.settings.bothHops === 'Abroad' ? 'ABROAD' : a.settings.where === 'Local' ? 'AT HOME' : a.settings.where === 'Countries' ? 'CHOSEN' : 'ABROAD';
  return { mode: 'list', title: a.settings.profile || (a.settings.privacyMode ? 'SHORTLIST' : 'FASTEST ' + where), exits: picker.exits, selected: a.selected || 0,
    current: connected ? obscura.exit : null, connected, age: age(Date.now() - picker.time) };
}

/* ------------------------------------------------------------------ Stream Deck */
const ws = new Socket(`ws://127.0.0.1:${args.port}`);
const send = (o) => ws.send(JSON.stringify(o));

const moving = (view) => animate && view.hop ? { ...view, beat } : view;
function renderAll() {
  for (const [context, a] of actions) {
    const dial=a.action===DIAL || a.action===STATS;
    const view=a.action===STATS && !job && !(flash && Date.now()<flash.until)
      ? dashboard(a,sessions,obscura,Date.now()) : moving(dial ? stripView(a) : keyView(a));
    const image=dataUrl(dial?renderStrip(view):renderKey(view));
    if (lastImage.get(context) === image) continue;
    lastImage.set(context, image);
    if (dial) send({ event: 'setFeedback', context, payload: { canvas: image } });
    else send({ event: 'setImage', context, payload: { image, target: 0 } });
  }
}

function onKeyUp(context, a) {
  const held = heldFor(pressedAt.get(context));
  pressedAt.delete(context);
  if (job) {
    if (held >= LONG_PRESS_MS) cancel(); else send({ event: 'showAlert', context });
    return;
  }
  if(a.action!==KEY){
    const type=a.action.split('.').pop();
    if(type==='firewall'){
      if(a.settings.firewallMode==='reset' && held<2000) return showError('HOLD 2 SEC','Clear filters');
      return start('firewall',a.settings);
    }
    if(type==='privacy') return start('privacy',{});
    if(type==='graph'){
      if(!setupOk) return refreshSetup();
      if(obscura.source!=='monitor') keepMonitor();
      a.row=(a.row||0)+1;
      return renderAll();
    }
    if(type==='dns'){
      const next=L.dnsPress(a.settings,obscura.source==='monitor'?obscura.dns:null,held>=LONG_PRESS_MS);
      return next?start('dns',a.settings,next):undefined;
    }
    if(type==='timer'){
      if(!setupOk) return refreshSetup();
      if(sessions.db.timer){ sessions.stop(); saveSessions(); renderAll(); return; }
      const mode=a.settings.mode||'disconnect';
      if(obscura.source!=='monitor' || obscura.state!=='connected' ||
         !sessions.schedule(mode,Number(a.settings.minutes||30),Date.now()))
        return showError('TIMER','Connect first and set 1-1440 minutes');
      saveSessions();
      if(mode==='pause') start('disconnect',{},{reason:'Pause'});
      return;
    }
    if(type==='instant' || type==='favorite'){
      const exit=type==='instant'?sessions.db.good:favorite(a.settings);
      if(type==='instant' && (!exit || sessions.db.servers[exit]?.until>Date.now())) return start('connect',{privacyMode:true});
      if(!idOK(exit)) return showError('SET EXIT','Enter server in settings');
      if(obscura.exit!==exit) start('connectExit',{},{exit,back:type==='instant',label:{server:exit.replace(/^mullvad-/,'')}});
    }
    return;
  }
  // Short press toggles. A long press finds the fastest exit and connects, or stays in the city if the key says so.
  if (held >= LONG_PRESS_MS && a.settings.holdAction === 'city' && obscura.state === 'connected') { start('connect', a.settings, { sameCity: true }); return; }
  if (held >= LONG_PRESS_MS || obscura.state === 'disconnected' || obscura.state === 'unknown') start('connect', a.settings);
  else start('disconnect', a.settings);
}

function onDial(event, context, a, payload) {
  if(a.action===STATS){
    if(event==='dialRotate'){
      a.selected=((a.selected+payload.ticks)%pageCount+pageCount)%pageCount;
      a.row=0;
    } else if(!job){
      if(!setupOk) { refreshSetup(); return; }
      if(a.selected===5) start('privacy',{});
      else if(a.selected===3 || a.selected===4 || a.selected>=7) a.row=(a.row||0)+1;
      else keepMonitor();
    }
    renderAll();
    return;
  }
  if (event !== 'touchTap' && !job && picker.signature !== JSON.stringify(a.settings)) {
    startRanking(a.settings);
    renderAll();
    return;
  }
  if (event === 'dialRotate') {
    if (!picker.exits.length) { if (!picker.ranking) startRanking(a.settings); return; }
    a.selected = Math.max(0, Math.min(picker.exits.length - 1, (a.selected || 0) + (payload.ticks || 0)));
  } else if (event === 'dialDown') {
    if (job) { cancel(); return; }
    const x = picker.exits[a.selected || 0];
    if (!x) { startRanking(a.settings); return; }
    if (obscura.state === 'connected' && obscura.exit === x.id && !a.settings.profile && !a.settings.separateCountries && !a.settings.strictCountries && !['Abroad','Exclude'].includes(a.settings.bothHops) && !['filter','entry','clear'].includes(a.settings.relayMode)) {
      flash = { until: Date.now() + 2500, view: { mode: 'ok', line1: 'Already on', line2: x.city } };
    } else start('connectExit', a.settings, { exit: x.id, label: x });
  } else if (event === 'touchTap') {
    if (payload.hold) {
      if (!job && obscura.state !== 'disconnected') start('disconnect', a.settings);
    } else if (picker.ranking) {
      try { fs.writeFileSync(PICKER_CANCEL, ''); } catch (_) { /* ignore */ }
    } else startRanking(a.settings);
  }
  renderAll();
}

// Asks GitHub for the latest release at most once a day, or an hour after no answer, and only while a settings page is open.
const RELEASES = 'https://api.github.com/repos/Nimloft/Hopscura/releases/latest';
const VERSION = readJson(path.join(__dirname, '..', 'manifest.json'))?.Version;
let updateCheck = { next: 0, version: null };
function latestVersion() {
  if (!VERSION || Date.now() < updateCheck.next) return Promise.resolve(updateCheck.version);
  updateCheck.next = Date.now() + 3600000;
  return new Promise((resolve) => {
    const req = https.get(RELEASES, { timeout: 8000, headers: { 'User-Agent': 'Hopscura', Accept: 'application/vnd.github+json' } }, (res) => {
      let body = '';
      res.on('data', (d) => { body += d; if (body.length > 1e6) req.destroy(); });
      res.on('error', () => resolve(updateCheck.version));
      res.on('end', () => {
        try {
          const tag = JSON.parse(body).tag_name;
          if (!L.parseVersion(tag)) return;
          updateCheck = { next: Date.now() + 86400000, version: L.isNewer(tag, VERSION) ? L.parseVersion(tag).join('.') : null };
        } catch (_) { /* no release, or no answer */ } finally { resolve(updateCheck.version); }
      });
    });
    req.on('timeout', () => req.destroy());
    req.on('error', () => resolve(updateCheck.version));
    req.on('close', () => resolve(updateCheck.version));
  });
}

// What the settings page shows besides the key's own settings: saved profile names and the shared latency limit.
const saved1 = (name) => { try { return fs.readFileSync(path.join(SETTINGS, name + '.json'), 'utf8').trim().replace(/^"|"$/g, ''); } catch (_) { return ''; } };
function keep(name, value) {
  const file = path.join(SETTINGS, name + '.json'), next = file + '.' + process.pid + '.tmp';
  fs.mkdirSync(SETTINGS, { recursive: true }); fs.writeFileSync(next, String(value)); fs.renameSync(next, file);
}
function sendInspectorData(action, context) {
    const slowLimits = L.slowLimits({ percent: saved1('SlowPercent'), extra: saved1('SlowExtraMs') }) || { percent: 50, extra: 20 };
    let profiles = [];
    try { profiles = fs.readdirSync(path.join(SETTINGS, 'profiles')).filter((f) => f.endsWith('.json')).map((f) => f.slice(0, -5)).filter((n) => /^[a-z0-9_-]{1,32}$/i.test(n)).sort(); } catch (_) { /* none yet */ }
    const baseline = obscura.source === 'monitor' && obscura.state === 'connected' ? obscura.baseline ?? null : null;
    send({ event: 'sendToPropertyInspector', action, context, payload: { profiles, slowLimits, baseline } });
    if (saved1('CheckUpdates') === '0') return;           // Turned off in the app.
    latestVersion().then((update) => { if (update) send({ event: 'sendToPropertyInspector', action, context, payload: { update } }); });
}

ws.on('open', () => {
  send({ event: args.registerEvent, uuid: args.pluginUUID });
  send({ event: 'getGlobalSettings', context: args.pluginUUID });
  log('registered');
});
ws.on('error', (e) => log('socket error', e.code));
ws.on('close', () => process.exit(0));

ws.on('message', (text) => {
  let m;
  try { m = JSON.parse(text); } catch (_) { return; }
  const { event, context, action } = m;
  const payload = m.payload || {};
  switch (event) {
    case 'sendToPlugin': {
      if ((action === KEY || action === DIAL) && payload.listProfiles) {
        sendInspectorData(action, context);
      }
      if (action === KEY && payload.slowLimits) {
        const limits = L.slowLimits(payload.slowLimits);
        if (limits) {
          try { keep('SlowPercent', limits.percent); keep('SlowExtraMs', limits.extra); } catch (e) { log('limits', e.code); }
          sendInspectorData(action, context);
        } else sendInspectorData(action, context);
      }
      break;
    }
    case 'willAppear': {
      const prev = actions.get(context);
      actions.set(context, { action, settings: payload.settings || {}, selected: prev ? prev.selected : 0 });
      lastImage.delete(context);
      // Wait for explicit interaction before probing. A newly placed dial has no profile yet.
      renderAll();
      break;
    }
    case 'willDisappear':
      actions.delete(context);
      lastImage.delete(context);
      break;
    case 'didReceiveSettings': {
      const a = actions.get(context);
      if (a) {
        const before = JSON.stringify(a.settings);
        a.settings = payload.settings || {};
        lastImage.delete(context);
        const after = JSON.stringify(a.settings);
        if (a.action === DIAL && before !== after) { picker.exits = []; picker.error = null; }
        renderAll();
      }
      break;
    }
    case 'didReceiveGlobalSettings':
      animate = payload.settings?.animate !== false;
      renderAll();
      break;
    case 'keyDown':
      pressedAt.set(context, pressTime());
      break;
    case 'keyUp': {
      const a = actions.get(context);
      if (a) onKeyUp(context, a);
      break;
    }
    case 'dialRotate':
    case 'dialDown':
    case 'touchTap': {
      const a = actions.get(context);
      if (a) onDial(event, context, a, payload);
      break;
    }
    default:
      break;
  }
});

// A profile got another name in the app. Keys on other pages follow when they appear, and until then the helper knows the old name.
function followRenames() {
  if (obscura.source !== 'monitor' || !Array.isArray(obscura.renamed)) return;
  for (const [context, a] of actions) {
    const old = String(a.settings.profile || '').trim().toLowerCase();
    if (!old || (a.action !== KEY && a.action !== DIAL)) continue;
    const now = obscura.renamed.find((r) => r && String(r.from).toLowerCase() === old);
    if (!now || !/^[a-z0-9_-]{1,32}$/i.test(now.to)) continue;
    const before = JSON.stringify(a.settings);
    a.settings = { ...a.settings, profile: now.to };
    if (picker.signature === before) picker.signature = JSON.stringify(a.settings);
    send({ event: 'setSettings', context, payload: a.settings });
  }
}

/* ------------------------------------------------------------------ loops */
let polling = false;
let lastStateCheck = 0;
setInterval(() => {
  if (polling) return;
  polling = true;
  (async () => {
    pollJob();
    if (!job && Date.now() - lastStateCheck > 1000) {
      lastStateCheck = Date.now();
      await refreshState();
      followRenames();
      record(obscura);
      if(!job && !pending) automate();
    }
  })().catch((e) => log('poll', e.name, e.code)).finally(() => { polling = false; renderAll(); });
}, 250);

// Eight frames a second, only while something is moving. Stream Deck asks plugins to stay under ten.
setInterval(() => {
  if (!animate || !actions.size || !(job || picker.ranking || obscura.state === 'connecting')) return;
  beat = (beat + 1) % BEATS;
  renderAll();
}, 125);

setInterval(() => { keepMonitor().catch((e) => log('monitor', e.name, e.code)); }, 5000);
setInterval(() => { const now = Date.now(); if (now - tickedAt > 90) stuck = { from: tickedAt, to: now }; tickedAt = now; }, 50);

(async () => {
  const last = readJson(STATUS);
  if (last && last.stage === 'connected') lastConnect = { ...last, at: last.time };
  setupOk = await setupIsCurrent();
  log('setup current:', setupOk);
  keepMonitor();
})();
