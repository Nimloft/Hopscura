using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {
// What happens when something goes wrong halfway. Each action that moves the VPN runs once without trouble,
// to count its steps. Then again for every step, with that step failing once, failing from then on, or Cancel pressed during it.
// Afterwards you must be where it says you are: at the new exit, back on the earlier connection with its rules, or told that going
// back did not work.
static partial class Tests {
 const string OldRules="{\"only\":\"\",\"exclude\":\"GB\"}",StrictRules="{\"only\":\"\",\"exclude\":\"GB,DE\",\"split\":true,\"strict\":true,\"exitCountry\":\"DE\",\"baseOnly\":\"\",\"baseExclude\":\"GB\"}";
 sealed class Act {public string Name,Ends,From=OldRules,Silent="";public Action<Engine,Route> Run;public bool Off,Strict,First,Hung,Entry,Finishes,Test;}
 static Ranked Row(string id){return new Ranked{Exit=new Server{Id=id,Name=id,City="x",Code="FR"}};}
 static string OneCase(Act a,string mode,int at,out FakePlatform p){
  p=new FakePlatform{Mode=mode,At=at,Fast=a.Ends,Silent=new List<string>{a.Silent},Blocks=new List<string>{"1.0.0.1","1.1.1.1"},ServiceNow=a.Hung?"stopped":"running"};
  if(a.Off){p.Vpn="disconnected";p.Exit=p.Entry=null;}
  var e=Make(p);e.Machine.Set("RelayPolicy",a.From);e.StatusFile=Path.Combine(e.Data,"status.json");e.CancelFile=p.Cancel=Path.Combine(e.Data,"cancel");
  var w=p;e.Machine.Saving=n=>{if(n=="RelayPolicy")w.Step("registry");};
  // The new connection has other rules, so going back has to change them too.
  var r=new Route{Rules=Rules.Make("","NL"),Strict=a.Strict,Separate=a.Strict,PerVisit=2,SpeedMB=0,Rounds=1};
  if(a.Off)p.Blocks=new List<string>{"1.0.0.1","1.1.1.1"};
  string why="";bool gaveUp=false;try{a.Run(e,r);}catch(OperationCanceledException x){why=x.Message;gaveUp=true;}catch(Exception x){why=x.Message;}
  bool pressed=mode.StartsWith("cancel") && p.Pressed;p.Settle();                // Let whatever was asked for last finish.
  string here=p.Vpn=="connected"?p.Exit.S("id"):p.Vpn,before=a.Off?"disconnected":"old-exit";var said=Status(e);var now=e.SavedRules();
  if(why==""){
   if(said.S("stage")!="connected" || said.S("exit")!=here)return "said "+said.S("stage")+" "+said.S("exit")+", but you are at: "+here;
   // When one exit of a test cannot be used, the other may win.
   if(here!=a.Ends && (mode=="none" || !a.Test))return "ended at the wrong exit: "+here;
   if(!now.Allows(p.Entry))return "said it worked, through an entry server the rules do not allow";
   if(a.Entry && p.Entry.S("id")=="AMS-001")return "said it worked, but the entry server is the same";
   if(pressed && !a.Finishes && p.LastWork>=at)return "ignored Cancel";
   return "";
  }
  if(mode=="none")return "failed without a reason: "+why;
  bool admits=Regex.IsMatch(why,"could not be put back|could not disconnect again|or go back to the old one|could not reconnect. Connect again");
  if(mode=="cancel" && !gaveUp)return "Cancel ended in an error: "+why;
  // A first connection that fails has nothing to go back to. Obscura may keep trying, and nothing is claimed.
  if(a.Off && !a.Test && !gaveUp)return "";
  if(here!=before)return admits?"":"left you at "+here+", and only said: "+why;
  // With one failure, everything needed for going back works, so the rules must be back too and nothing may be left to do.
  if(mode=="lasting" || mode=="cancel, then stuck")return "";
  if(admits)return "went back, but said it did not: "+why;
  if(!a.Off){
   var old=Rules.Of(Js.Object(a.From));
   if(Js.Text(now.Json())!=Js.Text(old.Json()))return "went back with other rules: "+Js.Text(now.Json());
   if(string.Join(",",p.Blocks.OrderBy(x=>x))!="1.0.0.1,1.1.1.1")return "went back with other blocked servers: "+string.Join(",",p.Blocks);
   if(!old.Allows(p.Entry))return "went back through "+p.Entry.S("id")+", which the rules do not allow";
  }
  return "";
 }
 static void TestFailures(){
  Action<Engine,Route> next=(e,r)=>e.ConnectExit(r,Row("new-exit"),new List<Ranked>{Row("other-exit")}),connect=(e,r)=>e.ConnectExit(r,Row("new-exit")),test=(e,r)=>e.TestExits(r,new List<Ranked>{Row("new-exit"),Row("other-exit")});
  var actions=new[]{new Act{Name="Connect",Run=connect,Ends="new-exit"},new Act{Name="Connect from strict rules",Run=connect,Ends="new-exit",From=StrictRules},new Act{Name="Connect with strict and different countries",Run=connect,Ends="new-exit",Strict=true},
   new Act{Name="Connect while disconnected",Run=connect,Ends="new-exit",Off=true},new Act{Name="Connect after the service hung",Run=(e,r)=>{e.StartService();connect(e,r);},Ends="new-exit",Off=true,First=true,Hung=true},
   new Act{Name="Connect as last time",Run=(e,r)=>e.ConnectLast(),Ends="old-exit",Off=true},
   new Act{Name="Connect, first exit silent",Run=next,Ends="other-exit",Silent="new-exit"},new Act{Name="Connect, first exit silent, strict",Run=next,Ends="other-exit",Silent="new-exit",From=StrictRules,Strict=true},new Act{Name="Connect while disconnected, first exit silent",Run=next,Ends="other-exit",Silent="new-exit",Off=true},
   new Act{Name="Exit test, first wins",Run=test,Ends="new-exit",Test=true},new Act{Name="Exit test, last wins",Run=test,Ends="other-exit",Test=true},new Act{Name="Exit test with strict rules",Run=test,Ends="other-exit",From=StrictRules,Strict=true,Test=true},
   new Act{Name="Exit test while disconnected",Run=test,Ends="other-exit",Off=true,Test=true},new Act{Name="New entry",Run=(e,r)=>e.NewEntry(),Ends="old-exit",Entry=true},new Act{Name="New entry from strict rules",Run=(e,r)=>e.NewEntry(),Ends="old-exit",Entry=true,From=StrictRules},
   new Act{Name="Reconnect",Run=(e,r)=>e.Setting("reconnect",false),Ends="old-exit",Finishes=true},new Act{Name="Reconnect with strict rules",Run=(e,r)=>e.Setting("reconnect",false),Ends="old-exit",From=StrictRules,Finishes=true}};
  var wrong=new Dictionary<string,List<string>>();FakePlatform p;
  foreach(var a in actions){
   Action<string,int,int> run=(mode,at,count)=>{checks++;string found=OneCase(a,mode,at,out p);if(found=="")return;string k=a.Name+": "+found;if(!wrong.ContainsKey(k))wrong[k]=new List<string>();wrong[k].Add(at==0?mode:mode+" at step "+at+" of "+count+" ("+p.Kind+")");};
   run("none",0,0);OneCase(a,"none",0,out p);int n=p.Steps;
   foreach(var mode in new[]{"once","lasting","cancel","cancel, then stuck"})for(int at=1;at<=n;at++)run(mode,at,n);
   run("dead",0,0);run("refused",0,0);
  }
  Must(wrong.Count==0,wrong.Count+" kinds of trouble\n"+string.Join("\n",wrong.Take(25).Select(x=>"  "+x.Key+"\n      "+string.Join("; ",x.Value.Take(4)))));
 }

 // ---- An exit that does not answer: with one Hopscura picked, the next in the ranking gets its turn. One you chose is never swapped.
 static void TestSilentExit(){
  Func<string[],string,(FakePlatform,Engine,string,double)> go=(silent,pick)=>{
   var p=new FakePlatform{Silent=silent.ToList(),Blocks=new List<string>{"1.0.0.1","1.1.1.1"}};var e=Make(p);e.StatusFile=Path.Combine(e.Data,"status.json");e.Machine.Set("RelayPolicy",OldRules);
   var row=Row("new-exit");double from=p.Seconds;string why="";
   try{if(pick=="chosen")e.ConnectExit(new Route{Rules=Rules.Make("","GB")},row);else e.ConnectExit(new Route{Rules=Rules.Make("","GB")},row,new List<Ranked>{Row("other-exit"),Row("old-spare"),Row("fourth")});}catch(Exception x){why=x.Message;}
   return (p,e,why,p.Seconds-from);
  };
  var a=go(new[]{"new-exit"},"");Same("",a.Item3,"The next one works");Same("other-exit",a.Item1.Exit.S("id"),"Went to the next");Same("other-exit",Status(a.Item2).S("exit"),"Said where it is");
  Same("other-exit",a.Item2.User.Object("ActiveProfile").S("exit"),"Remembered where it is");Must(a.Item4<20,"It took "+a.Item4+" s to move on");
  var b=go(new[]{"new-exit","other-exit"},"");Same("old-spare",b.Item1.Exit.S("id"),"The third gets a turn");
  var c=go(new[]{"new-exit","other-exit","old-spare"},"");Same("old-exit",c.Item1.Exit.S("id"),"Went back");Must(c.Item3.Contains("Your earlier connection is back"),"Said: "+c.Item3);Must(!c.Item1.Wanted.Contains("fourth"),"Tried a fourth");
  Same(OldRules,Js.Text(Js.Make(("only",c.Item2.SavedRules().Only),("exclude",c.Item2.SavedRules().Exclude))),"The rules are back");
  var d=go(new[]{"new-exit"},"chosen");Same("old-exit",d.Item1.Exit.S("id"),"Chosen: went back");Must(!d.Item1.Wanted.Contains("other-exit"),"Swapped a chosen exit");Must(d.Item4>=45,"Gave up on a chosen exit after "+d.Item4+" s");
 }

 // ---- Where the kill switch is Obscura's own, it ends with a disconnect. Then programs use the normal connection until the VPN is back.
 static void TestNoGap(){
  Action<Engine> strict=e=>{var x=Row("old-exit");x.Exit.Code="DE";e.ConnectExit(new Route{Strict=true,Separate=true},x);};
  // Obscura is slow to leave the exit on the way. That one is not the end.
  foreach(bool strict1 in new[]{false,true}){var x=new FakePlatform{Own=true,Linger=6};var e=Make(x);e.StatusFile=Path.Combine(e.Data,"status.json");if(strict1)e.Machine.Set("RelayPolicy",StrictRules);e.Setting("reconnect",false);Same("old-exit",x.Exit.S("id"),"Ended on the exit on the way");Same("old-exit",Status(e).S("exit"),"Reported the exit on the way");}
  var all=new (string,Action<Engine>)[]{("New entry",e=>e.NewEntry()),("Reconnect",e=>e.Setting("reconnect",false)),("The same exit with other rules",strict)};
  foreach(var c in all){
   var p=new FakePlatform{Own=true};var e=Make(p);c.Item2(e);
   Same("old-exit",p.Exit==null?"none":p.Exit.S("id"),c.Item1+", exit");
   Must(p.Vpn=="connected" && p.Drops==0,c.Item1+": disconnected "+p.Drops+" times, so programs could use the normal connection");
   if(c.Item1=="New entry")Must(p.Entry.S("id")!="AMS-001","New entry kept the entry server");
  }
  // On Windows the kill switch is Hopscura's and stays on, so nothing changes there.
  var w=new FakePlatform();Make(w).NewEntry();Must(w.Drops==1,"Windows: "+w.Drops+" disconnects");
 }

 // ---- DNS and the kill switch: whatever fails, what is in use is one whole thing, and what was said about it is true
 static void TestDnsFailures(){
  var cases=new (string,string,string)[]{("DNS to another provider","quad9","cloudflare"),("DNS from Obscura to a provider","","quad9"),("DNS spread over providers","quad9","spread"),("DNS back to Obscura","quad9","obscura")};
  var wrong=new List<string>();
  foreach(var c in cases)foreach(var mode in new[]{"none","once","lasting"}){
   int n=1;for(int at=mode=="none"?0:1;at<=n;at++){
    var w=new FakeWinDns();var p=new FakePlatform{Dns1=w};var e=Make(p);e.StatusFile=Path.Combine(e.Data,"status.json");w.Started=()=>{if(DnsChoice.From(e.Machine.Object("Dns")).Relay!="" && w.Rule1!=null)w.Rule1=Places.Listener;};
    if(c.Item2!="")e.D.Set(DnsChoice.Of(e,Js.Make(("provider",c.Item2))),true);
    p.Steps=0;p.Mode=mode;p.At=at;string why="";try{e.DnsAction("set",Js.Make(("provider",c.Item3)));}catch(Exception x){why=x.Message;}
    if(mode=="none"){n=0;}else if(at==1){var w2=new FakeWinDns();var p2=new FakePlatform{Dns1=w2};var e2=Make(p2);w2.Started=()=>{if(DnsChoice.From(e2.Machine.Object("Dns")).Relay!="" && w2.Rule1!=null)w2.Rule1=Places.Listener;};if(c.Item2!="")e2.D.Set(DnsChoice.Of(e2,Js.Make(("provider",c.Item2))),true);p2.Steps=0;e2.DnsAction("set",Js.Make(("provider",c.Item3)));n=p2.Steps;}
    checks++;p.Mode="none";string at1=c.Item1+", "+mode+" at step "+at+" ("+p.Kind+"): ";var info=e.D.Info();
    if(w.Exposed)wrong.Add(at1+"a server still in use lost its encryption");
    if(why==""){
     if(info.S("provider")!=c.Item3)wrong.Add(at1+"said it worked, but "+info.S("provider")+" is in use");
     else if(c.Item3!="obscura" && !info.Is("encrypted"))wrong.Add(at1+"said it worked, but lookups are not encrypted");
    }else{
     if(mode=="none")wrong.Add(at1+"failed: "+why);
     bool own=w.Rule1=="100.64.0.1" || w.Rule1==Places.Mullvad,back=info.S("provider")=="obscura" && own && !w.Exists;
     if(why.Contains("so Obscura's own is back in use") && !back)wrong.Add(at1+"said that Obscura's own is back, but "+w.Rule1+" is in use");
     // Never plain lookups to a provider that is meant to be encrypted.
     foreach(var ip in w.Rule1.Split(';'))if(DnsList.All.Any(x=>x.Servers.Contains(ip)) && !(w.Doh.ContainsKey(ip) && w.Doh[ip].Auto && !w.Doh[ip].Fallback))wrong.Add(at1+"plain lookups to "+ip);
     // Trying again once everything works must always end well.
     try{e.DnsAction("set",Js.Make(("provider","obscura")));if(w.Exists || e.Machine.Has("Dns") || w.Doh.Count!=1 || w.Doh["9.9.9.9"].Auto)wrong.Add(at1+"left something behind after going back to Obscura DNS");}catch(Exception x){wrong.Add(at1+"cannot go back to Obscura DNS: "+x.Message);}
    }
   }
  }
  // The kill switch: refused by Windows, it does not say that it is on.
  foreach(var vpn in new[]{"connected","disconnected"}){
   var p=new FakePlatform{Vpn=vpn};if(vpn!="connected")p.Exit=p.Entry=null;var e=Make(p);p.KillFails=true;
   if(vpn=="connected"){Refused(()=>e.KillSwitch("on"),"filters Windows refused");Must(!e.KillWanted().On,"Says on after Windows refused");}
   p.KillFails=false;e.KillSwitch("on",true);Same(vpn=="connected"?"on":"ready",e.KillState(vpn),"Kill switch while "+vpn);
   if(vpn=="connected"){
    p.KillFails=true;Refused(()=>e.KillSwitch("on",false),"a change Windows refused");Must(e.KillWanted().On && e.KillWanted().Lan && p.Filters>0,"A refused change turned the kill switch off");p.KillFails=false;
    p.Vpn="connecting";e.KillSwitch("on",false);Must(!e.KillWanted().Lan,"The local network stayed open after choosing to block it");p.Vpn="connected";
   }
   e.KillSwitch("off");Must(p.Filters==0 && !e.KillWanted().On,"Not turned off");
  }
  Must(wrong.Count==0,wrong.Count+" wrong\n  "+string.Join("\n  ",wrong.Take(20)));
 }
}
}
