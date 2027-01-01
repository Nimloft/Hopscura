'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const {EventEmitter}=require('node:events');
const dir=path.resolve(__dirname,'../com.nimloft.obscura.sdPlugin/bin');
const uuid='com.nimloft.obscura';
const wait=()=>new Promise(resolve=>setImmediate(resolve));
test('Stream Deck event loop with simulated scheduled tasks',async()=>{
  let socket,now=Date.now();
  const logged=[],frames=[],loops=[],files=new Map(),runs=[],written=new Map(),asked=[];
  // The helper that is installed: its version, and its contents next to those of the plugin's own.
  const helper={version:'1.0.0',same:true};
  files.set('manifest.json','{"Version":"1.0.0.0"}');
  let offline=false;
  class Socket extends EventEmitter{
    constructor(){super();socket=this}
    send(s){frames.push(JSON.parse(s))}
  }
  const name=f=>path.basename(f);
  const fakeFs={
    mkdirSync(){},existsSync(f){return f.endsWith('hopscura-engine.exe')||files.has(name(f))},
    readdirSync(){return [...files.keys()].filter(f=>f==='Travel.json')},
    createReadStream(f){const s=new EventEmitter();setImmediate(()=>{s.emit('data',helper.same||f.includes('sdPlugin')?'installed':'other');s.emit('end')});return s},
    readFileSync(f){
      if(name(f)==='version.txt')return 'Helper version: '+helper.version+'\n';
      if(!files.has(name(f))) throw Error('missing');
      return files.get(name(f));
    },
    writeFileSync(f,data,opts){
      if(opts?.flag==='wx' && files.has(name(f))) throw Error('A VPN job is pending');
      files.set(name(f),data);written.set(name(f),now)
    },
    statSync(f){if(f.endsWith('hopscura-engine.exe'))return {size:9,mtimeMs:helper.same?1:2};if(!files.has(name(f)))throw Error('missing');return {mtimeMs:written.get(name(f))??now}},
    renameSync(f,to){files.set(name(to),files.get(name(f)));files.delete(name(f))},
    unlinkSync(f){files.delete(name(f))}
  };
  const imports={'./ws':{Socket},fs:fakeFs,https:{get(url,options,cb){
    asked.push(url);const res=new EventEmitter(),req=new EventEmitter();
    if(offline){setImmediate(()=>{req.emit('error',Error('offline'));req.emit('close')});return req}
    setImmediate(()=>{cb(res);res.emit('data','{"tag_name":"v9.0.0"}');res.emit('end')});
    return req;
  }},child_process:{execFile:(file,argv,options,cb)=>{
    runs.push(path.basename(file)+' '+argv.join(' '));if(argv[0]==='--ask-setup'){helper.version='1.0.0';helper.same=true}
    cb(null,'','');
  }}};
  vm.runInNewContext(fs.readFileSync(path.join(dir,'plugin.js'),'utf8'),{
    process:{env:{LOCALAPPDATA:dir},argv:[]},__dirname:dir,Buffer,
    console:{log:(...a)=>logged.push(a.join(' '))},Date:class extends Date{static now(){return now}},
    setInterval:f=>loops.push(f),setTimeout:f=>setImmediate(f),
    require:k=>imports[k]||require(k.startsWith('.')?path.join(dir,k):k)
  });
  const send=(event,id,payload={})=>socket.emit('message',JSON.stringify({event,context:id,action:uuid+'.'+id,payload}));
  const tick=async(data={})=>{
    now+=20000;
    files.set('state.json',JSON.stringify({state:'connected',stage:'monitor',exit:'mullvad-nl-ams-wg-006',time:now,sampleAt:now,ms:32,health:'ok',...data}));
    loops[0]();await wait();
  };
  const finish=async data=>{
    files.set('status.json',JSON.stringify({...data,time:now}));loops[0]();await wait();
  };
  const request=async id=>{
    send('keyUp',id);await wait();
    const r=JSON.parse(files.get('request.json'));
    files.delete('request.json'); // The scheduled task claims the request.
    return r;
  };
  socket.emit('open');await wait();
  files.set('picker.json',JSON.stringify({time:now,exits:[{id:'mullvad-nl-ams-wg-005',country:'NL',city:'Amsterdam',server:'nl-ams-wg-005',ms:27}]}));
  for(const id of ['connect','stats','timer','favorite','instant','privacy','picker'])
    send('willAppear',id,{settings:{server:'nl-ams-wg-005',minutes:1}});
  await tick();await tick();await tick();
  send('dialRotate','stats',{ticks:1});
  assert.ok(frames.some(f=>f.context==='stats' && f.event==='setFeedback' &&
    Buffer.from(f.payload.canvas.split(',')[1],'base64').toString().includes('LATENCY')));
  // The DNS key pauses, resumes and switches from the monitor's report, and never ends the session.
  send('willAppear','dns',{settings:{dnsMinutes:10}});
  await tick({dns:{provider:'nextdns',name:'NextDNS',health:'ok',encrypted:true}});
  const face=()=>Buffer.from(frames.filter(f=>f.context==='dns'&&f.event==='setImage').at(-1).payload.image.split(',')[1],'base64').toString();
  assert.ok(face().includes('NextDNS') && face().includes('Encrypted'));
  assert.deepEqual(await request('dns'),{action:'dns',mode:'pause',minutes:10});
  await finish({stage:'dns',ok:true,mode:'pause',text:'DNS filter paused for 10 min.'});
  await tick({dns:{provider:'nextdns',name:'NextDNS',health:'paused',pausedUntil:now+500000}});
  assert.equal((await request('dns')).mode,'resume');
  await finish({stage:'dns',ok:true,mode:'resume'});
  send('didReceiveSettings','dns',{settings:{dnsAction:'set',dnsProvider:'controld'}});
  await tick({dns:{provider:'nextdns',name:'NextDNS',health:'ok'}});
  assert.deepEqual(await request('dns'),{action:'dns',mode:'set',provider:'controld'});
  await finish({stage:'dns',ok:true,mode:'set',text:'DNS set to Control D.'});
  await tick();
  assert.equal((await request('privacy')).action,'privacy');
  await finish({stage:'leak',connected:true,exit:'mullvad-nl-ams-wg-006',mullvad:true,dnsOk:true});
  // The hare moves only while finding or making a connection, and not when turned off.
  const drawn=()=>{const n=frames.length;loops[1]();return frames.slice(n).filter(f=>f.event==='setImage'||f.event==='setFeedback').length};
  await tick();now+=20000;loops[0]();await wait();
  assert.equal(drawn(),0,'an idle key must not animate');
  assert.equal((await request('favorite')).exit,'mullvad-nl-ams-wg-005');
  assert.ok(drawn()>0);assert.ok(drawn()>0);
  const global=animate=>socket.emit('message',JSON.stringify({event:'didReceiveGlobalSettings',payload:{settings:{animate}}}));
  global(false);assert.equal(drawn(),0);
  global(true);assert.ok(drawn()>0);
  const before=frames.length;
  await finish({stage:'connected',exit:'mullvad-nl-ams-wg-005',city:'Amsterdam',ms:{}});
  const results=frames.slice(before).map(f=>Buffer.from((f.payload.image||f.payload.canvas).split(',')[1],'base64').toString());
  assert.equal(results.length,8);
  for(const svg of results){
    assert.doesNotMatch(svg,/object Object/);
    assert.match(svg,/Connected/);
    assert.match(svg,/Amsterdam/);
  }
  await tick({exit:'mullvad-nl-ams-wg-005'});
  assert.equal((await request('instant')).exit,'mullvad-nl-ams-wg-006');
  await finish({stage:'connected',exit:'mullvad-nl-ams-wg-006'});await tick();
  send('keyUp','timer');
  assert.equal(JSON.parse(files.get('sessions.json')).timer.mode,'disconnect');
  await tick();await tick();await tick();
  assert.equal(JSON.parse(files.get('request.json')).action,'disconnect');
  await finish({stage:'disconnected'});
  const session=JSON.parse(files.get('sessions.json')).history[0];
  assert.equal(session.switches,2);assert.equal(session.reason,'Timer');
  const pending=JSON.stringify({action:'connect',origin:'desktop',profile:'Office'});
  files.set('request.json',pending);
  send('keyUp','privacy');await wait();
  assert.equal(files.get('request.json'),pending,'the plugin must not overwrite a queued desktop request');
  files.delete('request.json');
  // Warnings on the key: the reason, and nothing at all with "Do nothing".
  const key=()=>Buffer.from(frames.filter(f=>f.context==='connect'&&f.event==='setImage').at(-1).payload.image.split(',')[1],'base64').toString();
  const settings=slowAction=>send('didReceiveSettings','connect',{settings:{slowAction,showExit:false}});
  now+=60000;
  const loss={health:'slow',reason:'loss',failedProbes:3,probeWindow:5,ms:36,recent:36};
  settings('show');await tick(loss);await tick(loss);
  assert.match(key(),/LOSS 3\/5/);assert.doesNotMatch(key(),/SLOW/);
  await tick({health:'slow',reason:'latency',ms:36,recent:82,limit:65});
  assert.match(key(),/SLOW 82 ms/);
  settings('off');
  assert.doesNotMatch(key(),/SLOW|LOSS/);
  await tick(loss);await tick(loss);await tick(loss);
  assert.doesNotMatch(key(),/SLOW|LOSS/);
  assert.equal(files.has('request.json'),false,'"Do nothing" must not switch exits');
  // An automatic switch that fails goes back to the old exit, whatever it left behind, and tries that once.
  const claim=async()=>{for(let i=0;i<5;i++)await wait();const r=JSON.parse(files.get('request.json')||'{}');files.delete('request.json');return r};
  const home='mullvad-nl-ams-wg-006',none={exit:undefined,ms:undefined};
  for(const [target,left] of [['mullvad-de-fra-wg-001',{state:'connecting',...none}],['mullvad-de-ber-wg-001',{state:'disconnected',...none}],['mullvad-se-sto-wg-001',{exit:'mullvad-se-sto-wg-001'}]]){
    now+=3600000;await tick();settings('switch');
    files.set('automatic.json',JSON.stringify({time:now+3600000,exits:[{id:target,country:'DE',ms:10}]}));
    for(let i=0;i<3;i++)await tick({health:'slow',reason:'latency',ms:140,recent:140});
    assert.equal((await claim()).exit,target);
    await finish({stage:'error',text:'Obscura did not connect'});await tick(left);
    assert.equal((await claim()).exit,home,`did not go back: ${JSON.stringify(left)}`);
    await finish({stage:'error',text:'Obscura did not connect'});await tick({state:'disconnected',...none});await tick({state:'disconnected',...none});
    assert.equal((await claim()).exit,undefined,'went back more than once');
    await tick();
  }
  // Nothing to do when the helper went back by itself.
  now+=3600000;await tick();
  files.set('automatic.json',JSON.stringify({time:now+3600000,exits:[{id:'mullvad-fr-par-wg-001',country:'FR',ms:10}]}));
  for(let i=0;i<3;i++)await tick({health:'slow',reason:'latency',ms:140,recent:140});
  assert.equal((await claim()).exit,'mullvad-fr-par-wg-001');
  await finish({stage:'error',text:'It did not connect. Your earlier connection is back.'});await tick();await tick();
  assert.equal((await claim()).exit,undefined,'reconnected a connection that was already back');
  // Disconnecting in the app right after such a failure is respected.
  now+=3600000;await tick();
  files.set('automatic.json',JSON.stringify({time:now+3600000,exits:[{id:'mullvad-ch-zrh-wg-001',country:'CH',ms:10}]}));
  for(let i=0;i<3;i++)await tick({health:'slow',reason:'latency',ms:140,recent:140});
  assert.equal((await claim()).exit,'mullvad-ch-zrh-wg-001');
  await finish({stage:'error',text:'Obscura did not connect'});
  files.set('status.json',JSON.stringify({stage:'disconnected',origin:'desktop',time:now+20000}));await tick({state:'disconnected',...none});
  assert.equal((await claim()).exit,undefined,'connected again after a manual disconnect');
  await tick();
  settings('off');
  // Reconnect after a drop. The app was used to disconnect some time ago, and since then the VPN was turned on in Obscura itself.
  send('didReceiveSettings','connect',{settings:{recover:true}});now+=3600000;
  files.set('status.json',JSON.stringify({stage:'disconnected',origin:'desktop',time:now}));await tick({state:'disconnected',...none});await tick({state:'disconnected',...none});
  assert.equal((await claim()).exit,undefined,'reconnected after a disconnect in the app');now+=3600000;
  await tick();await tick();
  for(let i=0;i<2;i++)await tick({state:'disconnected',...none});
  assert.equal((await claim()).exit,home,'an old disconnect in the app stops the reconnecting');
  await finish({stage:'connected',exit:home});await tick();await tick();
  // A disconnect in the app just now is still respected, also when the monitor reports it a little later.
  files.set('status.json',JSON.stringify({stage:'disconnected',origin:'desktop',time:now+1000}));
  for(let i=0;i<4;i++)await tick({state:'disconnected',...none});
  assert.equal((await claim()).exit,undefined,'reconnected after a disconnect in the app');
  files.delete('status.json');await tick();settings('off');
  // The shared limit: only valid numbers reach the settings.
  files.set('Travel.json','{}');
  send('sendToPlugin','connect',{slowLimits:{percent:"1'; calc",extra:40}});await wait();
  assert.ok(![...files.values()].some(s=>s.includes('calc')));assert.equal(files.has('SlowPercent.json'),false);
  send('sendToPlugin','connect',{slowLimits:{percent:100,extra:40}});await wait();
  assert.equal(files.get('SlowPercent.json'),'100');assert.equal(files.get('SlowExtraMs.json'),'40');
  await wait();await wait();
  const replies=()=>frames.filter(f=>f.event==='sendToPropertyInspector').map(f=>f.payload);
  const reply=replies().filter(p=>p.profiles).at(-1);
  // Updates: one question a day, and none when turned off in the app.
  assert.equal(replies().at(-1).update,'9.0.0');
  send('sendToPlugin','connect',{listProfiles:true});await wait();await wait();
  assert.equal(asked.length,1);assert.match(asked[0],/^https:\/\/api\.github\.com\/repos\/Nimloft\/Hopscura\//);
  // Without an answer it asks again after an hour, not a day, and keeps what it knew.
  const list=async()=>{send('sendToPlugin','connect',{listProfiles:true});await wait();await wait();await wait()};
  now+=2*86400000;offline=true;await list();assert.equal(asked.length,2);assert.equal(replies().at(-1).update,'9.0.0');
  offline=false;now+=1800000;await list();assert.equal(asked.length,2);
  now+=1800001;await list();assert.equal(asked.length,3);
  now+=2*86400000;files.set('CheckUpdates.json','0');
  send('sendToPlugin','connect',{listProfiles:true});await wait();await wait();
  assert.equal(asked.length,3);assert.equal(replies().at(-1).update,undefined);
  assert.deepEqual({...reply.slowLimits},{percent:100,extra:40});assert.deepEqual([...reply.profiles],['Travel']);
  // A renamed profile: keys that use it take the new name and keep the rest. Each is saved once.
  const saved=()=>frames.filter(f=>f.event==='setSettings').map(f=>({context:f.context,...f.payload}));
  send('didReceiveSettings','connect',{settings:{profile:'travel',showExit:false}});send('willAppear','picker',{settings:{profile:'Work'}});
  const renamed=[{from:'Travel',to:'Trip'},{from:'Bad',to:'../x'},null];
  await tick({renamed});await tick({renamed});
  assert.deepEqual(saved(),[{context:'connect',profile:'Trip',showExit:false}]);
  await tick({state:'disconnected',...none,renamed});
  assert.equal((await request('connect')).profile,'Trip');
  // Connected, but without the DNS of the profile. The key must not look as if all went well.
  await finish({stage:'connected',exit:home,city:'Amsterdam',dnsError:'It did not answer.'});assert.match(key(),/DNS/,'the key says only that it is connected');await tick({renamed:'x'});
  // One on a page that is opened later.
  send('willAppear','picker',{settings:{profile:'Travel'}});await tick({renamed:[{from:'Travel',to:'Trip'}]});
  assert.deepEqual(saved()[1],{context:'picker',profile:'Trip'});assert.equal(saved().length,2);
  settings('off');
  send('willAppear','firewall',{settings:{firewallMode:'reset'}});
  send('keyUp','firewall');await wait();
  assert.equal(files.has('request.json'),false);
  send('keyDown','firewall');now+=2100;
  assert.equal((await request('firewall')).mode,'reset');
  await finish({stage:'firewall',enabled:false,count:0});
  // A short task that ended just before is not taken for the new one, which would look as if it had failed.
  const failures=()=>logged.filter(l=>l.includes('failed')).length,before1=failures();
  files.set('run.json',JSON.stringify({pid:999999,time:now-1700,done:now-1550}));
  assert.equal((await request('privacy')).action,'privacy');now+=250;loops[0]();await wait();
  assert.equal(failures(),before1,'the task before this one ended, not this one');
  files.set('run.json',JSON.stringify({pid:process.pid,time:now}));
  await finish({stage:'leak',connected:true,exit:'mullvad-nl-ams-wg-006',mullvad:true,dnsOk:true});files.delete('run.json');
  // A request that Windows never picked up does not block the next one.
  files.set('request.json','{"action":"connect"}');written.set('request.json',now);now+=25000;
  assert.equal((await request('privacy')).action,'privacy');
  now+=16000;files.set('request.json','unclaimed');loops[0]();await wait();
  assert.equal(files.has('request.json'),false,'an unclaimed request is removed');
  // A helper from a newer app is kept, an older one is replaced.
  const setups=()=>runs.filter(s=>s==='hopscura-engine.exe --ask-setup').length,before2=setups();
  helper.version='1.1.0';helper.same=false;
  now+=16000;loops[0]();await wait();
  assert.equal((await request('privacy')).action,'privacy');assert.equal(setups(),before2);
  await finish({stage:'error',text:'SECRET 192.0.2.7'});
  helper.version='0.9.0';send('keyUp','privacy');for(let i=0;i<9;i++)await wait();
  assert.equal(setups(),before2+1);
  await tick({state:'unknown',missing:true});now+=20000;await tick({state:'unknown',missing:true});
  assert.match(key(),/installed/);
  assert.ok(!runs.some(s=>/powershell|cmd\.exe/i.test(s)));
  // Stream Deck keeps what a plugin prints. That never has a server, a country, an address or a message in it.
  assert.ok(logged.some(l=>l.includes('started connectExit'))&&logged.some(l=>l.includes('failed privacy')));
  assert.doesNotMatch(logged.join('\n'),/SECRET|192\.0|mullvad-|[a-z]{2}-[a-z]{3}-wg|Amsterdam|[{}]/);
});
test('a refused connection closes the socket, so the plugin exits',{timeout:10000},async()=>{
  const {Socket}=require(path.join(dir,'ws.js')),http=require('node:http');
  const server=http.createServer((q,r)=>r.end('no'));
  await new Promise(done=>server.listen(0,'127.0.0.1',done));
  const port=server.address().port;
  const events=()=>new Promise(done=>{const seen=[],s=new Socket('ws://127.0.0.1:'+port);s.on('error',()=>seen.push('error'));s.on('close',()=>{seen.push('close');setTimeout(()=>done(seen.join()),50)})});
  assert.equal(await events(),'error,close','not a WebSocket server');
  server.closeAllConnections();await new Promise(done=>server.close(done));
  assert.equal(await events(),'error,close','nothing listening');
});
test('an overdue timer shows zero',()=>{
  const {duration}=require(path.join(dir,'dashboard.js'));
  assert.deepEqual([-5000,0,65000,3600000].map(duration),['0m 0s','0m 0s','1m 5s','1h 0m']);
});
