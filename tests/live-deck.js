'use strict';
// Runs the real plugin with the installed helper and the real VPN. Only Stream Deck itself is a stand-in.
// DECK_PLUGIN is the unpacked plugin. Each line in is a command, and gets one line back: {"do":"add","id":"k","type":"connect","settings":{}}.
const fs=require('node:fs'),os=require('node:os'),path=require('node:path'),{open,until}=require('./streamdeck');
const temp=fs.mkdtempSync(path.join(os.tmpdir(),'hopscura-live-deck-')),hook=path.join(temp,'hook.js');
// The history of your own keys stays as it is: this copy of the plugin keeps its sessions elsewhere.
fs.writeFileSync(hook,`const fs=require('fs'),path=require('path'),to=f=>typeof f==='string'&&/^sessions\\.json/.test(path.basename(f))?path.join(__dirname,path.basename(f)):f;
for(const n of ['readFileSync','writeFileSync','renameSync']){const was=fs[n];fs[n]=(a,b,...c)=>was(to(a),n==='renameSync'?to(b):b,...c)}`);
(async()=>{
  const d=await open('live',['--require',hook],{}),say=o=>process.stdout.write(JSON.stringify(o)+'\n');
  const does={
    add:c=>d.add(c.id,c.type,c.settings),
    change:c=>d.settings(c.id,c.settings),
    press:c=>d.press(c.id,c.hold||30),
    dial:c=>d.dial(c.id,c.event,c.payload),
    settings:c=>d.keys.get(c.id).settings,
    // Waits until the key shows this.
    shows:async c=>{await d.shows(c.id,new RegExp(c.what),c.ms);return d.show(c.id)},
    // Waits until a setting of the key has this value.
    has:async c=>{await until(()=>d.keys.get(c.id).settings[c.name]===c.value,c.name,c.ms);return true},
  };
  say({ok:true});
  for await(const line of require('node:readline').createInterface({input:process.stdin})){
    const c=JSON.parse(line.replace(/^\uFEFF/,''));if(c.do==='end')break;
    try{say({ok:true,value:await does[c.do](c)??null})}catch(e){say({ok:false,value:e.message})}
  }
  say({ok:true,value:await d.end()});
})().catch(e=>{process.stdout.write(JSON.stringify({ok:false,value:e.message})+'\n');process.exitCode=1}).finally(()=>{fs.rmSync(temp,{recursive:true,force:true})});
