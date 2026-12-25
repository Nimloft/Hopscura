'use strict';
// A stand-in for Stream Deck, for deck.test.js and live-deck.js. It keeps the settings of the keys, and passes messages between
// the plugin and an open settings page. "flags" and "env" are for the plugin's process.
const assert=require('node:assert/strict'),path=require('node:path'),http=require('node:http'),crypto=require('node:crypto'),{spawn}=require('node:child_process');
const plugin=path.join(__dirname,'..','com.nimloft.obscura.sdPlugin'),ID='com.nimloft.obscura.';
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
async function until(test,what,ms=9000){const end=Date.now()+ms;for(;;){const v=await test();if(v)return v;if(Date.now()>end)throw Error('Waited for: '+(typeof what==='function'?what():what));await sleep(40)}}
function frames(sock,got){let buf=Buffer.alloc(0);sock.on('error',()=>{});sock.on('data',d=>{buf=Buffer.concat([buf,d]);for(;;){
  if(buf.length<2)return;let n=buf[1]&127,at=2;if(n===126){if(buf.length<4)return;n=buf.readUInt16BE(2);at=4}else if(n===127){if(buf.length<10)return;n=Number(buf.readBigUInt64BE(2));at=10}
  const mask=buf.subarray(at,at+4);at+=4;if(buf.length<at+n)return;const op=buf[0]&15,body=Buffer.from(buf.subarray(at,at+n).map((v,i)=>v^mask[i&3]));buf=buf.subarray(at+n);
  if(op===8){sock.end();return}if(op===1)got(JSON.parse(body))}})}
function write(sock,o){const b=Buffer.from(JSON.stringify(o)),h=b.length<126?Buffer.from([129,b.length]):Buffer.from([129,126,b.length>>8,b.length&255]);sock.write(Buffer.concat([h,b]))}
async function open(name,flags,env){
  const d={name,seen:[],keys:new Map(),shared:{},pages:new Map(),pictures:new Map()};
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
  d.process=spawn(process.env.DECK_NODE||process.execPath,[...flags,path.join(env.DECK_PLUGIN||process.env.DECK_PLUGIN||plugin,'bin','plugin.js'),'-port',d.port,'-pluginUUID','PLUGIN','-registerEvent','registerPlugin','-info','{}'],{env:{...process.env,...env},stdio:['ignore','pipe','pipe']});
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
  // How the plugin ended after Stream Deck closed.
  d.end=async()=>{for(const s of socks)s.destroy();server.close();const code=await Promise.race([over,sleep(5000).then(()=>'still running')]);d.kill();return code};
  d.kill=()=>{if(!d.ended)d.process.kill();for(const s of socks)s.destroy();server.close()};
  return d;
}
module.exports={open,sleep,until,plugin,ID};
