'use strict';
// Runs the real plugin process against a stand-in for Stream Deck, and opens its real settings pages in Edge.
// Every program the plugin would start is replaced, so nothing here reaches Obscura, Windows' tasks, the registry or the internet.
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),os=require('node:os'),path=require('node:path');
const http=require('node:http'),crypto=require('node:crypto'),{spawn,execFile}=require('node:child_process');
const root=path.resolve(__dirname,'..'),plugin=path.join(root,'com.nimloft.obscura.sdPlugin'),ID='com.nimloft.obscura.';
const temp=fs.mkdtempSync(path.join(os.tmpdir(),'hopscura-deck-'));
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
// Windows refuses to replace a file while another program reads it.
const replace=(from,to)=>{for(let i=0;;i++){try{return fs.renameSync(from,to)}catch(e){if(i>200)throw e;Atomics.wait(new Int32Array(new SharedArrayBuffer(4)),0,0,5)}}};
async function until(test,what,ms=9000){const end=Date.now()+ms;for(;;){const v=await test();if(v)return v;if(Date.now()>end)throw Error('Waited for: '+(typeof what==='function'?what():what));await sleep(40)}}

// ---- Loaded into the plugin's process before the plugin. Plays Windows, the helper and its monitor.
const HOOK=`
const fs=require('fs'),path=require('path'),cp=require('child_process'),https=require('https'),{EventEmitter}=require('events');
const data=path.join(process.env.LOCALAPPDATA,'Hopscura'),F=n=>path.join(data,n),note=(k,v)=>fs.appendFileSync(process.env.DECK_LOG,JSON.stringify({k,v})+'\\n');
const read=f=>{try{return JSON.parse(fs.readFileSync(f,'utf8'))}catch{return {}}};
let known={};const world=()=>{const w=read(process.env.DECK_WORLD);return known=Object.keys(w).length?w:known};
const vpn={state:'disconnected'};let monitor=false,running=null;
const place=id=>({exit:id,server:id.replace('mullvad-',''),country:id.split('-')[1].toUpperCase(),city:'Test city'});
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
  const at=argv.indexOf('-EncodedCommand');if(exe!=='powershell.exe'||at<0){note('unknown',[file,...argv]);return done(1)}
  const script=Buffer.from(argv[at+1],'base64').toString('utf16le');
  if(script.includes('setup.ps1')){const ok=!world().refuse;note('setup',ok);
    if(ok){const to=path.join(process.env.ProgramData,'Hopscura');fs.cpSync(process.env.DECK_HELPER,to,{recursive:true});fs.writeFileSync(process.env.DECK_WORLD,JSON.stringify({...world(),installed:true}))}
    return done(ok?0:1223);}
  if(script.includes('-RankOnly')){note('rank',script);const to=/-ResultFile '([^']+)'/.exec(script)[1],w=world();
    if(!w.norank)fs.writeFileSync(to,JSON.stringify({time:Date.now(),exits:['mullvad-nl-ams-wg-005','mullvad-de-fra-wg-001','mullvad-se-sto-wg-001'].map((id,i)=>({id,...place(id),ms:20+i}))}));
    return setTimeout(()=>done(0),200);}
  if(script.includes('SlowPercent')){note('registry',script);return done(0,'limits=60,25\\r\\nupdates=0\\r\\nTravel\\r\\nWork\\r\\n')}
  note('unknown',script);done(1);
};
cp.spawn=cp.exec=cp.fork=(...a)=>{note('unknown',a.map(String));throw Error('not allowed')};
https.get=()=>{const r=new EventEmitter();r.destroy=()=>{};note('web',1);setImmediate(()=>{r.emit('error',Error('offline'));r.emit('close')});return r};
`;
const hook=path.join(temp,'hook.js');fs.writeFileSync(hook,HOOK);

// ---- Stream Deck: keeps the settings, and passes messages between the plugin and an open settings page.
function frames(sock,got){let buf=Buffer.alloc(0);sock.on('error',()=>{});sock.on('data',d=>{buf=Buffer.concat([buf,d]);for(;;){
  if(buf.length<2)return;let n=buf[1]&127,at=2;if(n===126){if(buf.length<4)return;n=buf.readUInt16BE(2);at=4}else if(n===127){if(buf.length<10)return;n=Number(buf.readBigUInt64BE(2));at=10}
  const mask=buf.subarray(at,at+4);at+=4;if(buf.length<at+n)return;const op=buf[0]&15,body=Buffer.from(buf.subarray(at,at+n).map((v,i)=>v^mask[i&3]));buf=buf.subarray(at+n);
  if(op===8){sock.end();return}if(op===1)got(JSON.parse(body))}})}
function write(sock,o){const b=Buffer.from(JSON.stringify(o)),h=b.length<126?Buffer.from([129,b.length]):Buffer.from([129,126,b.length>>8,b.length&255]);sock.write(Buffer.concat([h,b]))}
async function deck(name,world={},installed=true){
  const home=path.join(temp,name),d={name,seen:[],keys:new Map(),shared:{},pages:new Map(),pictures:new Map()};
  const worldFile=path.join(home,'world.json'),logFile=path.join(home,'log'),program=path.join(home,'ProgramData');
  fs.mkdirSync(path.join(home,'local'),{recursive:true});fs.mkdirSync(program);fs.writeFileSync(logFile,'');
  if(installed)fs.cpSync(path.join(plugin,'elevated'),path.join(program,'Hopscura'),{recursive:true});
  let now={installed,...world};const put=()=>{fs.writeFileSync(worldFile+'.tmp',JSON.stringify(now));replace(worldFile+'.tmp',worldFile)};put();
  d.world=w=>{now={...now,installed:true,...w};put()};
  d.log=k=>fs.readFileSync(logFile,'utf8').split('\n').filter(Boolean).map(l=>JSON.parse(l)).filter(l=>!k||l.k===k).map(l=>l.v);
  const server=http.createServer(),socks=new Set();
  const toPlugin=o=>write(d.plugin,o),about=(event,id)=>({event,context:id,action:ID+d.keys.get(id).type,payload:{settings:d.keys.get(id).settings}});
  server.on('upgrade',(req,sock)=>{socks.add(sock);
    sock.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: '+crypto.createHash('sha1').update(req.headers['sec-websocket-key']+'258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64')+'\r\n\r\n');
    let page=null;
    frames(sock,m=>{
      if(m.event==='registerPlugin'){assert.equal(m.uuid,'PLUGIN');d.plugin=sock;return}
      if(m.event==='registerPropertyInspector'){page=m.uuid;d.pages.set(page,sock);return}
      const id=page||m.context,key=d.keys.get(id);
      if(m.event==='getGlobalSettings')write(sock,{event:'didReceiveGlobalSettings',payload:{settings:d.shared}});
      else if(m.event==='setGlobalSettings'){d.shared=m.payload;toPlugin({event:'didReceiveGlobalSettings',payload:{settings:d.shared}})}
      else if(m.event==='setSettings'){key.settings=m.payload;key.saves=(key.saves||0)+1;const other=page?d.plugin:d.pages.get(id);if(other)write(other,about('didReceiveSettings',id))}
      else if(m.event==='getSettings')write(sock,about('didReceiveSettings',id));
      else if(m.event==='sendToPlugin')toPlugin({event:m.event,context:id,action:m.action,payload:m.payload});
      else if(m.event==='sendToPropertyInspector'){const p=d.pages.get(id);if(p)write(p,m)}
      else if(m.event==='setImage'||m.event==='setFeedback'){const svg=Buffer.from((m.payload.image||m.payload.canvas).split(',')[1],'base64').toString();assert.match(svg,/^<svg[\s\S]*<\/svg>$/);assert.doesNotMatch(svg,/undefined|NaN|\[object/);d.pictures.set(id,svg.replace(/<title>.*?<\/title>/g,'').replace(/<[^>]+>/g,' ').replace(/\s+/g,' ').trim())}
      else d.seen.push(m);
    });
    sock.on('close',()=>{socks.delete(sock);if(page&&d.pages.get(page)===sock)d.pages.delete(page)});
  });
  await new Promise(r=>server.listen(0,'127.0.0.1',r));d.port=server.address().port;
  d.process=spawn(process.env.DECK_NODE||process.execPath,['--require',hook,path.join(plugin,'bin','plugin.js'),'-port',d.port,'-pluginUUID','PLUGIN','-registerEvent','registerPlugin','-info','{}'],
    {env:{...process.env,LOCALAPPDATA:path.join(home,'local'),ProgramData:program,DECK_WORLD:worldFile,DECK_LOG:logFile,DECK_HELPER:path.join(plugin,'elevated')},stdio:['ignore','pipe','pipe']});
  d.printed='';for(const s of [d.process.stdout,d.process.stderr])s.on('data',b=>d.printed+=b);
  const over=new Promise(r=>d.process.on('exit',code=>{d.ended=true;r(code)}));
  await until(()=>d.plugin,()=>name+': the plugin registers. It printed: '+d.printed);
  d.show=id=>d.pictures.get(id)||'';
  d.shows=(id,what,ms)=>until(()=>what.test(d.show(id)),()=>`${name}: ${id} shows ${what}, but it is "${d.show(id)}"`,ms);
  d.add=async(id,type,settings={})=>{d.keys.set(id,{type,settings});toPlugin(about('willAppear',id));await until(()=>d.pictures.has(id),name+': a picture for '+id)};
  d.hide=id=>{toPlugin(about('willDisappear',id));d.keys.delete(id);d.pictures.delete(id)};
  d.settings=(id,settings)=>{d.keys.get(id).settings=settings;toPlugin(about('didReceiveSettings',id))};
  d.press=async(id,hold=30)=>{toPlugin(about('keyDown',id));await sleep(hold);toPlugin(about('keyUp',id))};
  d.dial=(id,event,payload={})=>{const m=about(event,id);Object.assign(m.payload,payload);toPlugin(m)};
  // What the helper is asked, then the result has to be on the key.
  d.asks=async(act,want,why)=>{const n=d.log('request').length;await act();
    const r=await until(()=>d.log('request')[n],()=>`${name}: a request (${why||JSON.stringify(want)}). Keys: ${JSON.stringify([...d.pictures])}`);
    for(const k in want)assert.deepEqual(r[k],want[k],`${name}: ${k} in ${JSON.stringify(r)}`);
    await sleep(1500);return r};
  d.quiet=async(act,why)=>{const n=d.log('request').length;await act();await sleep(700);assert.equal(d.log('request').length,n,name+': '+why)};
  d.close=async()=>{
    assert.deepEqual(d.log('unknown'),[],name+' started something unexpected');
    assert.doesNotMatch(d.printed,/poll|mullvad-|Travel|SECRET/,name+' printed: '+d.printed);
    for(const s of socks)s.destroy();server.close();
    const code=await Promise.race([over,sleep(5000).then(()=>'still running')]);if(!d.ended)d.process.kill();
    assert.equal(code,0,name+': the plugin ends with Stream Deck. '+d.printed);
  };
  d.kill=()=>{if(!d.ended)d.process.kill();for(const s of socks)s.destroy();server.close()};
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
    // Cancelled while it works, and a failure.
    d.world({slow:true});const n=d.log('request').length;await d.press('k',800);await until(()=>d.log('request').length>n,'the slow job');await sleep(400);await d.press('k',800);await d.shows('k',/CANCELLED/);
    d.world({slow:false,fail:'SECRET reason'});await sleep(300);await d.press('k',800);await d.shows('k',/FAILED/);d.world({fail:''});await sleep(300);
    await d.press('k',30);await sleep(1500);
    // Every kind of setting.
    for(const [s,want] of [
      [{where:'Local',method:'compare',speed:'quick'},{where:'Local',method:'compare',samples:3}],
      [{where:'Countries',countries:'de, nl',exclude:'us',excludeHosts:'datacamp; m247',ownedOnly:true,ramOnly:true},{countries:'DE,NL',exclude:'US',excludeHosts:'DataPacket,m247',ownedOnly:true,ramOnly:true}],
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
    await page.open(d,'k','pi.html');await until(()=>page('document.getElementById("profiles").children.length===2&&slowPercent.value==="60"'),'profiles and the limit arrive');
    const all={bothHops:'Exclude',avoidCountries:'FR',method:'compare',slowAction:'switch',holdAction:'city',relayMode:'entry',entryServer:'BRU-001',where:'Countries',countries:'DE,NL',exclude:'US',speed:'quick',excludeHosts:'DataPacket',separateCountries:true,strictCountries:true,ownedOnly:true,ramOnly:true,privacyMode:true,showRoute:true,recover:true,showExit:false,relayCountries:'BE',excludeRelays:'GB'};
    for(const [id,v] of Object.entries(all))await page.set(id,v);
    await until(()=>Object.entries(all).every(([k,v])=>d.keys.get('k').settings[k]===v),()=>'every setting is saved: '+JSON.stringify(d.keys.get('k').settings));
    await d.asks(()=>d.press('k',800),{action:'connect',bothHops:'Exclude',method:'compare',ownedOnly:true,ramOnly:true},'with what the page saved');
    // A rename while the page is open: it shows the new name, and a later change does not bring the old one back.
    await page.set('profile','Travel');await until(()=>d.keys.get('k').settings.profile==='Travel','the profile is saved');
    d.world({monitor:{renamed:[{from:'Travel',to:'Trip'}]}});await until(()=>page('document.getElementById("profile").value==="Trip"'),'the open page shows the new name');
    await page.set('showExit',true);await until(()=>d.keys.get('k').settings.showExit===true,'a later change');assert.equal(d.keys.get('k').settings.profile,'Trip');
    await page.set('slowPercent','80');await until(()=>d.log('registry').some(s=>/SlowPercent '80'/.test(s)),'the shared limit');
    await until(()=>page('!animate.disabled'),'the animation box');await page.set('animate',false);await until(()=>d.shared.animate===false,'animation off');
    await page.open(d,'p','pi.html');await page.set('where','Local');await until(()=>d.keys.get('p').settings.where==='Local','the dial saves');assert.ok(await page('[...document.querySelectorAll(".keyOnly")].every(e=>e.classList.contains("hidden"))'));
    for(const [id,want] of Object.entries({favorite:{server:'de-fra-wg-001'},timer:{mode:'pause',minutes:'45'},firewall:{firewallMode:'refresh'},dns:{dnsAction:'set',dnsProvider:'adguard',dnsMinutes:'9'}})){
      await page.open(d,id,'utility.html');for(const [k,v] of Object.entries(want))await page.set(k,v);
      await until(()=>Object.entries(want).every(([k,v])=>d.keys.get(id).settings[k]===v),()=>id+' saves '+JSON.stringify(d.keys.get(id).settings));}
    await d.asks(()=>d.press('dns'),{mode:'set',provider:'adguard'});await d.asks(()=>d.press('favorite'),{exit:'mullvad-de-fra-wg-001'});
  });
});

// ---- The real run.ps1 has to accept everything the plugin sent, with the engine replaced by one that only takes its options.
const ACCEPT=`$ErrorActionPreference='Stop'; $here=$env:DECK_HELPER; $data="$env:LOCALAPPDATA\\Hopscura"; $null=New-Item -ItemType Directory -Force $data
$engine=[scriptblock]::Create([IO.File]::ReadAllText("$here\\Hopscura.cmd"))
$stub=[scriptblock]::Create($engine.Ast.ParamBlock.Extent.Text+"\`r\`n[IO.File]::WriteAllText(\`$StatusFile,'{\`"stage\`":\`"connected\`"}')")
$run=[IO.File]::ReadAllText("$here\\run.ps1").Replace('& $tool','& $stub').Replace('exit 1','return').Replace('$PSScriptRoot',"'$here'").Replace('$PSCommandPath',"'$here\\run.ps1'").Replace("'HKCU:\\Software\\Hopscura'","'HKCU:\\Software\\HopscuraNone'")
$run=[scriptblock]::Create($run); $n=0
$all=[IO.File]::ReadAllText("$env:LOCALAPPDATA\\all.json") | ConvertFrom-Json
foreach ($r in $all.requests) { [IO.File]::WriteAllText("$data\\request.json",$r); [IO.File]::Delete("$data\\status.json"); & $run *> $null
  $end=[IO.File]::ReadAllText("$data\\status.json") | ConvertFrom-Json; if ($end.stage -ne 'connected') { "REFUSED $r $($end.text)" }; $n++ }
foreach ($r in $all.ranks) { $s=$r -replace '\\(\\[ScriptBlock\\]::Create\\(\\[IO\\.File\\]::ReadAllText\\(.*?\\)\\)\\)','$stub'; $f=[regex]::Match($r,"-StatusFile '([^']+)'").Groups[1].Value; [IO.File]::Delete($f)
  try { & ([scriptblock]::Create($s)) } catch { "RANKING $_" }; if (![IO.File]::Exists($f)) { "RANKING did not run: $s" }; $n++ }
"DONE $n"`;
test('the plugin as a real process',{timeout:170000,concurrency:true},async t=>{
  try{
    await Promise.all(Object.entries(parts).map(([name,act])=>t.test(name,act)));
    await t.test('the helper accepts all of it',async()=>{
      const home=path.join(temp,'accept');fs.mkdirSync(home);const all={requests:[...new Set(requests.map(r=>JSON.stringify(r)))],ranks:[...new Set(ranks)]};
      assert.ok(all.requests.length>=20&&all.ranks.length>=2,`${all.requests.length} requests, ${all.ranks.length} rankings`);
      fs.writeFileSync(path.join(home,'all.json'),JSON.stringify(all));fs.writeFileSync(path.join(home,'accept.ps1'),ACCEPT);
      const out=await new Promise(r=>execFile('powershell.exe',['-NoProfile','-ExecutionPolicy','Bypass','-File',path.join(home,'accept.ps1')],{env:{...process.env,LOCALAPPDATA:home,DECK_HELPER:path.join(plugin,'elevated')}},(e,a,b)=>r(a+b)));
      assert.equal(out.trim(),'DONE '+(all.requests.length+all.ranks.length));
    });
  }finally{for(let i=0;i<20;i++){try{fs.rmSync(temp,{recursive:true,force:true});break}catch{await sleep(250)}}}
});
