'use strict';
// Runs the real plugin process against a stand-in for Stream Deck, and opens its real settings pages in Edge.
// Every program the plugin would start is replaced, so nothing here reaches Obscura, Windows' tasks, the registry or the internet.
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),os=require('node:os'),path=require('node:path');
const {spawn,execFile}=require('node:child_process'),{open,sleep,until,plugin,ID}=require('./streamdeck');
// The real engine, built for this system. DECK_SENT names a file for everything the plugin asked the helper, for hopscura-tests --sent.
const engine=process.env.HOPSCURA_ENGINE||path.join(plugin,'elevated','hopscura-engine.exe');
const temp=fs.mkdtempSync(path.join(os.tmpdir(),'hopscura-deck-'));
// Windows refuses to replace a file while another program reads it.
const replace=(from,to)=>{for(let i=0;;i++){try{return fs.renameSync(from,to)}catch(e){if(i>200)throw e;Atomics.wait(new Int32Array(new SharedArrayBuffer(4)),0,0,5)}}};

// ---- Loaded into the plugin's process before the plugin. Plays Windows, the helper and its monitor.
const HOOK=`
const fs=require('fs'),path=require('path'),cp=require('child_process'),https=require('https'),{EventEmitter}=require('events');
const data=path.join(process.env.LOCALAPPDATA,'Hopscura'),F=n=>path.join(data,n),note=(k,v)=>fs.appendFileSync(process.env.DECK_LOG,JSON.stringify({k,v})+'\\n');
const read=f=>{try{return JSON.parse(fs.readFileSync(f,'utf8'))}catch{return {}}};
let known={};const world=()=>{const w=read(process.env.DECK_WORLD);return known=Object.keys(w).length?w:known};
const vpn={state:'disconnected'};let monitor=false,running=null;
const place=id=>({exit:id,server:id.replace('mullvad-',''),country:id.split('-')[1].toUpperCase(),city:'Test city'});
// A computer that is too busy to run the plugin for a moment.
let stalled=0;setInterval(()=>{const w=world();if(!w.stall||w.stall===stalled)return;stalled=w.stall;note('stall',stalled);Atomics.wait(new Int32Array(new SharedArrayBuffer(4)),0,0,600)},50);
setInterval(()=>{if(!monitor)return;const w=world();
  const s={stage:'monitor',time:Date.now(),sampleAt:Date.now(),ms:vpn.state==='connected'?31:null,health:'ok',relay:'BRU-001',relayCountry:'BE',transport:'QUIC',route:'Match',...vpn,...w.monitor};
  fs.writeFileSync(F('state.tmp'),JSON.stringify(s));try{fs.renameSync(F('state.tmp'),F('state.json'))}catch{/* being read, so next time */}},200);
function helper(){
  const r=read(F('request.json'));fs.rmSync(F('request.json'),{force:true});note('request',r);
  const t=Date.now(),w=world();fs.writeFileSync(F('run.json'),JSON.stringify({pid:process.pid,time:t}));
  const say=s=>{fs.writeFileSync(F('status.json'),JSON.stringify({...s,time:Date.now()}));};
  const end=s=>{clearInterval(running);fs.writeFileSync(F('run.json'),JSON.stringify({pid:process.pid,time:t,done:Date.now()-1600}));say(s)};
  if(w.fail)return setTimeout(()=>end({stage:'error',text:w.fail}),150);
  if(w.slow){say({stage:'connecting',server:'nl-ams-wg-005',city:'Test city'});running=setInterval(()=>{if(fs.existsSync(F('cancel')))end({stage:'cancelled',connected:vpn.state==='connected'})},50);return}
  setTimeout(()=>{
    if(r.action==='disconnect'){for(const k in vpn)delete vpn[k];vpn.state='disconnected';end({stage:'disconnected'})}
    else if(r.action==='connect'||r.action==='connectExit'){Object.assign(vpn,{state:'connected'},place(r.exit||(r.sameCity?'mullvad-nl-ams-wg-007':'mullvad-nl-ams-wg-005')));end({stage:'connected',ms:31,...vpn})}
    else if(r.action==='privacy')end({stage:'leak',connected:true,exit:vpn.exit,mullvad:true,dnsOk:true});
    else if(r.action==='firewall')end({stage:'firewall',enabled:r.mode!=='reset',count:r.mode==='reset'?0:42});
    else if(r.action==='dns')end({stage:'dns',ok:true,mode:r.mode,text:r.mode==='set'?'DNS set to Quad9':'ok'});
    else end({stage:'error',text:'Unexpected '+r.action});
  },150);
}
cp.execFile=(file,argv,options,cb)=>{
  const exe=path.basename(file).toLowerCase(),done=(code,out='')=>setTimeout(()=>cb(code?Object.assign(Error('exit'),{code}):null,out,''),20);
  if(exe==='schtasks.exe'){
    if(argv[0]==='/query')return done(world().installed===false?1:0);
    if(argv[2]==='Hopscura Monitor'){monitor=true;note('monitor',1)}else helper();
    return done(0);
  }
  if(exe==='route.exe')return done(0,'');
  if(exe!=='hopscura-engine.exe'){note('unknown',[file,...argv]);return done(1)}
  if(argv[0]==='--ask-setup'){const ok=!world().refuse;note('setup',ok);
    if(ok){const to=path.join(process.env.ProgramData,'Hopscura');fs.cpSync(process.env.DECK_HELPER,to,{recursive:true});fs.rmSync(path.join(to,'Hopscura.cmd'),{force:true});fs.writeFileSync(process.env.DECK_WORLD,JSON.stringify({...world(),installed:true}))}
    return done(ok?0:1223);}
  if(argv.includes('-RankOnly')){note('rank',argv);const to=argv[argv.indexOf('-ResultFile')+1],w=world();
    if(!w.norank)fs.writeFileSync(to,JSON.stringify({time:Date.now(),exits:['mullvad-nl-ams-wg-005','mullvad-de-fra-wg-001','mullvad-se-sto-wg-001'].map((id,i)=>({id,...place(id),ms:20+i}))}));
    return setTimeout(()=>done(0),200);}
  note('unknown',argv);done(1);
};
cp.spawn=cp.exec=cp.fork=(...a)=>{note('unknown',a.map(String));throw Error('not allowed')};
https.get=()=>{const r=new EventEmitter();r.destroy=()=>{};note('web',1);setImmediate(()=>{r.emit('error',Error('offline'));r.emit('close')});return r};
`;
// A copy of the plugin with a stand-in for the helper's program, which is only in the packed one.
const copy=path.join(temp,'plugin');fs.cpSync(plugin,copy,{recursive:true});fs.rmSync(path.join(copy,'elevated'),{recursive:true});fs.mkdirSync(path.join(copy,'elevated'));
fs.writeFileSync(path.join(copy,'elevated','hopscura-engine.exe'),'engine');fs.writeFileSync(path.join(copy,'elevated','version.txt'),'Helper version: 0.0.1\n');
const hook=path.join(temp,'hook.js');fs.writeFileSync(hook,HOOK);

async function deck(name,world={},installed=true){
  const home=path.join(temp,name);
  const worldFile=path.join(home,'world.json'),logFile=path.join(home,'log'),program=path.join(home,'ProgramData');
  fs.mkdirSync(path.join(home,'local'),{recursive:true});fs.mkdirSync(program);fs.writeFileSync(logFile,'');
  if(installed)fs.cpSync(path.join(copy,'elevated'),path.join(program,'Hopscura'),{recursive:true});
  if(world.old)fs.writeFileSync(path.join(program,'Hopscura','Hopscura.cmd'),'');
  const kept=path.join(home,'local','Hopscura','settings');fs.mkdirSync(path.join(kept,'profiles'),{recursive:true});for(const [n,v] of Object.entries({SlowPercent:'60',SlowExtraMs:'25',CheckUpdates:'0','profiles/Travel':'{}','profiles/Work':'{}'}))fs.writeFileSync(path.join(kept,n+'.json'),v);
  let now={installed,...world};const put=()=>{fs.writeFileSync(worldFile+'.tmp',JSON.stringify(now));replace(worldFile+'.tmp',worldFile)};put();
  const d=await open(name,['--require',hook],{LOCALAPPDATA:path.join(home,'local'),ProgramData:program,DECK_WORLD:worldFile,DECK_LOG:logFile,DECK_HELPER:path.join(copy,'elevated'),DECK_PLUGIN:copy});
  d.world=w=>{now={...now,installed:true,...w};put()};
  d.log=k=>fs.readFileSync(logFile,'utf8').split('\n').filter(Boolean).map(l=>JSON.parse(l)).filter(l=>!k||l.k===k).map(l=>l.v);
  // What the helper is asked, then the result has to be on the key.
  d.asks=async(act,want,why)=>{const n=d.log('request').length;await act();
    const r=await until(()=>d.log('request')[n],()=>`${name}: a request (${why||JSON.stringify(want)}). Keys: ${JSON.stringify([...d.pictures])}`);
    for(const k in want)assert.deepEqual(r[k],want[k],`${name}: ${k} in ${JSON.stringify(r)}`);
    await sleep(1500);return r};
  d.quiet=async(act,why)=>{const n=d.log('request').length;await act();await sleep(700);assert.equal(d.log('request').length,n,name+': '+why)};
  d.close=async()=>{
    assert.deepEqual(d.log('unknown'),[],name+' started something unexpected');
    assert.doesNotMatch(d.printed,/poll|mullvad-|Travel|SECRET/,name+' printed: '+d.printed);
    assert.equal(await d.end(),0,name+': the plugin ends with Stream Deck. '+d.printed);
  };
  return d;
}

const requests=[],ranks=[];
async function run(name,world,installed,act){const d=await deck(name,world,installed);
  try{await act(d);await d.close()}finally{d.kill();requests.push(...d.log('request'));ranks.push(...d.log('rank'))}}

const parts={
  'the Fastest exit key':d=>run('exit',{},true,async d=>{
    await d.add('k','connect',{showExit:true});await until(()=>d.log('monitor').length,'the monitor starts');await sleep(1300);
    await d.asks(()=>d.press('k'),{action:'connect',method:'fastest',where:'International'});await d.shows('k',/NL.*31|31.*NL/);
    await d.asks(()=>d.press('k'),{action:'disconnect'});
    await d.asks(()=>d.press('k',800),{action:'connect',sameCity:undefined});
    d.settings('k',{holdAction:'city',showRoute:true});await d.shows('k',/BE→NL QUIC/);
    await d.asks(()=>d.press('k',800),{action:'connect',sameCity:true});
    // Held while the plugin could not run for a moment: still a hold, which connects. A short press would disconnect.
    for(let i=1;i<=2;i++){d.world({stall:i});await until(()=>d.log('stall').includes(i),'the plugin stalls');await d.asks(()=>d.press('k',800),{action:'connect'},'a hold during a stall');}
    // Cancelled while it works, and a failure.
    d.world({slow:true});const n=d.log('request').length;await d.press('k',800);await until(()=>d.log('request').length>n,'the slow job');await sleep(400);await d.press('k',800);await d.shows('k',/CANCELLED/);
    d.world({slow:false,fail:'SECRET reason'});await sleep(300);await d.press('k',800);await d.shows('k',/FAILED/);d.world({fail:''});await sleep(300);
    await d.press('k',30);await sleep(1500);
    // Every kind of setting.
    for(const [s,want] of [
      [{where:'Local',method:'compare',speed:'quick'},{where:'Local',method:'compare',samples:3}],
      [{where:'Countries',countries:'de, nl',exclude:'us',excludeHosts:'datacamp; m247',ownedOnly:true},{countries:'DE,NL',exclude:'US',excludeHosts:'DataPacket,m247',ownedOnly:true}],
      [{bothHops:'Abroad',separateCountries:true,strictCountries:true,privacyMode:true,avoidCountries:'fr'},{bothHops:'Abroad',avoidCountries:'FR',separateCountries:true,strictCountries:true,privacyMode:true}],
      [{bothHops:'Exclude',avoidCountries:'FR',method:'test'},{bothHops:'Exclude',method:'test'}],
      [{relayMode:'entry',entryServer:'bru-001'},{entryServer:'BRU-001'}],[{relayMode:'filter',relayCountries:'be',excludeRelays:'gb'},{relayCountries:'BE',excludeRelays:'GB'}],[{relayMode:'clear'},{clearRelayFilter:true}]]){
      d.settings('k',s);await d.asks(()=>d.press('k',800),{action:'connect',...want});}
    d.settings('k',{where:'Countries',countries:''});await d.quiet(()=>d.press('k',800),'connected without countries');await d.shows('k',/CHECK/);
  }),
  'renamed profiles':d=>run('rename',{},true,async d=>{
    await d.add('a','connect',{profile:'Travel',showExit:false});await d.add('b','connect',{profile:'Work'});await d.add('p','picker',{profile:'travel'});await sleep(1300);
    await d.asks(()=>d.press('a',800),{profile:'Travel'});d.dial('p','touchTap');await d.shows('p',/travel.*NL/i);
    d.world({monitor:{renamed:[{from:'Travel',to:'Trip'}]}});
    await until(()=>d.keys.get('a').settings.profile==='Trip'&&d.keys.get('p').settings.profile==='Trip','the keys take the new name');
    assert.deepEqual(d.keys.get('a').settings,{profile:'Trip',showExit:false});await d.shows('p',/Trip.*NL/);
    await d.asks(()=>d.press('a',800),{profile:'Trip'});
    await d.asks(()=>d.dial('p','dialDown'),{action:'connectExit',profile:'Trip'});
    // A page opened later, and one save for each key.
    await d.add('later','connect',{profile:'Travel'});await until(()=>d.keys.get('later').settings.profile==='Trip','a key on another page');await sleep(1500);
    assert.deepEqual([...d.keys.values()].map(k=>k.saves||0),[1,0,1,1]);assert.equal(d.keys.get('b').settings.profile,'Work');
    // And back.
    d.world({monitor:{renamed:[{from:'Trip',to:'Travel'}]}});await until(()=>[...d.keys.values()].filter(k=>k.settings.profile==='Travel').length===3,'the first name again');
  }),
  'the other keys':d=>run('utility',{monitor:{dns:{provider:'nextdns',name:'NextDNS',encrypted:true,health:'ok'}}},true,async d=>{
    for(const [t,s] of Object.entries({favorite:{server:'nl-ams-wg-006'},instant:{},privacy:{},firewall:{},timer:{mode:'disconnect',minutes:'30'},dns:{},graph:{}}))await d.add(t,t,s);await sleep(1300);
    await d.shows('dns',/NextDNS/);await d.press('timer');await d.shows('timer',/TIMER/);
    await d.asks(()=>d.press('instant'),{action:'connect',privacyMode:true},'instant without a good exit');
    await d.asks(()=>d.press('favorite'),{action:'connectExit',exit:'mullvad-nl-ams-wg-006'});await d.quiet(()=>d.press('favorite'),'connected again to the exit in use');
    const g=d.show('graph');await d.press('graph');await until(()=>d.show('graph')!==g,()=>'the graph key changes from '+g);
    d.settings('favorite',{server:''});await d.quiet(()=>d.press('favorite'),'a favourite without a server');await d.shows('favorite',/SET EXIT/);
    await d.asks(()=>d.press('privacy'),{action:'privacy'});await d.shows('privacy',/CHECKED/);
    // Checked right after connecting, before the monitor has seen the new exit. The result counts, and stays once it has.
    const late=place=>d.world({monitor:{dns:{provider:'nextdns',name:'NextDNS',encrypted:true,health:'ok'},...place}});
    late({exit:'mullvad-nl-ams-wg-006',server:'nl-ams-wg-006'});await sleep(7500);d.settings('favorite',{server:'de-fra-wg-001'});
    await d.asks(()=>d.press('favorite'),{exit:'mullvad-de-fra-wg-001'});await d.asks(()=>d.press('privacy'),{action:'privacy'});await d.shows('privacy',/CHECKED/,1500);
    late({});await sleep(8500);assert.doesNotMatch(d.show('privacy'),/Not checked/);
    d.settings('favorite',{server:'nl-ams-wg-006'});await d.asks(()=>d.press('favorite'),{exit:'mullvad-nl-ams-wg-006'});await d.shows('privacy',/Not checked/);
    await d.asks(()=>d.press('firewall'),{action:'firewall',mode:'inspect'});await d.shows('firewall',/42 IPs/);
    d.settings('firewall',{firewallMode:'refresh'});await d.asks(()=>d.press('firewall'),{mode:'refresh'});
    d.settings('firewall',{firewallMode:'reset'});await d.quiet(()=>d.press('firewall'),'a short press restored the defaults');await d.shows('firewall',/HOLD 2 SEC/);
    await d.asks(()=>d.press('firewall',2800),{mode:'reset'});
    await d.asks(()=>d.press('dns'),{action:'dns',mode:'pause',minutes:5});
    d.world({monitor:{dns:{provider:'nextdns',name:'NextDNS',health:'paused',pausedUntil:Date.now()+300000}}});await sleep(1500);await d.asks(()=>d.press('dns'),{mode:'resume'});
    d.world({monitor:{dns:{provider:'nextdns',name:'NextDNS',health:'ok'}}});d.settings('dns',{dnsAction:'set',dnsProvider:'quad9'});await sleep(1500);await d.asks(()=>d.press('dns'),{mode:'set',provider:'quad9'});
    await sleep(3500);await d.press('timer');await d.shows('timer',/29:|30:|29m|30m/);await d.press('timer');await sleep(600);assert.doesNotMatch(d.show('timer'),/29:|29m/);
    d.settings('timer',{mode:'pause',minutes:'15'});await d.asks(()=>d.press('timer'),{action:'disconnect'},'pause');await d.shows('timer',/14:|15:|14m|15m/);await d.press('timer');
  }),
  'both dials':d=>run('dials',{},true,async d=>{
    await d.add('s','stats');await d.add('p','picker');await sleep(1300);
    d.dial('p','touchTap');await d.shows('p',/005|NL/);d.dial('p','dialRotate',{ticks:1});await sleep(200);
    await d.asks(()=>d.dial('p','dialDown'),{action:'connectExit',exit:'mullvad-de-fra-wg-001'});
    await d.quiet(()=>d.dial('p','dialDown'),'the exit in use again');d.dial('p','dialRotate',{ticks:9});await sleep(2700);
    await d.asks(()=>d.dial('p','dialDown'),{exit:'mullvad-se-sto-wg-001'});
    // Every page, with a press on it. The result of a check covers the page for a few seconds.
    for(let i=1;i<=9;i++){await d.shows('s',new RegExp(i+'/9'),15000);d.dial('s','dialDown');if(i===6){await until(()=>d.log('request').at(-1).action==='privacy','the privacy check');await d.shows('s',/CHECKED/)}d.dial('s','dialRotate',{ticks:1})}
    await d.shows('s',/1\/9/,15000);await d.asks(()=>d.dial('p','touchTap',{hold:true}),{action:'disconnect'});
    d.world({norank:true});await sleep(200);d.dial('p','touchTap');await d.shows('p',/NO LIST/);
  }),
  'setup, and refusing it':async()=>{await Promise.all([run('setup',{},false,async d=>{await d.add('k','connect');await sleep(600);await d.asks(()=>d.press('k'),{action:'connect'});assert.deepEqual(d.log('setup'),[true]);await d.shows('k',/NL/)}),
    // A version before 1.6.0 put its own helper back. The new program is still there, but Windows runs the old one.
    run('old helper',{old:true},true,async d=>{await d.add('k','connect');await sleep(600);await d.asks(()=>d.press('k'),{action:'connect'});assert.deepEqual(d.log('setup'),[true])}),
    run('refuse',{refuse:true},false,async d=>{await d.add('k','connect');await sleep(600);await d.quiet(()=>d.press('k'),'a request without setup');await d.shows('k',/FAILED/);assert.deepEqual(d.log('setup'),[false])})])},
};
const edge=['ProgramFiles(x86)','ProgramFiles'].map(v=>path.join(process.env[v]||'','Microsoft/Edge/Application/msedge.exe')).find(f=>fs.existsSync(f));
// Edge with one settings page. "page" runs code in it.
async function browser(name,act){
  const dir=path.join(temp,'edge-'+name),p=spawn(edge,['--headless=new','--disable-gpu','--no-first-run','--disable-extensions','--remote-debugging-port=0','--user-data-dir='+dir,'about:blank'],{stdio:'ignore'});
  try{
    const port=await until(()=>{try{return fs.readFileSync(path.join(dir,'DevToolsActivePort'),'utf8').split('\n')[0]}catch{return 0}},'Edge starts',20000);
    const tab=await until(async()=>{try{return (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find(t=>t.type==='page')}catch{return null}},'a page in Edge');
    const s=new WebSocket(tab.webSocketDebuggerUrl);await new Promise(r=>s.onopen=r);let n=0;const waits=new Map(),wrong=[];
    s.onmessage=e=>{const m=JSON.parse(e.data);if(m.method==='Runtime.exceptionThrown')wrong.push(m.params.exceptionDetails.exception?.description);waits.get(m.id)?.(m.result);waits.delete(m.id)};
    const call=(method,params={})=>new Promise(r=>{waits.set(++n,r);s.send(JSON.stringify({id:n,method,params}))});
    const page=async code=>{const r=await call('Runtime.evaluate',{expression:code,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception.description);return r.result.value};
    await call('Runtime.enable');await call('Page.enable');
    page.open=async(d,id,file)=>{await call('Page.navigate',{url:'file:///'+path.join(plugin,'ui',file).replace(/\\/g,'/')});await until(()=>page('document.readyState==="complete"&&typeof connectElgatoStreamDeckSocket==="function"'),'the page loads');
      const k=d.keys.get(id);await page(`connectElgatoStreamDeckSocket(${d.port},${JSON.stringify(id)},'registerPropertyInspector','{}',${JSON.stringify(JSON.stringify({action:ID+k.type,payload:{settings:k.settings,controller:k.type==='picker'?'Encoder':'Keypad'}}))})`);await until(()=>d.pages.has(id),'the page registers')};
    page.set=(id,value)=>page(`(()=>{const e=document.getElementById('${id}');if(!e||e.disabled)throw Error('${id} cannot be used');if(e.type==='checkbox')e.checked=${JSON.stringify(value)};else e.value=${JSON.stringify(value)};if(e.type!=='checkbox'&&e.value!==String(${JSON.stringify(value)}))throw Error('${id} has no ${value}');e.dispatchEvent(new Event('change',{bubbles:true}))})()`);
    await act(page);assert.deepEqual(wrong,[],'errors in the settings page');s.close();
  }finally{const gone=new Promise(r=>p.on('exit',r));p.kill();await Promise.race([gone,sleep(4000)])}
}
if(edge&&typeof WebSocket==='function')parts['the settings pages in Edge']=()=>run('pages',{},true,async d=>{
  await d.add('k','connect');await d.add('p','picker');for(const t of ['favorite','timer','firewall','dns'])await d.add(t,t);await sleep(1300);
  await browser('pages',async page=>{
    await page.open(d,'k','pi.html');await until(()=>page('document.getElementById("profiles").children.length===2&&slowLevel.value==="1"&&!slowLevel.disabled'),'profiles and the limit arrive');
    const all={bothHops:'Exclude',avoidCountries:'FR',method:'compare',slowAction:'switch',holdAction:'city',relayMode:'entry',entryServer:'BRU-001',where:'Countries',countries:'DE,NL',exclude:'US',speed:'quick',excludeHosts:'DataPacket',separateCountries:true,strictCountries:true,ownedOnly:true,privacyMode:true,showRoute:true,recover:true,showExit:false,relayCountries:'BE',excludeRelays:'GB'};
    for(const [id,v] of Object.entries(all))await page.set(id,v);
    await until(()=>Object.entries(all).every(([k,v])=>d.keys.get('k').settings[k]===v),()=>'every setting is saved: '+JSON.stringify(d.keys.get('k').settings));
    await d.asks(()=>d.press('k',800),{action:'connect',bothHops:'Exclude',method:'compare',ownedOnly:true},'with what the page saved');
    // A rename while the page is open: it shows the new name, and a later change does not bring the old one back.
    await page.set('profile','Travel');await until(()=>d.keys.get('k').settings.profile==='Travel','the profile is saved');
    d.world({monitor:{renamed:[{from:'Travel',to:'Trip'}]}});await until(()=>page('document.getElementById("profile").value==="Trip"'),'the open page shows the new name');
    await page.set('showExit',true);await until(()=>d.keys.get('k').settings.showExit===true,'a later change');assert.equal(d.keys.get('k').settings.profile,'Trip');
    await page.set('slowLevel','2');await until(()=>fs.readFileSync(path.join(temp,d.name,'local','Hopscura','settings','SlowPercent.json'),'utf8')==='100','the shared limit');
    await until(()=>page('!animate.disabled'),'the animation box');await page.set('animate',false);await until(()=>d.shared.animate===false,'animation off');
    await page.open(d,'p','pi.html');await page.set('where','Local');await until(()=>d.keys.get('p').settings.where==='Local','the dial saves');assert.ok(await page('[...document.querySelectorAll(".keyOnly")].every(e=>e.classList.contains("hidden"))'));
    for(const [id,want] of Object.entries({favorite:{server:'de-fra-wg-001'},timer:{mode:'pause',minutes:'45'},firewall:{firewallMode:'refresh'},dns:{dnsAction:'set',dnsProvider:'adguard',dnsMinutes:'9'}})){
      await page.open(d,id,'utility.html');for(const [k,v] of Object.entries(want))await page.set(k,v);
      await until(()=>Object.entries(want).every(([k,v])=>d.keys.get(id).settings[k]===v),()=>id+' saves '+JSON.stringify(d.keys.get(id).settings));}
    await d.asks(()=>d.press('dns'),{mode:'set',provider:'adguard'});await d.asks(()=>d.press('favorite'),{exit:'mullvad-de-fra-wg-001'});
  });
});

test('the plugin as a real process',{timeout:170000,concurrency:true},async t=>{
  try{
    await Promise.all(Object.entries(parts).map(([name,act])=>t.test(name,act)));
    await t.test('the engine takes every ranking',{skip:!fs.existsSync(engine)&&'hopscura-engine is not built'},async()=>{
      const all=[...new Set(ranks.map(r=>JSON.stringify(r)))].map(r=>JSON.parse(r));fs.writeFileSync(process.env.DECK_SENT||path.join(temp,'sent.txt'),[...new Set(requests.map(r=>JSON.stringify(r)))].join('\n'));
      assert.ok(requests.length>=20&&all.length>=2,requests.length+' requests, '+all.length+' rankings');
      // GitHub's Windows computers run this as administrator, and then the engine ignores HOPSCURA_HOME.
      const own=process.env.GITHUB_ACTIONS&&process.platform==='win32'?[path.join(process.env.LOCALAPPDATA,'Hopscura')]:[];
      await Promise.all(all.map((r,i)=>new Promise((good,bad)=>{const home=path.join(temp,'rank'+i);for(const at of [home,...own]){fs.mkdirSync(path.join(at,'settings','profiles'),{recursive:true});for(const n of ['Travel','Work'])fs.writeFileSync(path.join(at,'settings','profiles',n+'.json'),'{"where":"Abroad","countries":"","exclude":"FR","relay":{"only":"","exclude":"FR"},"privacy":true}');}const a=r.map(x=>/\.json$|picker-cancel$/.test(x)?path.join(home,path.basename(x)):x);
        execFile(engine,a,{timeout:60000,env:{...process.env,HOPSCURA_HOME:home,HOPSCURA_NOIMPORT:'1'}},(e,out,err)=>{let st={};try{st=JSON.parse(fs.readFileSync(path.join(home,'picker-status.json')))}catch{}
          const said=out+err+(st.text||'');/unknown|needs a value|must be one of|takes a number/i.test(said)||!st.stage?bad(Error(a.join(' ')+': '+said.slice(0,300))):good()})})));
    });
  }finally{for(let i=0;i<20;i++){try{fs.rmSync(temp,{recursive:true,force:true});break}catch{await sleep(250)}}}
});
