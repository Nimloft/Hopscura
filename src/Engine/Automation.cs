using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// Untrusted networks, profiles per program, schedules and regular changes of exit. The monitor runs these.
// The settings belong to the person, so any program of theirs can write them. They can only pick a saved profile or a listed DNS
// provider, and every job still goes through the checks of the helper.
public sealed class Automation {
 sealed class Try {public string Network;public int Count,Silent;public long Sent;public DateTime Next=DateTime.MinValue;}
 sealed class Pending {public string Profile,App,Id,Was,Back;public JsonObject Job;public bool Auto,Opened;public DateTime At;}
 readonly Engine e;readonly Platform p;readonly Values user;
 public Automation(Engine engine){e=engine;p=e.P;user=e.User;}
 public Func<JsonObject,bool> Send;                     // The tests listen here.
 List<string> running=new List<string>();DateTime runningAt=DateTime.MinValue;
 public string Note="",App="",Guarded="";public long NoteAt;public JsonObject Offer;
 // What to go back to when a program closes: a profile, or with "" the exit and rules in backTo.
 string back;JsonObject backTo;string backCity="";Pending pending;int quiet;Try guard;bool first=true;
 string exit="";DateTime since=DateTime.MinValue,hold=DateTime.MinValue;double flow=1e6;int lull;public long? RotateAt;
 public bool Waiting {get{return pending!=null;}}
 // When a pause ends, or 0. Nothing that only looks at the connection may end it early.
 public static long PausedUntil(Engine e){var x=e.User.Object(Engine.PauseName);long until=x.L("until");return until>e.P.Unix-86400000 && until<=e.P.Unix+86400000?until:0;}
 // The way back from a pause. Its profile can have another name by now, or be gone.
 public static JsonObject Back(Engine e,JsonObject job){
  if(job.S("profile")=="")return (JsonObject)job.DeepClone();
  string name=e.ProfileNow(job.S("profile"));return Connect(e.Profiles.Has(name)?name:e.LastProfile(),"pause");
 }
 void Say(string text){Note=text;NoteAt=p.Unix;}
 public static JsonObject Connect(string profile,string why){
  return string.IsNullOrEmpty(profile)?Js.Make(("action","connect"),("where","International"),("privacyMode",true),("why",why)):Js.Make(("action","connect"),("profile",profile),("why",why));
 }

 // On joining a network that is not trusted, connect once. Disconnecting or cancelling by hand afterwards is respected.
 // One that failed is tried again after 1, 2, 5 and 10 minutes: a hotel's sign-in page can block everything at first.
 // service: "stopped" when Obscura's service is and connecting starts it. binding: the profile linked to this network. The link asks
 // for the first connection itself, and only the tries after it come from here.
 public void Guard(string network,ObscuraState s,string service,DateTime now,string binding=""){
  bool opened=first && !string.IsNullOrEmpty(network);if(opened)first=false;
  // A moment without a network, such as weak Wi-Fi or a PC that slept, is not joining it again. During a pause that would end the pause.
  if(string.IsNullOrEmpty(network) && user.Text("NetworkGuard")=="1" && PausedUntil(e)>0)return;
  if(user.Text("NetworkGuard")!="1" || string.IsNullOrEmpty(network) || Trusted().Contains(network)){Guarded="";guard=null;return;}
  if(Guarded==network)return;
  if(guard==null || guard.Network!=network)guard=new Try{Network=network};
  if(s!=null && s.On){Guarded=network;return;}
  // Hopscura was opened again during a pause. Another network is another matter.
  if(opened && PausedUntil(e)>0){Guarded=network;return;}
  if(guard.Count==0 && !string.IsNullOrEmpty(binding)){guard.Count=1;guard.Sent=p.Unix;guard.Next=now.AddMinutes(1);return;}
  if(guard.Count>0){
   // Obscura keeps trying by itself now, until somebody stops it.
   if(s!=null && s.State=="connecting"){Guarded=network;return;}
   var last=Js.Object(Files.TryRead(Path.Combine(e.Data,"status.json")));
   if(last.L("time")>=guard.Sent && new[]{"connected","disconnected","cancelled"}.Contains(last.S("stage"))){Guarded=network;return;}
   if(now<guard.Next)return;
   if(guard.Count>=5){Guarded=network;Say("This network is not trusted, but connecting failed five times. You are not protected.");return;}
  }
  if(s==null && service!="stopped"){
   // It can be silent for a moment while it starts.
   if(++guard.Silent==3)Say("This network is not trusted, but Obscura does not answer. You are not protected.");
   return;
  }
  if(s!=null && s.State!="disconnected")return;
  if(user.Object(Engine.PauseName).Is("signin") && PausedUntil(e)>0)return;
  if(Portal(now)){if(portalSaid!=network){portalSaid=network;Say("This network wants you to sign in first. Hopscura connects after that. You are not protected.");}return;}
  long sent=p.Unix;
  if(Send(Connect(string.IsNullOrEmpty(binding)?e.LastProfile():e.ProfileNow(binding),"guard"))){
   guard.Sent=sent;guard.Next=now.AddMinutes(new[]{1,2,5,10,1}[guard.Count++]);
   Say((guard.Count>1?"Trying again to connect":"Connecting")+" because this network is not trusted.");
  }
 }
 List<string> Trusted(){var a=Js.Parse(user.Get("TrustedNetworks")) as JsonArray;return a==null?new List<string>():a.Select(Js.Plain).ToList();}

 // Turned on by the person: joining a trusted network turns the VPN off, once. Connecting by hand there afterwards is respected.
 // The network seen last is kept in a file, so opening Hopscura again, or waking up at home, is not joining.
 public const string SeenName="NetworkSeen";
 public void Trust(string network,ObscuraState s,string binding){
  if(user.Text("TrustedOff")!="1" || string.IsNullOrEmpty(network))return;
  string was=user.Get(SeenName);if(was==network)return;
  if(was!="" && string.IsNullOrEmpty(binding) && Trusted().Contains(network)){
   if(s!=null && s.State!="disconnected"){
    if(!Send(Js.Make(("action","disconnect"),("why","trusted"))))return;
    Say("The VPN is off, because this network is trusted.");Told="trusted";ToldAt=p.Unix;
   }else if(PausedUntil(e)>0){user.Delete(Engine.PauseName);Say("The pause is over and the VPN stays off, because this network is trusted.");}
  }
  user.Set(SeenName,network);
 }
 public string Told="";public long ToldAt;                     // For a notification: what happened by itself, as a fixed word.

 // ---- Wi-Fi that wants you to sign in on a web page. Only the system's own word for it: full, portal, limited or none. Empty is unknown.
 public string Internet="";DateTime portalFrom=DateTime.MinValue;string portalSaid="";int opened;bool closed;
 // Connecting cannot work before that. After ten minutes it is tried anyway.
 public bool Portal(DateTime now){
  if(Internet!="portal"){portalFrom=DateTime.MinValue;return false;}
  if(portalFrom==DateTime.MinValue)portalFrom=now;return (now-portalFrom).TotalMinutes<10;
 }
 // A pause for signing in ends by itself: the system said no internet during it, and then twice that there is.
 public void Look(string internet){
  Internet=internet;var x=user.Object(Engine.PauseName);
  if(!x.Is("signin") || PausedUntil(e)<=p.Unix){opened=0;closed=false;return;}
  if(internet=="portal" || internet=="limited")closed=true;
  opened=closed && internet=="full"?opened+1:0;
  if(opened>=2 && p.Unix-x.L("from")>=20000){x["until"]=p.Unix;user.Set(Engine.PauseName,x);opened=0;closed=false;}
 }

 // A pause that is over: connect as before it. One that failed is tried again after 30 seconds, and then after longer, up to ten times.
 // Any connection ends a pause, and so does cancelling this one. A day later, for example after a night with the computer off, it is dropped.
 // Until there is a connection or the person disconnects, which both remove it. The app tells the person.
 public bool PauseFailed {get{long at=user.Object(Engine.PauseName).L("failed");return at>p.Unix-86400000 && at<=p.Unix+86400000;}}
 // Disconnecting can take 20 seconds, and the pause is written before it. What the monitor saw just before that is no new connection.
 const int Leaving=30000;
 public void Resume(ObscuraState s,string service){
  var x=user.Object(Engine.PauseName);if(x==null)return;
  long now=p.Unix,until=x.L("until");var job=x.O("job");
  if(x.L("failed")>0){if((s!=null && s.On) || !PauseFailed)user.Delete(Engine.PauseName);return;}
  if(s!=null && s.On && x.L("from")>0 && Math.Abs(now-x.L("from"))<Leaving)return;
  var last=Js.Object(Files.TryRead(Path.Combine(e.Data,"status.json")));bool cancelled=x.L("sent")>0 && last.L("time")>=x.L("sent") && last.S("stage")=="cancelled";
  if((s!=null && s.On) || cancelled || until<now-86400000 || until>now+86400000 || (job.S("action")!="connect" && job.S("action")!="connectExit")){user.Delete(Engine.PauseName);return;}
  // After a try that failed, Obscura goes on with the same exit by itself. One that stays silent would keep the VPN off for good.
  long tries=x.L("tries");
  if(now<until || now<x.L("next") || (s==null?service!="stopped":s.State!="disconnected" && !(tries>0 && s.State=="connecting")))return;
  if(tries>=10){user.Set(Engine.PauseName,Js.Make(("failed",now)));Say("The pause ended, but connecting failed ten times. You are not protected.");return;}
  var ask=Back(e,job);if(!Send(ask))return;
  x["sent"]=now;x["tries"]=tries+1;x["next"]=now+Math.Min(300000,30000L<<(int)tries);user.Set(Engine.PauseName,x);
  Say(tries==0?"The pause is over. Connecting again.":"The pause is over. Trying again to connect.");
 }

 // The first rule whose program is running. The order in the list is the priority.
 public static JsonObject Rule(List<JsonObject> rules,List<string> running){
  string form=Os.Win?@"\A[^\\/:*?""<>|]{1,100}\.exe\z":@"\A[^\\/:*?""<>|]{1,100}\z";
  return rules.FirstOrDefault(r=>Regex.IsMatch(r.S("app"),form,RegexOptions.IgnoreCase) && Regex.IsMatch(r.S("profile"),Engine.ProfilePattern) && running.Contains(Os.Win?Regex.Replace(r.S("app"),@"\.exe\z","",RegexOptions.IgnoreCase):r.S("app"),StringComparer.OrdinalIgnoreCase));
 }
 // A rule asks first, unless it is set to switch by itself. Switching drops the connection for a moment, so an automatic one
 // waits for five quiet seconds. It gives up after two minutes instead of interrupting a download.
 public void Programs(ObscuraState s,double? bits,DateTime now){
  // Follow a rename at once. Another profile may take the old name before the program closes.
  if(!string.IsNullOrEmpty(back))back=e.ProfileNow(back);
  if(pending!=null)pending.Profile=e.ProfileNow(pending.Profile);
  // What opens or closes during a pause counts once the VPN is back. So does a switch that had not happened yet.
  if(s!=null && !s.On && PausedUntil(e)>0){if(pending!=null){App=pending.Was;back=pending.Back;pending=null;}Offer=null;return;}
  var rules=user.Rows("AppProfiles").Where(r=>!r.IsFalse("on")).ToList();      // A paused one counts as removed.
  if(rules.Count>0 && (now-runningAt).TotalSeconds>=5){running=p.Programs();runningAt=now;}
  var rule=rules.Count>0?Rule(rules,running):null;string app=rule.S("app");
  // While Obscura is connecting, it is too early to say. The same goes for a program that closes then.
  if(app!=App && (s==null || s.State!="connecting")){
   pending=null;Offer=null;string wasBack=back;
   if(s!=null && s.On){
    if(rule!=null){if(back==null){back=e.MadeWith(s);backTo=back==""?e.SameAgain(s):null;if(back=="" && backTo==null)back=e.UsedProfile(s);backCity=s.ExitCity;}pending=new Pending{Profile=rule.S("profile"),App=app,Auto=rule.Is("auto"),Opened=true};}
    else if(back!=null){
     var old=rules.FirstOrDefault(r=>r.S("app")==App);
     // Only undo a switch that happened and is still in use.
     if(old!=null && e.InUse(old.S("profile"),s))pending=new Pending{Profile=back,Job=backTo,App=App,Auto=old.Is("auto")};
     back=null;
    }
   }else if(rule==null)back=null;
   if(pending!=null){pending.Was=App;pending.Back=wasBack;}
   App=app;quiet=0;
   if(pending!=null){if(e.InUse(pending.Profile,s))pending=null;else{pending.At=now;pending.Id=Guid.NewGuid().ToString("N");}}
  }
  var x=pending;if(x==null){Offer=null;return;}
  bool late=(now-x.At).TotalSeconds>(x.Auto?120:300);
  if(s==null || !s.On || late){if(x.Auto && late)Say("Did not switch for "+x.App+": the connection stayed busy.");pending=null;Offer=null;return;}
  bool go;
  if(x.Auto){quiet=bits!=null && bits<1e6?quiet+1:0;go=quiet>=5;}
  else{
   Offer=Js.Make(("id",x.Id),("app",x.App),("profile",x.Profile),("opened",x.Opened));if(x.Job!=null)Offer["city"]=backCity;string answer=user.Text("AppAnswer");
   if(answer==x.Id+" no"){pending=null;Offer=null;return;}
   go=answer==x.Id+" yes";
  }
  if(go && Send(x.Job??Connect(x.Profile,x.Opened?"program":"programend"))){Say((x.Opened?"Switching for ":"Switching back after ")+x.App+".");pending=null;Offer=null;}
 }
 // A new exit every few hours, within the same profile. Moving drops the connection, so it waits until almost nothing has been
 // moving for over a minute. "flow" is a running average in bits a second. Background traffic comes in bursts and can keep that
 // up all day, so a move that is half an hour late takes eight quiet seconds in a row instead.
 public void Rotate(ObscuraState s,double? bits,DateTime now){
  int hours;int.TryParse(user.Text("RotateHours"),out hours);RotateAt=null;
  if(hours<1 || hours>24 || s==null || !s.On){exit="";flow=1e6;lull=0;return;}
  if(exit!=s.ExitId){
   // The time survives restarting the app, but not a night with the computer off.
   var saved=user.Object("RotateFrom");long ms=new DateTimeOffset(now).ToUnixTimeMilliseconds(),age=saved!=null && saved.S("exit")==s.ExitId?ms-saved.L("time"):-1;
   exit=s.ExitId;flow=1e6;lull=0;
   if(age>=0 && age<=(hours+2)*3600000L)since=now.AddMilliseconds(-age);
   else{since=now;user.Set("RotateFrom",Js.Make(("exit",s.ExitId),("time",ms)));}
  }
  if(bits!=null)flow=.967*flow+.033*bits.Value;
  lull=bits!=null && bits<64000?lull+1:0;
  var due=since.AddHours(hours);RotateAt=new DateTimeOffset(due).ToUnixTimeMilliseconds();
  // A program with its own profile is open, or a question about one is waiting.
  if(now<due || now<hold || App!="" || pending!=null)return;
  if(flow>64000 && (now<due.AddMinutes(30) || lull<8))return;
  // A place chosen without a profile is kept, as below.
  var job=Connect(e.ChosenPlace(s)?"":e.UsedProfile(s),"rotate");job[e.ChosenPlace(s)?"sameCity":"newExit"]=true;job["about"]=hours.ToString();
  if(Send(job)){hold=now.AddMinutes(30);Say("Changing exit, as set under Automation.");}
 }
 // Turned on by the person: a connection that stays slow for a minute moves to another exit within the same profile. One that loses
 // data moves at once, because it hardly works. Otherwise it waits for a few quiet looks, because a large download slows everything down itself.
 // At most every 10 minutes, and less often when moving did not help: then the exits are not the cause.
 string slowExit="";DateTime slowFrom=DateTime.MinValue,slowNext=DateTime.MinValue,slowMoved=DateTime.MinValue;int slowQuiet,slowWait;
 public void Slow(ObscuraState s,Health q,double? bits,DateTime now){
  string here=s!=null && s.On?s.ExitId:"";
  if(user.Text("SlowSwitch")!="1" || here=="" || here!=slowExit || q.State!="slow"){slowExit=here;slowFrom=now;slowQuiet=0;return;}
  slowQuiet=bits!=null && bits<1e6?slowQuiet+1:0;
  // Not while a program with its own profile is open, as with changing exit regularly.
  if((now-slowFrom).TotalSeconds<60 || now<slowNext || App!="" || pending!=null || (q.Reason!="loss" && slowQuiet<5))return;
  // A place chosen without a profile, such as a favourite or a city, is kept: then it is another server in the same city.
  var job=Connect(e.ChosenPlace(s)?"":e.UsedProfile(s),"slow");job[e.ChosenPlace(s)?"sameCity":"newExit"]=true;
  if(!Send(job))return;
  slowWait=slowMoved!=DateTime.MinValue && (now-slowMoved).TotalMinutes<2*Math.Max(30,slowWait)?Math.Min(60,2*slowWait):10;slowMoved=now;slowNext=now.AddMinutes(slowWait);
  Say((q.Reason=="loss"?"The connection keeps losing data":"The connection stays slow")+". Moving to another "+(e.ChosenPlace(s)?"server in the same city.":"exit."));
 }
 // The schedules to run now, in the order of the clock. One missed by more than 10 minutes, because the computer slept, waits for its next day.
 public static JsonObject Due(List<JsonObject> items,DateTime now,JsonNode done,out string stamp){var x=AllDue(items,now,done).FirstOrDefault();stamp=x.Stamp??"";return x.Item;}
 static List<(JsonObject Item,string Stamp)> AllDue(List<JsonObject> items,DateTime now,JsonNode done){
  var all=new List<(JsonObject Item,string Stamp)>();
  foreach(var x in items){
   if(x.IsFalse("on") || !Regex.IsMatch(x.S("id"),@"\A[a-z0-9]{1,16}\z") || !Regex.IsMatch(x.S("time"),@"\A([01][0-9]|2[0-3]):[0-5][0-9]\z") || !Regex.IsMatch(x.S("days"),@"\A[01]{7}\z"))continue;
   if(x.S("kind")=="connect"){if(x.S("profile")!="" && !Regex.IsMatch(x.S("profile"),Engine.ProfilePattern))continue;}
   else if(x.S("kind")=="pause"){if(x.L("minutes")<1 || x.L("minutes")>1440)continue;}
   else if(x.S("kind")=="disconnect"){}
   else if(x.S("kind")!="dns" || x.S("provider")=="network" || !Regex.IsMatch(x.S("provider"),@"\A[a-z0-9-]{3,40}\z"))continue;
   foreach(var day in new[]{now.Date,now.Date.AddDays(-1)}){
    var at=day+TimeSpan.Parse(x.S("time"));double late=(now-at).TotalMinutes;
    if(late<0 || late>=10 || x.S("days")[((int)day.DayOfWeek+6)%7]!='1')continue;
    string s=at.ToString("yyyy-MM-dd HH:mm",System.Globalization.CultureInfo.InvariantCulture);if(done.S(x.S("id"))!=s){all.Add((x,s));break;}
   }
  }
  return all.OrderBy(x=>x.Stamp,StringComparer.Ordinal).ToList();
 }
 public void Schedule(ObscuraState s,string dnsNow,DateTime now){
  var items=user.Rows("Schedules");if(items.Count==0)return;
  var done=user.Object("ScheduleRuns");bool waits=false;
  // One at a time. While one for the VPN has to wait, so do the later ones for the VPN, but not a change of DNS.
  foreach(var (x,stamp) in AllDue(items,now,done))if(!waits || x.S("kind")=="dns"){if(Run(x,stamp,items,done,s,dnsNow))return;waits=true;}
 }
 // False when it has to wait for Obscura.
 bool Run(JsonObject x,string stamp,List<JsonObject> items,JsonNode done,ObscuraState s,string dnsNow){
  bool skip;JsonObject job;string text;
  if(x.S("kind")=="connect"){
   skip=e.InUse(x.S("profile"),s);job=Connect(x.S("profile"),"schedule");text="Scheduled for "+x.S("time")+": connecting"+(x.S("profile")==""?"":" with "+x.S("profile"))+".";
  }else if(x.S("kind")=="disconnect"){
   if(s==null)return false;                           // No answer yet: in a moment.
   skip=s.State=="disconnected";job=Js.Make(("action","disconnect"),("why","schedule"));text="Scheduled for "+x.S("time")+": disconnecting.";
   if(skip && PausedUntil(e)>0){user.Delete(Engine.PauseName);Say("Scheduled for "+x.S("time")+": the VPN stays off.");}
  }else if(x.S("kind")=="pause"){
   if(s==null || s.State=="connecting")return false;  // Reconnecting: once that is done.
   skip=!s.On;
   // Paused already: never shorter than what was planned. The way back stays.
   if(skip && PausedUntil(e)>0){
    var now1=user.Object(Engine.PauseName);long until=p.Unix+60000L*x.L("minutes");
    if(until>now1.L("until")){now1["until"]=until;now1["minutes"]=x.L("minutes");foreach(var k in new[]{"signin","sent","tries","next"})now1.Remove(k);user.Set(Engine.PauseName,now1);Say("Scheduled for "+x.S("time")+": the pause is longer.");}
   }
   job=Js.Make(("action","disconnect"),("minutes",x.L("minutes")),("why","schedule"));text="Scheduled for "+x.S("time")+": pausing the VPN.";
  }else{skip=dnsNow==x.S("provider");job=Js.Make(("action","dns"),("mode","set"),("provider",x.S("provider")),("why","schedule"));text="Scheduled for "+x.S("time")+": changing DNS.";}
  job["about"]=x.S("time");
  if(!skip){if(!Send(job))return true;Say(text);}
  // Keep only schedules that still exist.
  var runs=new JsonObject();foreach(var i in items)if(i.S("id")!="" && done.S(i.S("id"))!="")runs[i.S("id")]=done.S(i.S("id"));
  runs[x.S("id")]=stamp;user.Set("ScheduleRuns",runs);return true;
 }
}

public sealed partial class Engine {
 // True while a Hopscura job runs, and with "after" for 15 seconds after it.
 public bool JobRunning(bool after){
  var job=Js.Object(Files.TryRead(InData("run.json")));if(job==null)return false;
  if(job.L("done")>0)return after && Math.Abs(P.Unix-job.L("done"))<15000;
  return P.Unix-job.L("time")<1200000 && P.Alive((int)job.L("pid"));
 }
 // Queues a job for the helper, as the app and the keys do. False when another one is running.
 public bool SendJob(JsonObject job){
  if(P.JobBusy() || JobRunning(false))return false;
  string path=InData("request.json");job["origin"]="network";
  // A request nobody picked up would block every later one.
  try{
   if(File.Exists(path) && Math.Abs((DateTime.UtcNow-File.GetLastWriteTimeUtc(path)).TotalSeconds)>20)File.Delete(path);
   using(var s=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){var b=Encoding.UTF8.GetBytes(Js.Text(job));s.Write(b,0,b.Length);}
  }catch(IOException){return false;}
  P.StartJob();return true;
 }
}
}
