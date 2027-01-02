'use strict';
const {metrics}=require('./session');
const compact=id=>String(id||'').replace(/^mullvad-/,'');
const duration=ms=>{
  ms=Math.max(0,ms);
  const min=Math.floor(ms/60000);
  return min>=60 ? Math.floor(min/60)+'h '+min%60+'m' : min+'m '+Math.floor(ms/1000)%60+'s';
};
const bytes=n=>n>=1e9?(n/1e9).toFixed(2)+' GB':n>=1e6?(n/1e6).toFixed(1)+' MB':Math.round(n/1000)+' KB';
const rate=n=>Number.isFinite(n)?n.toFixed(1):'--';
const time=t=>new Date(t).toLocaleString('en-GB',{day:'2-digit',month:'short',hour:'2-digit',minute:'2-digit'});
const pageCount=9;
function privacy(p){
  if(!p) return ['Not checked','Press to test'];
  return [p.mullvad?'Mullvad exit':'Check exit',p.ipv6==='leak'?'IPv6 leaks':!p.dnsOk?(p.checked?'Review DNS':'DNS unknown'):p.ipv6==='unknown'?'IPv6 unknown':'DNS expected'];
}
// Only when everything was checked and fine.
function isPrivate(p){return !!(p && p.mullvad && p.dnsOk && p.ipv6!=='leak' && p.ipv6!=='unknown');}
function dashboard(a,s,m,now){
  const n=a.selected||0, live=m.source==='monitor' && m.state==='connected' && s.active;
  const stats=metrics(s.points);
  const page=(title,value,detail,footer,extra)=>({mode:'dashboard',index:(n+1)+'/'+pageCount,title,value,detail,footer,...extra});
  if(n===3){
    const rows=[...(s.active?[s.active]:[]),...s.db.history];
    const r=rows[(a.row||0)%rows.length];
    if(!r) return page('HISTORY','No sessions','','Turn to browse panels');
    return page(r.end?'PAST SESSION':'LIVE SESSION',compact(r.exit),time(r.start)+'  '+duration((r.end||now)-r.start),
      r.switches+' switches / Press for next');
  }
  if(n===4){
    const events=[...(s.active?[s.active]:[]),...s.db.history].flatMap(r=>r.events.slice().reverse());
    const e=events[(a.row||0)%events.length];
    return page('SWITCHES',(live?live.switches:0)+' this session',e?compact(e.to):'No changes',e?time(e.time)+' '+e.reason:'Press to browse');
  }
  if(n>=7){
    const history=n===7?m.routes:m.benchmarks;
    const r=history?.length && history[(a.row||0)%history.length];
    const label=n===7?'ROUTE HISTORY':'MEASUREMENTS';
    return r?page(label,(r.entry||'?')+' → '+(r.country||'?')+'   '+(r.ms??'--')+' ms',
      r.relay+' / '+compact(r.exit),time(r.time)+' · '+r.failed+'/'+r.attempts+' failed')
      :page(label,'No samples','','Press to browse');
  }
  if(!live && m.source==='monitor' && m.killSwitch==='blocking')
    return page('KILL SWITCH','Internet blocked','Waiting for the VPN','Turn off in the Hopscura app',{color:'#ffc94a'});
  if(!live) return page('HOPSCURA',m.source==='monitor'?m.state:'No live data','', 'Press to refresh monitor',{color:'#ffc94a'});
  if(n===6) return page('LIVE ROUTE', (m.relayCountry||'?')+' → '+(m.country||'?'),
    transport(m)+' / '+(m.route||'Unchecked'),(m.relay||'?')+' / '+compact(m.exit),
    {color:m.route==='Match'?'#fff4d9':'#ffc94a'});
  if(n===1) return page(m.health!=='slow'?'LATENCY':m.reason==='loss'?'LOSS '+m.failedProbes+'/'+m.probeWindow:'SLOW / LIMIT '+m.limit+' ms', (latency(m)??'--')+' ms',null,'Jitter '+(stats.jitter??'--')+' ms / Loss '+(stats.loss??'--')+'%',{graph:s.points.map(p=>p.ms),...(m.health==='slow'?{color:'#ffc94a'}:{})});
  if(n===2) return page('TRAFFIC / Mbps','↓ '+rate(s.speed.rx)+'  ↑ '+rate(s.speed.tx),'Down '+bytes(live.rx),'Up '+bytes(live.tx));
  if(n===5){
    const p=s.privacy;
    return page('PRIVACY',...privacy(p),p?time(p.time)+' / Press to test':'Mullvad + your DNS',
      {color:isPrivate(p)?'#fff4d9':'#ffc94a'});
  }
  const timer=s.db.timer;
  if(m.route && /mismatch|Incomplete|Same country/.test(m.route)) return page('CHECK ROUTE',m.route,
    (m.relayCountry||'?')+' → '+(m.country||'?'),transport(m),{color:'#ff5a4f'});
  return page(m.city||'HOPSCURA',compact(m.exit),m.relay+' / '+(m.ms??'--')+' ms',
    timer?'Stop in '+duration(timer.due-now):'Connected '+duration(now-live.start));
}
// Obscura writes "quic" and "tcpTls".
function transport(m){return /^quic$/i.test(m.transport)?'QUIC':/^tcp/i.test(m.transport)?'TCP/TLS':m.transport||'Unknown';}
// While the connection is slow, the typical time that the warning is about, as in the app.
function latency(m){return m.health==='slow' && m.reason!=='loss' && m.recent!=null ? m.recent : m.ms;}
function utilityKey(type,a,s,m,now){
  const card=(label,lines,active=false)=>({mode:'error',label,lines,color:active?'#fff4d9':'#ffc94a'});
  if(type==='graph'){
    const live=m.source==='monitor' && m.state==='connected' && s.active;
    if(!live) return card('LATENCY',m.source!=='monitor'?['No live data','Tap to refresh']:[m.killSwitch==='blocking'?'Internet blocked':m.state==='connecting'?'Connecting':'VPN is off']);
    const stats=metrics(s.points), slow=m.health==='slow';
    // A press swaps the exit for jitter and lost pings.
    const footer=a.row%2?'±'+(stats.jitter??'--')+' ms  '+(stats.loss??'--')+'% lost':m.city||compact(m.exit);
    return {mode:'graph',value:latency(m)==null?'No reply':latency(m)+' ms',slow:slow||latency(m)==null,label:slow?m.reason==='loss'?'LOSS':'SLOW':'LATENCY',footer,graph:s.points.map(p=>p.ms)};
  }
  if(type==='firewall') return card('FIREWALL',[a.settings.firewallMode||'inspect',a.settings.firewallMode==='reset'?'Hold 2 sec':'Tap to run']);
  if(type==='dns'){
    const d=m.source==='monitor' && m.dns;
    if(!d) return card('DNS',['No live data']);
    const name=d.name.replace(/^Control D Free, /,'').replace(/,.*$/,'');
    const status={ok:d.encrypted?'Encrypted':d.provider==='network'?'Outside VPN':'Active',checking:'Checking',applying:'Checking',waiting:'On connect',failing:'No answer',stopped:'Stopped',
      paused:'Paused '+Math.max(1,Math.ceil((d.pausedUntil-now)/60000))+'m'}[d.health]||'Unknown';
    return card('DNS',[name.charAt(0).toUpperCase()+name.slice(1),status],d.health==='ok' && d.provider!=='network');
  }
  if(type==='privacy') return card('PRIVACY',privacy(s.privacy),isPrivate(s.privacy));
  if(type==='timer'){
    const t=s.db.timer;
    return t?card(t.mode==='pause'?'RESUME':'STOP IN',[duration(t.due-now),'Tap to cancel'],true)
      :card(a.settings.mode==='pause'?'PAUSE':'TIMER',[(a.settings.minutes||30)+' minutes']);
  }
  const id=type==='favorite'?favorite(a.settings):s.db.good;
  return card(type==='favorite'?'PINNED':'INSTANT',[compact(id)|| (type==='favorite'?'Set server':'Find fastest'),
    id && m.exit===id?'Connected':'Tap to connect'],id && m.exit===id);
}
function favorite(settings){
  const id=String(settings.server||'').trim().toLowerCase();
  return id && !id.startsWith('mullvad-')?'mullvad-'+id:id;
}
module.exports={dashboard,duration,utilityKey,pageCount,privacy,isPrivate,favorite};
