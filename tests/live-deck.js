'use strict';
// Presses keys and turns dials of the real plugin, with the installed helper and your real VPN. Only Stream Deck itself is a stand-in.
//   DECK_PLUGIN=<unpacked plugin> node tests/live-deck.js        on Windows, with Stream Deck and Hopscura closed
// It must be the version that is installed. Changes your exit and entry server rules, and disconnects at the end.
const fs=require('node:fs'),os=require('node:os'),path=require('node:path'),{open,until,sleep}=require('./streamdeck');
const temp=fs.mkdtempSync(path.join(os.tmpdir(),'hopscura-live-deck-')),hook=path.join(temp,'hook.js'),data=path.join(process.env.LOCALAPPDATA,'Hopscura');
// The history of your own keys stays as it is: this copy of the plugin keeps its sessions elsewhere.
fs.writeFileSync(hook,`const fs=require('fs'),path=require('path'),to=f=>typeof f==='string'&&/^sessions\\.json/.test(path.basename(f))?path.join(__dirname,path.basename(f)):f;
for(const n of ['readFileSync','writeFileSync','renameSync']){const was=fs[n];fs[n]=(a,b,...c)=>was(to(a),n==='renameSync'?to(b):b,...c)}`);
let bad=0,good=0;const check=(name,ok,what='')=>{ok?good++:bad++;console.log(new Date().toTimeString().slice(0,8)+(ok?' PASS ':' FAIL ')+name+(what?'  ['+what+']':''))};
const read=n=>{try{return JSON.parse(fs.readFileSync(path.join(data,n),'utf8').replace(/^\uFEFF/,''))}catch{return {}}};
const ends=['connected','disconnected','cancelled','error','leak','firewall','dns'];
// Does something, and waits for the task that it starts.
async function job(act,ms=200000){
  await until(()=>{const r=read('run.json');return !r.time||r.done},'an earlier task',ms);await sleep(2500);const from=Date.now();await act();
  return until(()=>{const r=read('run.json'),s=read('status.json');return r.time>=from&&r.done&&s.time>=from&&ends.includes(s.stage)&&s},'the helper',ms).catch(e=>({stage:'timeout',text:e.message}));
}
async function live(state='connected'){const from=Date.now();return until(()=>{const s=read('state.json');return s.time>from+500&&s.state===state&&s},'the monitor: '+state,40000).catch(()=>read('state.json'))}
const say=r=>[r.stage,r.server,r.text].filter(Boolean).join(' ');
(async()=>{
  const d=await open('live',['--require',hook],{}),shows=async(id,what,ms=15000)=>{try{await d.shows(id,what,ms);return [true,d.show(id)]}catch{return [false,d.show(id)]}};
  try{
    const settings={where:'Countries',countries:'NL',privacyMode:true,showExit:true};let r,s,was,x;
    await d.add('k','connect',settings);await live(read('state.json').state);if(read('state.json').state!=='connected')r=await job(()=>d.press('k'));
    await d.add('o','connect',{...settings,countries:'SE'});
    r=await job(()=>d.press('o',800));s=await live();check('holding a key connects',r.stage==='connected'&&s.country==='SE',say(r));x=await shows('o',/SE|Sweden|Stockholm|Gothenburg|Malm/);check('and the key shows it',...x);
    r=await job(()=>d.press('o'));check('pressing it disconnects',r.stage==='disconnected',say(r));
    r=await job(()=>d.press('k'));s=await live();check('pressing a key connects',r.stage==='connected'&&s.country==='NL',say(r));
    was=s;d.settings('k',{...settings,holdAction:'city'});r=await job(()=>d.press('k',800));s=await live();check('holding for another server in the same city',r.stage==='connected'&&s.city===was.city&&s.server!==was.server,say(r));
    was=s;d.settings('k',{...settings,method:'compare'});r=await job(async()=>{await d.press('k',800);await sleep(6000);await d.press('k',800)},120000);s=await live();check('holding it again cancels and goes back',r.stage==='cancelled'&&s.server===was.server,say(r));
    const exit=read(path.join('catalog','exits.json')).exits.find(e=>e.country_code==='de');
    await d.add('f','favorite',{server:exit.provider_id||exit.id.replace('mullvad-','')});r=await job(()=>d.press('f'));s=await live();check('the favourite key',r.stage==='connected'&&s.exit===exit.id,say(r));
    // Mullvad's DNS test sees no lookups from some exits. Then the key has to say so.
    await d.add('v','privacy');r=await job(()=>d.press('v'));x=await shows('v',r.dnsOk?/CHECKED/:/REVIEW/,5000);check('the privacy key',r.stage==='leak'&&r.mullvad&&x[0]&&(r.dnsOk||(r.checked===0&&/DNS unknown/.test(x[1]))),x[1]);
    await d.add('w','firewall');r=await job(()=>d.press('w'));x=await shows('w',/IPs/,9000);check('the firewall key',r.stage==='firewall'&&x[0],x[1]);
    // Pressing it for the provider in use goes back to Obscura DNS, so this takes another one than yours.
    const other=read('state.json').dns?.provider==='quad9'?'dnssb':'quad9';await d.add('n','dns',{dnsAction:'set',dnsProvider:other});r=await job(()=>d.press('n'));s=await live();check('the DNS key sets a provider',r.stage==='dns'&&s.dns?.provider===other,say(r));
    d.settings('n',{dnsAction:'set',dnsProvider:'obscura'});r=await job(()=>d.press('n'));s=await live();check('and goes back',r.stage==='dns'&&s.dns?.provider==='obscura',say(r));
    // The dial makes its own list, without the helper.
    await d.add('p','picker',{...settings,countries:'SE'});await d.dial('p','touchTap');x=await shows('p',/\bSE (Stockholm|Gothenburg|Malm)/,60000);check('the dial lists exits',...x);
    r=await job(()=>d.dial('p','dialDown'));s=await live();check('and connects to one',r.stage==='connected'&&s.country==='SE',say(r));
    await d.add('t','stats');x=await shows('t',/Stockholm|Gothenburg|Malm|se-/,9000);check('the dashboard dial',...x);
    d.settings('k',settings);r=await job(()=>d.press('k'));check('disconnects at the end',r.stage==='disconnected'||r.stage==='connected',say(r));if(r.stage==='connected')await job(()=>d.press('k'));
    x=await d.end();check('the plugin ends with Stream Deck',x===0,String(x));
  }catch(e){check('did not finish',false,e.message)}finally{d.kill()}
  console.log(good+' passed, '+bad+' failed');process.exitCode=bad?1:0;
})().catch(e=>{console.log(e.message);process.exitCode=1}).finally(()=>fs.rmSync(temp,{recursive:true,force:true}));
