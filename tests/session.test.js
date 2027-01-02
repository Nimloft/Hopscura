'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const root='../com.nimloft.obscura.sdPlugin/';
const {Sessions,metrics}=require(root+'bin/session');
const {dashboard,utilityKey,favorite}=require(root+'bin/dashboard');
const {renderStrip,renderKey}=require(root+'bin/render');
const {buildRequest}=require(root+'bin/logic');
const base={source:'monitor',state:'connected',exit:'mullvad-nl-ams-wg-006',relay:'LON-002',city:'Amsterdam',health:'ok',ms:30};
const off={source:'monitor',state:'disconnected'};
function sample(s,i,extra={}){
  const time=i*20000;
  s.observe({...base,sampleAt:time,time,...extra},time);
}
test('distinct probes, jitter, packet loss, rates, counter resets and instant exit',()=>{
  const s=new Sessions();
  sample(s,1,{ping:true,rx:0,tx:0}); sample(s,1,{ping:true,rx:0,tx:0});
  sample(s,2,{ping:false,ms:40,rx:2500000,tx:5000000});
  assert.deepEqual(s.speed,{rx:1,tx:2});
  assert.deepEqual(metrics(s.points),{jitter:10,loss:50,recent:35});
  sample(s,3,{rx:10,tx:20});
  assert.equal(s.active.rx,2500000);
  assert.equal(s.db.good,base.exit);
});
test('external changes, relay changes and history persist',()=>{
  const s=new Sessions();
  sample(s,1); sample(s,2,{relay:'LON-001'}); sample(s,3,{exit:'another'});
  s.observe(off,70000,'Manual disconnect');
  const r=new Sessions(JSON.parse(JSON.stringify(s.db))).db.history[0];
  assert.equal(r.switches,1); assert.equal(r.events.length,2);
  assert.equal(r.end-r.start,50000); assert.equal(r.reason,'Manual disconnect');
});
test('three slow probes, exclusion, minimum improvement and rollback',()=>{
  const s=new Sessions();
  const options=[{id:'marginal',ms:91},{id:'better',ms:75}];
  for(let i=1;i<=2;i++)sample(s,i,{health:'slow',ms:100});
  assert.equal(s.candidate(options,40000),undefined);
  sample(s,3,{health:'slow',ms:100});
  const trial=s.candidate(options,60000);
  assert.equal(trial.target,'better'); assert.ok(s.db.servers[base.exit].until>60000);
  sample(s,4,{exit:'better',ms:140}); s.trial=trial;
  for(let i=5;i<=6;i++)sample(s,i,{exit:'better',ms:120});
  assert.equal(s.due({...base,exit:'better'},120000,false).exit,base.exit);
  assert.equal(s.due(base,120001,false),undefined);
});
test('recovery requires a confirmed disconnect, retries at most three times and respects manual stop',()=>{
  const s=new Sessions(); sample(s,1); s.due(base,20000,true);
  s.observe(off,21000);
  assert.equal(s.due(off,21000,true),undefined);
  assert.equal(s.due({...off,source:'routes'},38000,true),undefined);
  for(const time of [38000,68000,128000])assert.equal(s.due(off,time,true).reason,'Recovery');
  assert.equal(s.due(off,500000,true),undefined);
  sample(s,26); s.due(base,520000,true); s.stop();
  s.observe(off,521000);s.due(off,522000,true);
  assert.equal(s.due(off,600000,true),undefined);
});
test('recovery leaves a pause from the app alone, and works again after it',()=>{
  const s=new Sessions(); sample(s,1); s.due(base,20000,true);
  const paused={...off,pausedUntil:600000};
  s.observe(paused,21000);
  for(const time of [21000,38000,300000,599000,630000])assert.equal(s.due(paused,time,true),undefined);
  assert.equal(s.due(off,700000,true),undefined);
  sample(s,40); s.due(base,800000,true); s.observe(off,801000);
  assert.equal(s.due(off,801000,true),undefined);
  assert.equal(s.due(off,817000,true).reason,'Recovery');
});
test('timer stops once, pause resumes once, expiry and cancellation',()=>{
  const s=new Sessions();sample(s,1);
  assert.equal(s.schedule('disconnect',-1,20000),false);
  s.schedule('disconnect',1,20000);
  assert.equal(s.due(base,79999,true),undefined);
  assert.equal(s.due(base,80000,true).reason,'Timer');
  s.schedule('pause',1,80000);s.end(80000,'Pause');
  assert.equal(s.due(off,140000,true).exit,base.exit);
  assert.equal(s.due(off,140001,true),undefined);
  s.due(base,140002,false);assert.equal(s.db.timer,undefined);
  sample(s,8); s.schedule('disconnect',1,160000); s.stop();
  assert.equal(s.due(base,230000,true),undefined);
  s.schedule('disconnect',1,230000);
  assert.equal(s.due(base,360000,true),undefined);
});
test('a pause ends however late the PC wakes, and a failed attempt is repeated',()=>{
  const paused=()=>{const s=new Sessions();sample(s,1);s.schedule('pause',30,20000);s.end(20000,'Pause');return s};
  const due=20000+30*60000;
  let s=paused();
  assert.equal(s.due(off,due+3*3600000,false).exit,base.exit);
  s=new Sessions(JSON.parse(JSON.stringify(paused().db)),due+3*3600000);
  assert.equal(s.due(off,due+3*3600000,false).reason,'Pause ended');
  assert.equal(new Sessions(JSON.parse(JSON.stringify(paused().db)),due+25*3600000).db.timer,undefined);
  s=paused();let now=due,tries=0;
  for(let i=0;i<500 && s.db.timer;i++,now+=10000)if(s.due(off,now,false))tries++;
  assert.equal(tries,10);
  s=paused();s.due(off,due,false);s.stop();
  assert.equal(s.due(off,due+600000,false),undefined);
});
test('switching leaves an exit with failing probes, and works without ping estimates',()=>{
  const slow=values=>{const s=new Sessions();
    values.forEach((ms,i)=>sample(s,i+1,{ms,health:i>=values.length-3?'slow':'ok'}));return s};
  const now=300000, options=[{id:base.exit,ms:20},{id:'resting',ms:21},{id:'other',ms:40}];
  for(const values of [[30,30,30,30,30,null,31,null,30,null],[30,30,30,30,30,null,null,null,null,null]]){
    const s=slow(values);s.db.servers.resting={count:1,until:now+1000};
    const trial=s.candidate(options,now);
    assert.equal(trial.target,'other');
    s.trial=trial;s.active.exit='other';s.points=[];s.trial=trial;
    for(let i=11;i<14;i++)sample(s,i,{exit:'other',ms:40});
    assert.equal(s.rollback,null,'a working exit is kept even if its latency is higher');
  }
  const s=slow([30,30,30,30,30,140,140,140,140,140]);
  s.db.servers.usually={count:5,avg:135};
  assert.equal(s.candidate([{id:'usually',ms:null},{id:'new-one',ms:null}],now).target,'new-one');
  s.db.servers.usually.avg=35;
  assert.equal(s.candidate([{id:'usually',ms:null},{id:'new-one',ms:null}],now).target,'usually');
});
test('a leak check is green only when everything was checked',()=>{
  const {isPrivate,privacy}=require(root+'bin/dashboard.js'),fine={mullvad:true,dnsOk:true,checked:1,ipv6:'none'};
  for(const [change,ok] of [[{},true],[{ipv6:'vpn'},true],[{ipv6:undefined},true],[{ipv6:'leak'},false],[{ipv6:'unknown'},false],[{dnsOk:false},false],[{mullvad:false},false]])
    assert.equal(isPrivate({...fine,...change}),ok,JSON.stringify(change));
  assert.equal(isPrivate(null),false);
  assert.deepEqual(privacy({...fine,ipv6:'unknown'}),['Mullvad exit','IPv6 unknown']);
});
test('a leak check belongs to the exit it was made on',()=>{
  const {Sessions}=require(root+'bin/session.js'),s=new Sessions(null,1),on=(exit,relay)=>s.observe({source:'monitor',state:exit?'connected':'disconnected',exit,relay},2);
  s.privacy={exit:'exit-a'};on('exit-a','r1');assert.equal(s.privacy.exit,'exit-a');
  on('exit-a','r2');assert.equal(s.privacy,null);
  s.privacy={exit:'exit-b'};on('exit-a','r2');on('exit-b','r2');assert.equal(s.privacy.exit,'exit-b');
  on('exit-c','r2');assert.equal(s.privacy,null);
  s.privacy={exit:'exit-c'};on('');assert.equal(s.privacy,null);
  s.privacy={exit:'exit-c'};on('');assert.equal(s.privacy,null);
});
test('privacy and favourite requests are constrained',()=>{
  assert.deepEqual(buildRequest('privacy'),{action:'privacy'});
  assert.equal(favorite({server:'NL-AMS-WG-006'}),base.exit);
  assert.throws(()=>buildRequest('connectExit',{},{exit:'bad; id'}));
});
test('all dashboard panels and keys render, inspector scripts parse and assets exist',()=>{
  const s=new Sessions();sample(s,1);
  for(let selected=0;selected<9;selected++){
    const svg=renderStrip(dashboard({selected},s,base,40000));
    assert.match(svg,/width="200"/);assert.doesNotMatch(svg,/undefined|NaN/);
  }
  for(const type of ['favorite','timer','privacy','instant','dns'])
    assert.match(renderKey(utilityKey(type,{settings:{}},s,base,40000)),/<svg/);
  const manifest=require(root+'manifest.json');
  assert.equal(manifest.Actions.length,10);
  for(const a of manifest.Actions){
    const read=p=>fs.readFileSync(require.resolve(root+p),'utf8');
    if(a.Encoder)assert.equal(JSON.parse(read(a.Encoder.layout)).id,a.UUID);
    if(a.PropertyInspectorPath)new Function(read(a.PropertyInspectorPath).split('<script>')[1].split('</script>')[0]);
  }
});

test('latency graph key: live, slow, failed and offline',()=>{
  const s=new Sessions();sample(s,1);const a={settings:{},row:0};
  const live=utilityKey('graph',a,s,{...base,health:'ok',ms:35},40000);
  assert.equal(live.mode,'graph');assert.equal(live.value,'35 ms');assert.equal(live.graph.length,s.points.length);
  const full=renderKey({...live,graph:Array.from({length:40},(_,i)=>i%9?30+i:null)});
  assert.equal(full.match(/width="3"/g).length,30);assert.doesNotMatch(full,/undefined|NaN/);
  // Slow: the typical time that the warning is about, not a faster last check.
  const slow={...base,health:'slow',reason:'latency',ms:36,recent:82,limit:65};
  assert.equal(utilityKey('graph',a,s,slow,40000).value,'82 ms');assert.equal(dashboard({selected:1},s,slow,40000).value,'82 ms');
  const bad=utilityKey('graph',{...a,row:1},s,{...base,health:'slow',reason:'loss',ms:null},40000);
  assert.equal(bad.label,'LOSS');assert.match(bad.footer,/lost/);assert.match(renderKey(bad),/No reply/);
  assert.deepEqual(utilityKey('graph',a,s,{source:'monitor',state:'disconnected',killSwitch:'blocking'},40000).lines,['Internet blocked']);
  assert.match(renderStrip(dashboard({selected:0},s,{source:'monitor',state:'disconnected',killSwitch:'blocking'},40000)),/KILL SWITCH/);
});

test('connection options work for keys and picker, rejecting malformed filters',()=>{
  const settings={privacyMode:true,relayMode:'filter',relayCountries:'de, nl',excludeRelays:'uk'};
  for(const kind of ['connect','connectExit']){
    const r=buildRequest(kind,settings,{exit:base.exit});
    assert.equal(r.privacyMode,true);
    assert.equal(r.relayCountries,'DE,NL');
    assert.equal(r.excludeRelays,'GB');
    const p=buildRequest(kind,{...settings,profile:'Gaming'},{exit:base.exit});
    assert.equal(p.profile,'Gaming');
    assert.equal(p.relayCountries,undefined);
    assert.equal(buildRequest(kind,{relayMode:'clear'},{exit:base.exit}).clearRelayFilter,true);
  }
  for(const bad of [{profile:'../file'},{relayMode:'filter'},{...settings,excludeRelays:'DE'},{...settings,relayCountries:'1.2.3.4'}])
    assert.throws(()=>buildRequest('connect',bad));
});
test('route dashboard shows actual transport and flags policy mismatches',()=>{
  const s=new Sessions();sample(s,1);
  const m={...base,relayCountry:'GB',country:'NL',transport:'QUIC',route:'Match'};
  const panel=dashboard({selected:6},s,m,40000);
  assert.match(panel.detail,/QUIC.*Match/);
  // As people know them, and not as Obscura writes them.
  for(const [raw,name] of [['quic','QUIC /'],['tcpTls','TCP/TLS /'],[undefined,'Unknown /']])assert.ok(dashboard({selected:6},s,{...m,transport:raw},40000).detail.startsWith(name),raw);
  assert.match(panel.value,/GB.*NL/);
  assert.equal(dashboard({},s,{...m,route:'Entry mismatch'},40000).title,'CHECK ROUTE');
});
test('shared exclusions override hidden per-hop settings for both key and picker',()=>{
  const s={bothHops:'Abroad',avoidCountries:'uk, de',where:'Local',relayMode:'clear',
    exclude:'NL',privacyMode:true,method:'test'};
  for(const kind of ['connect','connectExit']){
    const r=buildRequest(kind,s,{exit:base.exit});
    assert.equal(r.bothHops,'Abroad');
    assert.equal(r.avoidCountries,'GB,DE');
    assert.equal(r.clearRelayFilter,undefined);
    assert.equal(r.privacyMode,true);
    assert.equal(buildRequest(kind,{...s,profile:'Away'},{exit:base.exit}).bothHops,undefined);
  }
  assert.equal(buildRequest('connect',s).method,'test');
  assert.equal(buildRequest('connect',s).exclude,'');
  assert.equal(buildRequest('connect',{bothHops:'Abroad'}).avoidCountries,'');
  assert.equal(buildRequest('connect',{bothHops:'Exclude',avoidCountries:'nl'}).avoidCountries,'NL');
  assert.throws(()=>buildRequest('connect',{bothHops:'Exclude'}));
  assert.throws(()=>buildRequest('connect',{bothHops:'Abroad',avoidCountries:'Invalid'}));
});

test('silent route commands and firewall only accept declared operations',()=>{
  const flags={strictCountries:true,separateCountries:true,method:'compare'};
  const r=buildRequest('connect',flags);
  assert.equal(r.method,'compare');
  assert.equal(r.strictCountries,true);
  assert.equal(buildRequest('connectExit',flags,{exit:base.exit}).separateCountries,true);
  assert.deepEqual(buildRequest('firewall',{firewallMode:'refresh'}),{action:'firewall',mode:'refresh'});
  assert.throws(()=>buildRequest('firewall',{firewallMode:'arbitrary'}));
  const m={...base,routes:[{entry:'BE',country:'NL',time:20000,ms:23,failed:0,attempts:1,relay:'BRU-001',exit:'nl-server'}]};
  const s=new Sessions();sample(s,1);
  for(const n of [7,8]){
    const panel=dashboard({selected:n},s,{...m,benchmarks:m.routes},20000);
    assert.match(panel.value,/BE.*NL.*23 ms/);
    assert.match(renderStrip(panel),/BRU-001/);
  }
});
test('benchmark shows visit counts until a real measurement arrives',()=>{
  const {stageView}=require(root+'bin/logic');
  const line=best=>stageView({kind:'connect',status:{stage:'test',round:1,rounds:1,visit:1,of:3,best}},1000).line1;
  for(const v of [{},undefined,null,NaN,Infinity,-1])assert.equal(line(v),'1 of 3');
  assert.equal(line(31),'best 31 ms');
});
test('picker retains exit restrictions for the elevated final selection',()=>{
  const req=buildRequest('connectExit',{where:'Countries',countries:'nl,de',exclude:'uk',strictCountries:true},{exit:base.exit});
  assert.equal(req.countries,'NL,DE');assert.equal(req.exclude,'GB');
  assert.throws(()=>buildRequest('connectExit',{where:'Countries',countries:''},{exit:base.exit}));
});
