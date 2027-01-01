using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Hopscura {
// Faults found in 1.6.0, each with the test that showed it.
static partial class Tests {
 const BindingFlags Any=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
 static FakePlatform Known(FakePlatform p){Lists(p,FakePlatform.Entries,FakePlatform.Exits.Select(x=>{var o=(JsonObject)x.DeepClone();o["provider_id"]=x.S("id");return o;}).ToArray(),Mull(new[]{M("old-exit","9.9.9.1","Mullvad"),M("old-spare","9.9.9.2"),M("new-exit","9.9.9.3"),M("other-exit","9.9.9.4")},("de-x",52.5,13.4),("fr-x",48.8,2.3),("nl-x",52.3,4.9)));return p;}
 static string Typed(Engine e,Route r,string keys){
  var said=new StringWriter();var o=Console.Out;var i=Console.In;Console.SetOut(said);Console.SetIn(new StringReader(string.Join("\n",keys.Split(' '))+"\n"));
  try{typeof(Program).GetMethod("Menu",Any).Invoke(null,new object[]{e,r});}finally{Console.SetOut(o);Console.SetIn(i);}return said.ToString();
 }
 static Engine MenuEngine(FakePlatform p){Known(p);var e=Make(p);e.AskPick=b=>"1";e.SetRules(Rules.Make("","GB"));e.Out=(t,c)=>Console.WriteLine(t);return e;}
 // docs/terminal.md: D and G only toggle, R "applies at once and stays".
 static void MenuKeeps(string keys,string what){
  var p=new FakePlatform();var e=MenuEngine(p);Same(2,p.Blocks.Count,"Blocked before");string said=Typed(e,new Route{HomeCode="NL",HomeSet=true,Rules=e.NextRules()},keys);
  Must(p.Wanted.Count>0,"No connection was made: "+said);
  Must(e.SavedRules().Exclude.Split(',').Contains("GB"),what+": the rule 'never enter through GB' is gone. Rules now: "+Js.Text(e.SavedRules().Json())+", blocked servers: "+p.Blocks.Count);
 }
 static void TestMenu(){
  MenuKeeps("M 2 Q","2");MenuKeeps("M G 2 Q","G, then 2");MenuKeeps("M D 2 Q","D, then 2");MenuKeeps("M D D 2 Q","D on and off again, then 2");
  var p=new FakePlatform();var e=MenuEngine(p);e.SetRules(new Rules());
  // R asks three questions: allow, never, one server.
  Typed(e,new Route{HomeCode="NL",HomeSet=true},"M D R  GB  2 Q");Must(p.Wanted.Count>0,"No connection");
  Must(e.SavedRules().Exclude.Split(',').Contains("GB"),"D, then R with 'never GB', then 2: the rule did not stay. Rules now: "+Js.Text(e.SavedRules().Json()));
  // Off again also ends what is saved.
  p=new FakePlatform();e=MenuEngine(p);Typed(e,new Route{HomeCode="NL",HomeSet=true,Rules=e.NextRules()},"M D 2 D 2 Q");Must(!e.SavedRules().Split && e.SavedRules().Exclude=="GB","Different countries stayed on, or left a country behind: "+Js.Text(e.SavedRules().Json()));
 }
 // -Monitor -AutoSwitch. Nothing gets through the tunnel, so the connection counts as failing.
 static List<string> Switched(string start,Action<Engine> set,params (string,string)[] options){
  var p=new FakePlatform();p.Exit=FakePlatform.Exits.First(x=>x.S("id")==start);p.Site=u=>null;Known(p);var e=Make(p);set(e);
  var given=(Dictionary<string,string>)typeof(Program).GetField("given",Any).GetValue(null);given.Clear();given["Monitor"]="1";given["AutoSwitch"]="1";given["CountryCode"]="DE";foreach(var x in options)given[x.Item1]=x.Item2;
  string stop=Path.Combine(e.Data,"cancel");e.CancelFile=stop;p.Cancel=stop;var said=new StringWriter();e.Out=(t,c)=>said.WriteLine(t);
  var o=Console.Out;Console.SetOut(said);var limit=new System.Threading.Timer(x=>{File.WriteAllText(stop,"");},null,6000,-1);
  // Ends itself a little after the switch.
  e.User.Saving=n=>{if(n=="ActiveProfile")File.WriteAllText(stop,"");};
  try{typeof(Program).GetMethod("Work",Any).Invoke(null,new object[]{e});}catch(TargetInvocationException x) when(x.InnerException is OperationCanceledException){}finally{Console.SetOut(o);limit.Dispose();given.Clear();}
  if(p.Wanted.Count==0)throw new Exception("Did not switch: "+said);return p.Wanted;
 }
 static void TestAutoLocal(){
  var to=Switched("old-exit",e=>e.Profiles.Set("Home","{\"where\":\"Local\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}"),("ProfileName","Home"));
  Must(to[0].StartsWith("old"),"A profile for exits in Germany was moved to "+to[0]+", which is in France");
 }
 static void TestAutoSame(){
  var to=Switched("new-exit",e=>{},("Where","International"),("PrivacyMode","1"));Must(to[0]!="new-exit","Said it switches, but chose the failing exit again: "+string.Join(", ",to));
 }
 // Something else changed Hopscura's firewall rule.
 static void TestEditedReset(){var p=new FakePlatform();var e=Make(p);e.SetRules(Rules.Make("","GB"));p.Edited=true;string why="";try{e.Firewall("reset");}catch(Exception x){why=x.Message;}Must(why=="" && p.Blocks.Count==0 && !p.Edited,"Restore defaults cannot repair it: "+why);
  // A connection that fails: the earlier rules come back, with addresses worked out again.
  p=new FakePlatform();e=Make(p);e.SetRules(Rules.Make("","GB"));p.Edited=true;p.Silent.Add("new-exit");Refused(()=>e.ConnectExit(new Route{HomeCode="NL",Rules=Rules.Make("","DE")},new Ranked{Exit=new Server{Id="new-exit",Name="new-exit",City="x",Code="FR"}}),"silent exit");
  Must(e.SavedRules().Exclude=="GB" && p.Blocks.Count==2,"Going back after an edited rule left "+p.Blocks.Count+" blocked, with "+Js.Text(e.SavedRules().Json()));
 }
 static void TestEditedRemove(){var p=new FakePlatform{Dns1=new FakeWinDns()};var e=Make(p);e.SetRules(Rules.Make("","GB"));p.Edited=true;string why="";try{e.Cleanup();}catch(Exception x){why=x.Message;}Must(why=="","Removing the helper stops halfway: "+why);}
 // Obscura had chosen the exit itself. A switch fails, and going back gives another exit of its choice.
 static void TestUndoAuto(){
  var p=new FakePlatform{Auto="other-exit"};var e=Make(p);p.Silent.Add("new-exit");string why=Refused(()=>e.ConnectExit(new Route{HomeCode="NL"},new Ranked{Exit=new Server{Id="new-exit",Name="new-exit",City="x",Code="FR"}}),"silent exit");
  Must(e.State().On,"Not connected at all: "+why);Must(!why.Contains("Connect again") && !why.Contains("earlier connection is back"),"Connected to "+e.State().Server+", but it says: "+why);
 }
 static Engine Watched(FakePlatform p,int looks,Action<int,Engine> each){
  var e=Make(p);e.StatusFile=Path.Combine(e.Data,"state.json");e.HeartbeatFile=Path.Combine(e.Data,"heartbeat");int n=0;e.KeepWatching=()=>{File.WriteAllText(e.HeartbeatFile,"");File.SetLastWriteTime(e.HeartbeatFile,p.Now);each(n,e);return n++<looks;};e.Monitor();return e;}
 static void TestLinkedInUse(){
  var p=new FakePlatform{Network="Work"};int jobs=0;Watched(p,60,(n,e)=>{if(n==0){e.Profiles.Set("EU","{}");e.User.Set("Networks","[{\"network\":\"Work\",\"profile\":\"EU\"}]");e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"EU\"}");}string f=Path.Combine(e.Data,"request.json");if(File.Exists(f)){jobs++;File.Delete(f);}});
  // Another profile is in use, so the link counts.
  p=new FakePlatform{Network="Work"};int linked=0;Watched(p,60,(n,e)=>{if(n==0){e.Profiles.Set("EU","{}");e.User.Set("Networks","[{\"network\":\"Work\",\"profile\":\"EU\"}]");e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"Other\"}");}string f=Path.Combine(e.Data,"request.json");if(File.Exists(f)){linked++;File.Delete(f);}});Same(1,linked,"Connects with the linked profile");
  Same(0,jobs,"Connected with this network's profile already, and opening the app reconnects. Jobs");
 }
 static int Scheduled(string service){
  var p=new FakePlatform{ServiceNow=service,Vpn="disconnected",Exit=null,Entry=null};int jobs=0;Watched(p,60,(n,e)=>{if(n==0)e.User.Set("Schedules","[{\"id\":\"a\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"connect\",\"profile\":\"\",\"on\":true}]");string f=Path.Combine(e.Data,"request.json");if(File.Exists(f)){jobs++;File.Delete(f);}});return jobs;}
 static void TestScheduleStopped(){Same(1,Scheduled("running"),"Scheduled connects");Same(1,Scheduled("stopped"),"Scheduled connects while Obscura's service is stopped, which connecting would start");}
 static void TestNoSuchRank(){var p=Known(new FakePlatform());var e=Make(p);var said=new List<string>();e.Out=(t,c)=>said.Add(t);string why="";try{e.RankAndAct(new Route{HomeCode="NL",HomeSet=true,Privacy=true},false,"9");}catch(Exception x){why=x.Message;}Must(p.Wanted.Count>0 || why!="","-Action 9 with 4 exits: nothing happened and it ended as a success. Last line: "+said.Last());}
 static void TestLanStopped(){var p=new FakePlatform{ServiceNow="stopped"};var e=Make(p);string why="";try{e.Setting("lan",true);}catch(Exception x){why=x.Message;}Must(why=="" || !p.LanAccess(e.Machine),"It says the change failed ("+why+"), but it was kept");}
 static void TestLedgerTwice(){
  var e=Make(new FakePlatform());var l=new Ledger(e.User);var t=new DateTime(2026,12,21,20,0,0);for(int i=0;i<=6;i++)l.Moment(t.AddSeconds(i*10),"connected","x-1",false);l.Add("x-1",20,t);
  int fails=5;e.User.Saving=n=>{if(n=="ExitHours" && fails-->0)throw new IOException("in use");};for(int i=0;i<6;i++)try{l.Save(t.AddSeconds(61+i));}catch(IOException){}
  Same(60,e.User.Rows("Days")[0].L("up"),"Seconds connected, after five saves that failed halfway");
 }
 // Different countries for each hop, with one allowed entry country that has a server and one that has none.
 static void TestSeparateOneLeft(){
  var p=new FakePlatform();var e=Make(p);Lists(p,FakePlatform.Entries,new[]{X("nl-ams","nl","ams"),X("fr-par","fr","par")},Mull(new[]{M("nl-ams"),M("fr-par","9.9.9.8")},("de-ber",52.5,13.4),("nl-ams",52.3,4.9),("fr-par",48.8,2.3)));
  string why="";try{e.RankAndAct(new Route{HomeCode="DE",HomeSet=true,Privacy=true,Separate=true,Rules=Rules.Make("NL,LU","")},false,"1");}catch(Exception x){why=x.Message;}
  Must(p.Wanted.Contains("fr-par"),"fr-par fits the rules, but the whole connect failed: "+why);
 }
 // A program with its own profile closes. The connection from before was a favourite, with other rules than the profile's.
 static void TestProgramBack(){
  var a=new Auto();Known(a.P);var e=a.E;string exe=Os.Win?".exe":"",rules="{\"where\":\"International\",\"countries\":\"FR\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false,\"strict\":true}";
  e.Profiles.Set("Game",rules);e.Profiles.Set("Travel",rules);e.User.Set("LastProfile","\"Travel\"");e.User.Set("AppProfiles","[{\"app\":\"game"+exe+"\",\"profile\":\"Game\",\"auto\":false}]");
  e.SetRules(Rules.Make("","GB"));e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"\"}");
  Action<int> look=s=>{a.A.Programs(e.State(),0,a.T.AddSeconds(s));if(a.A.Offer!=null)e.User.Set("AppAnswer",a.A.Offer.S("id")+" yes");};
  Action<JsonObject> run=job=>{File.WriteAllText(Path.Combine(e.Data,"request.json"),Js.Text(job));var own=new Engine(a.P,e.Data,Path.Combine(Path.GetDirectoryName(e.Data),"settings"),Path.Combine(Path.GetDirectoryName(e.Data),"machine"));   // Each job is a process of its own.
   Job.Run(own);Same("connected",Status(own).S("stage"),"The job "+Js.Text(job)+" ended with '"+Status(own).S("text")+"'. Stage");};
  a.P.Running.Add("game");look(0);look(6);Same(1,a.Sent.Count,"Jobs after opening");run(a.Sent[0]);Must(e.State().ExitId=="new-exit" && e.SavedRules().Strict && a.P.Blocks.Count==0,"The program's profile is not in use");
  a.P.Running.Clear();look(12);Must(a.A.Offer.S("profile")=="" && a.A.Offer.S("city")!="","The question does not say where it goes: "+Js.Text(a.A.Offer));look(13);Same(2,a.Sent.Count,"Jobs after closing");run(a.Sent[1]);
  Must(e.State().ExitId=="old-exit" && e.SavedRules().Exclude=="GB" && !e.SavedRules().Strict && a.P.Blocks.Count==2,"Went back to "+e.State().ExitId+", with "+Js.Text(e.SavedRules().Json()));
 }
}
}
