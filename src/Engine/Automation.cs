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
 sealed class Pending {public string Profile,App,Id;public JsonObject Job;public bool Auto,Opened;public DateTime At;}
 readonly Engine e;readonly Platform p;readonly Values user;
 public Automation(Engine engine){e=engine;p=e.P;user=e.User;}
 public Func<JsonObject,bool> Send;                     // The tests listen here.
 List<string> running=new List<string>();DateTime runningAt=DateTime.MinValue;
 public string Note="",App="",Guarded="";public long NoteAt;public JsonObject Offer;
 // What to go back to when a program closes: a profile, or with "" the exit and rules in backTo.
 string back;JsonObject backTo;string backCity="";Pending pending;int quiet;Try guard;
 string exit="";DateTime since=DateTime.MinValue,hold=DateTime.MinValue;double flow=1e6;int lull;public long? RotateAt;
 public bool Waiting {get{return pending!=null;}}
 void Say(string text){Note=text;NoteAt=p.Unix;}
 public static JsonObject Connect(string profile,string why){
  return string.IsNullOrEmpty(profile)?Js.Make(("action","connect"),("where","International"),("privacyMode",true),("why",why)):Js.Make(("action","connect"),("profile",profile),("why",why));
 }

 // On joining a network that is not trusted, connect once. Disconnecting or cancelling by hand afterwards is respected.
 // One that failed is tried again after 1, 2, 5 and 10 minutes: a hotel's sign-in page can block everything at first.
 // service: "stopped" when Obscura's service is and connecting starts it. binding: the profile linked to this network. The link asks
 // for the first connection itself, and only the tries after it come from here.
 public void Guard(string network,ObscuraState s,string service,DateTime now,string binding=""){
  if(user.Text("NetworkGuard")!="1" || string.IsNullOrEmpty(network) || Trusted().Contains(network)){Guarded="";guard=null;return;}
  if(Guarded==network)return;
  if(guard==null || guard.Network!=network)guard=new Try{Network=network};
  if(s!=null && s.On){Guarded=network;return;}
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
  long sent=p.Unix;
  if(Send(Connect(string.IsNullOrEmpty(binding)?e.LastProfile():e.ProfileNow(binding),"guard"))){
   guard.Sent=sent;guard.Next=now.AddMinutes(new[]{1,2,5,10,1}[guard.Count++]);
   Say((guard.Count>1?"Trying again to connect":"Connecting")+" because this network is not trusted.");
  }
 }
 List<string> Trusted(){var a=Js.Parse(user.Get("TrustedNetworks")) as JsonArray;return a==null?new List<string>():a.Select(Js.Plain).ToList();}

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
  var rules=user.Rows("AppProfiles").Where(r=>!r.IsFalse("on")).ToList();      // A paused one counts as removed.
  if(rules.Count>0 && (now-runningAt).TotalSeconds>=5){running=p.Programs();runningAt=now;}
  var rule=rules.Count>0?Rule(rules,running):null;string app=rule.S("app");
  // While Obscura is connecting, it is too early to say. The same goes for a program that closes then.
  if(app!=App && (s==null || s.State!="connecting")){
   pending=null;Offer=null;
   if(s!=null && s.On){
    if(rule!=null){if(back==null){back=e.MadeWith(s);backTo=back==""?e.SameAgain(s):null;if(back=="" && backTo==null)back=e.UsedProfile(s);backCity=s.ExitCity;}pending=new Pending{Profile=rule.S("profile"),App=app,Auto=rule.Is("auto"),Opened=true};}
    else if(back!=null){
     var old=rules.FirstOrDefault(r=>r.S("app")==App);
     // Only undo a switch that happened and is still in use.
     if(old!=null && e.InUse(old.S("profile"),s))pending=new Pending{Profile=back,Job=backTo,App=App,Auto=old.Is("auto")};
     back=null;
    }
   }else if(rule==null)back=null;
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
  var job=Connect(e.UsedProfile(s),"rotate");job["newExit"]=true;job["about"]=hours.ToString();
  if(Send(job)){hold=now.AddMinutes(30);Say("Moving to a new exit, as set under Automation.");}
 }
 // The schedule to run now. One missed by more than 10 minutes, because the computer slept, waits for its next day.
 public static JsonObject Due(List<JsonObject> items,DateTime now,JsonNode done,out string stamp){
  stamp="";
  foreach(var x in items){
   if(x.IsFalse("on") || !Regex.IsMatch(x.S("id"),@"\A[a-z0-9]{1,16}\z") || !Regex.IsMatch(x.S("time"),@"\A([01][0-9]|2[0-3]):[0-5][0-9]\z") || !Regex.IsMatch(x.S("days"),@"\A[01]{7}\z"))continue;
   if(x.S("kind")=="connect"){if(x.S("profile")!="" && !Regex.IsMatch(x.S("profile"),Engine.ProfilePattern))continue;}
   else if(x.S("kind")!="dns" || x.S("provider")=="network" || !Regex.IsMatch(x.S("provider"),@"\A[a-z0-9-]{3,40}\z"))continue;
   foreach(var day in new[]{now.Date,now.Date.AddDays(-1)}){
    var at=day+TimeSpan.Parse(x.S("time"));double late=(now-at).TotalMinutes;
    if(late<0 || late>=10 || x.S("days")[((int)day.DayOfWeek+6)%7]!='1')continue;
    string s=at.ToString("yyyy-MM-dd HH:mm",System.Globalization.CultureInfo.InvariantCulture);if(done.S(x.S("id"))!=s){stamp=s;return x;}
   }
  }
  return null;
 }
 public void Schedule(ObscuraState s,string dnsNow,DateTime now){
  var items=user.Rows("Schedules");if(items.Count==0)return;
  var done=user.Object("ScheduleRuns");string stamp;var x=Due(items,now,done,out stamp);if(x==null)return;
  bool skip;JsonObject job;string text;
  if(x.S("kind")=="connect"){
   skip=e.InUse(x.S("profile"),s);job=Connect(x.S("profile"),"schedule");text="Scheduled for "+x.S("time")+": connecting"+(x.S("profile")==""?"":" with "+x.S("profile"))+".";
  }else{skip=dnsNow==x.S("provider");job=Js.Make(("action","dns"),("mode","set"),("provider",x.S("provider")),("why","schedule"));text="Scheduled for "+x.S("time")+": changing DNS.";}
  job["about"]=x.S("time");
  if(!skip){if(!Send(job))return;Say(text);}
  // Keep only schedules that still exist.
  var runs=new JsonObject();foreach(var i in items)if(i.S("id")!="" && done.S(i.S("id"))!="")runs[i.S("id")]=done.S(i.S("id"));
  runs[x.S("id")]=stamp;user.Set("ScheduleRuns",runs);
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
