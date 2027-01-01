'use strict';
const minute = 60000;
const day = 1440*minute;
const pauseTries = 10;
// A disconnect timer missed by more than a minute is dropped. A pause still has to end, however late the PC wakes.
const expired = (t,now) => now > (t.mode==='pause' ? (t.end||t.due)+day : t.due+minute);
const idOK = id => typeof id === 'string' && /^[a-z0-9][a-z0-9-]{2,63}$/.test(id);
const mean = xs => xs.length ? Math.round(xs.reduce((a,b)=>a+b,0)/xs.length) : null;
function metrics(points) {
  const ms = points.map(p=>p.ms).filter(Number.isFinite);
  const pings = points.map(p=>p.ping).filter(v=>typeof v==='boolean');
  return {
    jitter: mean(ms.slice(1).map((v,i)=>Math.abs(v-ms[i]))),
    loss: pings.length ? Math.round(100*pings.filter(v=>!v).length/pings.length) : null,
    recent: mean(points.slice(-5).map(p=>p.ms).filter(Number.isFinite))
  };
}

class Sessions {
  constructor(saved, now=Date.now()) {
    this.db = saved?.version===1 ? saved : {version:1, history:[], servers:{}};
    this.points = [];
    this.speed = {};
    this.slow = 0;
    this.lastSave = 0;
    // Never claim continuous monitoring across a long interruption.
    if (this.db.active && now-this.db.active.seen>30000) this.end(this.db.active.seen,'Monitoring stopped');
    if (this.db.timer && expired(this.db.timer,now)) delete this.db.timer;
  }
  get active(){ return this.db.active; }
  end(now, reason){
    if (!this.active) { this.privacy=null; return; }
    this.db.history.unshift({...this.active,end:now,reason});
    this.db.history.length=Math.min(50,this.db.history.length);
    delete this.db.active;
    this.reset();
  }
  reset(){
    this.points=[]; this.slow=0; this.speed={}; this.counter=null;
    this.rollback=null; this.privacy=null; this.trial=null; this.sample=null;
  }
  // A new exit. A leak check made on it already, before the monitor saw it, still counts.
  move(exit){
    const checked=this.privacy;
    this.reset();
    if(checked?.exit===exit) this.privacy=checked;
  }
  observe(m,now,reason){
    if (m.source!=='monitor' || !['connected','disconnected'].includes(m.state)) return;
    if (m.state==='disconnected') {
      this.end(now,reason || 'Disconnected outside plugin');
      return;
    }
    if (!idOK(m.exit)) return;
    if (!this.active) {
      this.db.active={start:now,seen:now,exit:m.exit,initial:m.exit,events:[],switches:0,rx:0,tx:0};
      this.move(m.exit);
    }
    const a=this.active;
    if (m.exit!==a.exit || (m.relay && a.relay && a.relay!==m.relay)) {
      const changed=m.exit!==a.exit;
      a.events.push({time:now,from:a.exit,to:m.exit,oldRelay:a.relay,relay:m.relay,
        reason:reason || (changed?'External switch':'Entry change')});
      if (a.events.length>100) a.events.shift();
      if (changed) a.switches++;
      a.exit=m.exit;
      if(changed) this.move(m.exit); else this.reset();
    }
    a.seen=now;
    if(m.relay) a.relay=m.relay;
    if(Number.isFinite(m.rx)&&Number.isFinite(m.tx)) {
      const old=this.counter;
      if(old && m.time>old.time){
        for(const k of ['rx','tx']){
          const delta=Math.max(0,m[k]-old[k]);
          a[k]+=delta;
          this.speed[k]=delta*8000/(m.time-old.time)/1e6;
        }
      }
      this.counter=m;
    } else { this.counter=null; this.speed={}; }
    if(!m.sampleAt || m.sampleAt===this.sample) return;
    this.sample=m.sampleAt;
    this.points.push({ms:m.ms,ping:m.ping});
    if(this.points.length>30) this.points.shift();
    const s=this.db.servers[m.exit] ||= {count:0};
    s.last=now;
    if(Number.isFinite(m.ms)){
      s.avg=s.count ? Math.round((s.avg*4+m.ms)/5) : m.ms;
      s.count++;
      if(m.health==='ok' && this.points.length>=3 && this.points.slice(-3).every(p=>Number.isFinite(p.ms)) && !(s.until>now))
        this.db.good=m.exit;
    }
    this.slow=m.health==='slow'?this.slow+1:0;
    if(this.slow>=3 && !(s.until>now)) this.penalize(m.exit,now);
    if(this.trial && this.points.length>=3){
      const after=metrics(this.points).recent;
      const t=this.trial;
      this.trial=null;
      if(this.points.filter(p=>p.ms==null).length>=2 || (t.before!=null && after>t.before)){
        this.penalize(m.exit,now);
        this.rollback=t.exit;
      }
    }
  }
  penalize(id,now){
    const s=this.db.servers[id] ||= {count:0};
    s.until=now+30*minute;
    s.last=now;
  }
  candidate(exits,now){
    if(this.slow<3 || !this.active) return;
    const free=exits.filter(x=>idOK(x.id) && x.id!==this.active.exit && !(this.db.servers[x.id]?.until>now));
    // Failing probes: latency says nothing about them, so take the best-ranked other exit.
    if(this.points.slice(-5).filter(p=>!Number.isFinite(p.ms)).length>=3)
      return free.length ? {exit:this.active.exit,before:null,target:free[0].id} : undefined;
    const before=metrics(this.points).recent;
    if(before==null) return;
    const goal=before-Math.max(10,before*0.2);
    // Privacy Mode has no ping to compare: use past sessions, or try an unmeasured exit. The trial undoes a worse one.
    const past=x=>{ const s=this.db.servers[x.id]; return s?.count>=3 ? s.avg : null; };
    const x=free.find(x=>Number.isFinite(x.ms) && x.ms<=goal)
      || free.find(x=>!Number.isFinite(x.ms) && (past(x)==null || past(x)<=goal));
    if(x) return {exit:this.active.exit,before,target:x.id};
  }
  // Arm only while a fresh monitor confirms a connection. A manual stop disarms retries.
  stop(){
    this.recovery=null; this.rollback=null; this.trial=null; this.failed=null;
    delete this.db.timer;
  }
  schedule(mode,minutes,now){
    if(!this.active || !['pause','disconnect'].includes(mode) || !Number.isInteger(minutes) || minutes<1 || minutes>1440) return false;
    this.stop();
    this.db.timer={mode,due:now+minutes*minute,exit:this.active.exit,start:this.active.start};
    return true;
  }
  due(m,now,recover){
    if(m.source!=='monitor' || !['connected','disconnected'].includes(m.state)) return;
    const timer=this.db.timer;
    if(timer){
      if((timer.mode==='pause' && (m.state==='connected' || timer.tries>=pauseTries)) ||
         (timer.mode==='disconnect' && timer.start!==this.active?.start) || expired(timer,now)) delete this.db.timer;
      else if(now>=timer.due){
        this.recovery=null;
        if(timer.mode==='disconnect'){ delete this.db.timer; return {reason:'Timer'}; }
        // Kept until the monitor sees the connection, so a failed attempt is repeated.
        timer.end ||= timer.due;
        timer.tries=(timer.tries||0)+1;
        timer.due=now+Math.min(5*minute,30000*2**(timer.tries-1));
        return {exit:timer.exit,reason:'Pause ended'};
      } else return;
    }
    // Paused from the app, which connects again by itself.
    if(m.state==='disconnected' && m.pausedUntil>0){ this.recovery=null; return; }
    if(m.state==='connected'){
      if(this.rollback){
        const exit=this.rollback; this.rollback=null;
        return {exit,reason:'Rollback'};
      }
      this.recovery=recover && this.active ? {exit:this.active.exit,attempt:0} : null;
      return;
    }
    const r=this.recovery;
    if(!recover){ this.recovery=null; return; }
    if(!r || r.attempt>=3) return;
    r.due ||= now+15000;
    if(now>=r.due){
      r.due=now+30000*2**r.attempt++;
      return {exit:r.exit,reason:'Recovery'};
    }
  }
}
module.exports={Sessions,metrics,idOK};
