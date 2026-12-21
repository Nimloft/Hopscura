'use strict';
// The key's settings page against a simulated Stream Deck, including one that drops a save.
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const html=fs.readFileSync(path.join(__dirname,'../com.nimloft.obscura.sdPlugin/ui/pi.html'),'utf8');
const script=html.split('<script>')[1].split('</script>')[0];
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
  return {$,deck,sent,connect,close(){socket.readyState=3;socket.onclose()},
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
