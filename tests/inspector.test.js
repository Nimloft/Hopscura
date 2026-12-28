'use strict';
// The key's settings page against a simulated Stream Deck, including one that drops a save.
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const ui=name=>fs.readFileSync(path.join(__dirname,'../com.nimloft.obscura.sdPlugin/ui',name),'utf8');
const code=html=>html.split('<script>')[1].split('</script>')[0];
const script=code(ui('pi.html'));
function open(saved,{drop=0,ready=true}={}){
  const elements={},sent=[],timers=[];
  const element=()=>({value:'',checked:false,disabled:false,textContent:'',on:{},hidden:false,
    classList:{toggle(name,on){if(name==='hidden')this.owner.hidden=on}},
    addEventListener(e,f){this.on[e]=f},replaceChildren(){},checkValidity:()=>true});
  const $=id=>elements[id] ||= (e=>{e.classList.owner=e;return e})(element());
  let socket;
  const deck={settings:saved,drop};
  class WebSocket{
    constructor(){socket=this;this.readyState=0}
    send(text){
      assert.equal(this.readyState,1,'sent on a closed socket');
      const m=JSON.parse(text);sent.push(m);
      if(m.event==='setSettings'){if(deck.drop>0)deck.drop--;else deck.settings=m.payload}
      if(m.event==='getSettings')deck.reply=()=>this.onmessage({data:JSON.stringify({event:'didReceiveSettings',payload:{settings:deck.settings}})});
    }
  }
  const context=vm.createContext({document:{getElementById:$,querySelectorAll:s=>s==='select, input'?Object.values(elements):[]},WebSocket,Option:class{},JSON,
    setTimeout:f=>timers.push(f),clearTimeout(){}});
  vm.runInContext(script,context);
  context.connectElgatoStreamDeckSocket(1,'key','register','{}',JSON.stringify({action:'com.nimloft.obscura.connect',payload:{settings:saved,controller:'Keypad'}}));
  const connect=()=>{socket.readyState=1;socket.onopen()};
  if(ready)connect();
  return {$,deck,sent,connect,message:m=>socket.onmessage({data:JSON.stringify(m)}),close(){socket.readyState=3;socket.onclose()},
    choose(id,value){$(id).value=value;$(id).on.change()},
    answer(){const r=deck.reply;deck.reply=null;r()}};
}
const saved={slowAction:'switch',method:'compare',relayMode:'clear',recover:true,showExit:false};

test('"Do nothing" is saved, confirmed and shown again on reopening',()=>{
  const page=open(saved);
  page.choose('slowAction','off');page.answer();
  assert.equal(page.deck.settings.slowAction,'off');
  assert.equal(page.deck.settings.method,'compare');assert.equal(page.deck.settings.recover,true);
  assert.equal(page.$('saveState').textContent,'');
  assert.equal(open(page.deck.settings).$('slowAction').value,'off');
});
test('the entry server field shows only when chosen, and is saved',()=>{
  const page=open(saved);
  assert.equal(page.$('entryRow').hidden,true);assert.equal(page.$('holdAction').value,'fastest');
  page.choose('relayMode','entry');page.answer();
  assert.equal(page.$('entryRow').hidden,false);
  page.choose('entryServer','BRU-001');page.answer();page.choose('holdAction','city');page.answer();
  assert.equal(page.deck.settings.entryServer,'BRU-001');assert.equal(page.deck.settings.holdAction,'city');
});
test('a dropped save is sent again',()=>{
  const page=open(saved,{drop:1});
  page.choose('slowAction','off');page.answer();page.answer();
  assert.equal(page.deck.settings.slowAction,'off');
  assert.equal(page.$('slowAction').value,'off');
});
test('a save that never sticks is reported, and the page shows the stored value',()=>{
  const page=open(saved,{drop:99});
  page.choose('slowAction','off');
  for(let i=0;i<3;i++)page.answer();
  assert.match(page.$('saveState').textContent,/did not save/);
  assert.equal(page.$('slowAction').value,'switch');
});
test('a choice made before the connection opens is sent once it does',()=>{
  const page=open(saved,{ready:false});
  page.choose('slowAction','off');
  assert.equal(page.sent.length,0);
  page.connect();page.answer();
  assert.equal(page.deck.settings.slowAction,'off');
});
test('two quick changes both survive an older answer',()=>{
  const page=open(saved);
  page.choose('slowAction','off');const first=page.deck.reply;
  page.choose('method','fastest');
  first();page.answer();
  assert.equal(page.deck.settings.slowAction,'off');assert.equal(page.deck.settings.method,'fastest');
  assert.equal(page.$('saveState').textContent,'');
});
test('a lost connection stops editing instead of accepting changes it cannot save',()=>{
  const page=open(saved);page.close();
  assert.match(page.$('saveState').textContent,/connection to Stream Deck closed/);
  assert.equal(page.$('slowAction').disabled,true);
});
test('the shared limit has the same three choices as the app, and older numbers show the nearest one',()=>{
  const engine=fs.readFileSync(path.join(__dirname,'../src/Engine/Monitor.cs'),'utf8').match(/Levels=\{(.*?)\};/)[1];
  const levels=[...engine.matchAll(/new\[\]\{(\d+),(\d+)\}/g)].map(m=>[+m[1],+m[2]]);assert.equal(levels.length,3);
  const page=open(saved),arrive=(percent,extra)=>page.message({event:'sendToPropertyInspector',payload:{profiles:[],slowLimits:{percent,extra},baseline:40}});
  page.$('slowLevel').disabled=true;
  for(const [i,[percent,extra]] of levels.entries()){
    arrive(percent,extra);assert.equal(page.$('slowLevel').value,String(i));assert.equal(page.$('slowLevel').disabled,false);
    page.choose('slowLevel',String(i));assert.deepEqual(page.sent.at(-1).payload.slowLimits,{percent,extra});
    assert.match(page.$('limitHint').textContent,new RegExp('above '+Math.round(40*(1+percent/100)+extra)+' ms'));
  }
  for(const [percent,extra,level] of [[0,5,'0'],[60,25,'1'],[70,20,'1'],[300,500,'2']]){arrive(percent,extra);assert.equal(page.$('slowLevel').value,level,percent+' % and '+extra+' ms')}
});
test('an update notice opens the release page',()=>{
  const page=open(saved);
  page.message({event:'sendToPropertyInspector',payload:{update:'1.2.0'}});
  assert.match(page.$('updateText').textContent,/1\.2\.0/);
  page.$('updateLink').on.click();
  assert.equal(page.sent.at(-1).payload.url,'https://github.com/Nimloft/Hopscura/releases/latest');
});

// Favourite exit, VPN timer and Relay firewall share a smaller page.
function utility(drop){
  const field=id=>({id,value:'',disabled:false,reportValidity:()=>true});
  const fields=[field('mode'),field('minutes')],note={hidden:true},section={hidden:true,querySelectorAll:()=>fields};
  const deck={settings:{mode:'disconnect',minutes:'30'},drop};
  let socket;
  class WebSocket{
    constructor(){socket=this;this.readyState=0}
    send(text){
      const m=JSON.parse(text);
      if(m.event==='setSettings'){if(deck.drop>0)deck.drop--;else deck.settings=m.payload}
      if(m.event==='getSettings')deck.reply=()=>this.onmessage({data:JSON.stringify({event:'didReceiveSettings',payload:{settings:deck.settings}})});
    }
  }
  const context=vm.createContext({document:{getElementById:id=>id==='saveState'?note:section},WebSocket,JSON,setTimeout(){},clearTimeout(){}});
  vm.runInContext(code(ui('utility.html')),context);
  context.connectElgatoStreamDeckSocket(1,'key','register','{}',JSON.stringify({action:'com.nimloft.obscura.timer',payload:{settings:deck.settings}}));
  return {deck,note,fields,open(){socket.readyState=1;socket.onopen()},close(){socket.readyState=3;socket.onclose()},
    choose(value){fields[0].value=value;section.onchange()},answer(){const r=deck.reply;deck.reply=null;r()}};
}
test('the timer page confirms saves too: before opening, dropped once, never stored and disconnected',()=>{
  let page=utility(0);page.choose('pause');page.open();page.answer();
  assert.equal(page.deck.settings.mode,'pause');assert.equal(page.note.hidden,true);
  page=utility(1);page.open();page.choose('pause');page.answer();page.answer();
  assert.equal(page.deck.settings.mode,'pause');
  page=utility(99);page.open();page.choose('pause');for(let i=0;i<3;i++)page.answer();
  assert.match(page.note.textContent,/did not save/);assert.equal(page.fields[0].value,'disconnect');
  page.close();assert.equal(page.fields[0].disabled,true);
});

test('only servers Mullvad owns is saved with the key',()=>{
  const box='ownedOnly',page=open(saved);assert.equal(page.$(box).checked,false);
  page.$(box).checked=true;page.$(box).on.change();page.answer();
  assert.equal(page.deck.settings[box],true);assert.equal(open(page.deck.settings).$(box).checked,true);
});
test('hosting companies to avoid are saved with the key',()=>{
  const page=open(saved);
  page.choose('excludeHosts','DataPacket');page.answer();
  assert.equal(page.deck.settings.excludeHosts,'DataPacket');
  assert.equal(open(page.deck.settings).$('excludeHosts').value,'DataPacket');
});
