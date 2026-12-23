'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {Socket}=require('../com.nimloft.obscura.sdPlugin/bin/ws');
const listen=server=>new Promise(done=>server.listen(0,'127.0.0.1',()=>done(server.address().port)));
// The plugin ends on 'close', so a connection that never opens has to report that too, once.
async function outcome(port){
  const seen=[],socket=new Socket('ws://127.0.0.1:'+port);
  socket.on('error',()=>seen.push('error'));
  await new Promise(done=>socket.on('close',()=>{seen.push('close');done()}));
  await new Promise(done=>setTimeout(done,50));
  return seen;
}
test('a first connection that fails or is refused ends',{timeout:10000},async()=>{
  const server=http.createServer((req,res)=>{res.writeHead(403);res.end('no')});
  const port=await listen(server);
  assert.deepEqual(await outcome(port),['error','close']);
  await new Promise(done=>server.close(done));
  assert.deepEqual(await outcome(port),['error','close']);
});
