using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Hopscura {
// Faults found in 1.7.0 after its release, each with the test that showed it.
static partial class Tests {
 // The dial lists exits by where the connection really is, which can be another country than the one set in Windows. It must take what it lists.
 static void Near(FakePlatform p){var m=JsonNode.Parse(p.Pages[Engine.MullvadApi]);foreach(var c in new[]{"nl-amsterdam","gb-london"})m["locations"][c]=Js.Make(("latitude",52.3),("longitude",4.9));p.Pages[Engine.MullvadApi]=Js.Text(m);}
 static void TestDialAbroad(){
  // A computer on UTC, such as GitHub's, is in no country. Then there is nothing to be abroad from, so this gives it one.
  string home=Countries.Home(out bool guessed),zone=Environment.GetEnvironmentVariable("TZ");
  if(!Os.Win && (guessed || home=="")){Environment.SetEnvironmentVariable("TZ","Europe/Berlin");Countries.Forget();try{DialAbroad();}finally{Environment.SetEnvironmentVariable("TZ",zone);Countries.Forget();}}else DialAbroad();
 }
 static void DialAbroad(){
  string there=Countries.Home(out _)=="FR"?"DE":"FR";
  Func<FakePlatform> at=()=>Known(new FakePlatform{Card=new Adapter{Ip="192.0.2.1"},Site=u=>"loc="+there+"\n",Pinged=t=>t.Select(x=>10).ToArray()});
  foreach(var where in new[]{"Local","International"}){
   var p=at();Near(p);var e=Make(p);e.ResultFile=Path.Combine(e.Data,"picker.json");string said=Command(e,("Where",where),("RankOnly","1"));
   var listed=Js.Object(Files.TryRead(e.ResultFile)).Rows("exits").Select(x=>x.S("id")).ToList();Must(listed.Count>0,"The dial lists nothing, so this shows nothing: "+said);
   foreach(var id in listed){
    p=at();Near(p);e=Make(p);File.WriteAllText(Path.Combine(e.Data,"request.json"),Js.Text(Js.Make(("action","connectExit"),("exit",id),("where",where),("countries",""),("exclude",""))));Job.Run(e);
    Same("connected",Status(e).S("stage"),where+", physically in "+there+": the dial listed "+id+", and choosing it says '"+Status(e).S("text")+"'. Stage");
   }
  }
 }
 // CHANGELOG, 1.6.0: "-AutoSwitch stays in the region of your profile".
 static void TestAutoInUse(){
  var to=Switched("old-exit",e=>{e.Profiles.Set("Home",LocalOnly);e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"Home\"}");},("PrivacyMode","1"));
  Must(to[0]=="old-spare","Connected with a profile for exits in Germany, and -Monitor -AutoSwitch went to "+to[0]);
 }
 // docs/terminal.md, -NewEntry: "Skips the ones just used until the next normal connection".
 static void TestSkipEnds(){
  foreach(bool strict in new[]{false,true}){
   var p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null,Blocks=new List<string>{"8.8.8.8"}});var e=Make(p);
   var rules=Rules.Make("","");rules.Skip="AMS-001";if(strict)rules.Set=rules.Strict=true;if(strict)rules.ExitCountry="DE";e.Machine.Set("RelayPolicy",rules.Json());
   e.ConnectLast();Same("",e.SavedRules().Skip,"Connect in the menu"+(strict?", with strict mode":"")+". Still skipped");Must(!p.Blocks.Contains("8.8.8.8"),"AMS-001 is still blocked"+(strict?", with strict mode":""));
   Same(strict,e.SavedRules().Strict,"Strict mode afterwards");
  }
 }
 // CHANGELOG, 1.4.0: a new key "every time Hopscura connects". In the menu, all connections are made by one process.
 static void TestKeyAfterFailure(){
  var p=Known(new FakePlatform{Silent=new List<string>{"new-exit"}});var e=Make(p);e.User.Set("KeyChange","connect");
  Refused(()=>e.ConnectExit(new Route(),Row("new-exit")),"silent exit");Same("old-exit",p.Exit.S("id"),"Went back");
  p.Sent.Clear();e.ConnectExit(new Route(),Row("other-exit"));Same(1,p.Sent.Count(x=>x=="rotateWgKey"),"New keys for the connection after one that failed");
 }
 // Changing the entry server fails and goes back, and the kill switch does not start there.
 static void TestEntryBackKill(){
  int n=1,back=0;
  for(int at=0;at<=n;at++){
   var p=Known(new FakePlatform{Mode="none"});var e=Make(p);e.KillSwitch("on",true);e.StatusFile=Path.Combine(e.Data,"status.json");p.KillFails=true;p.Steps=0;p.At=at;p.Mode=at==0?"none":"once";
   string why="";try{e.NewEntry();}catch(Exception x){why=x.Message;}if(at==0){n=p.Steps;continue;}
   if(!why.Contains("the old rules are back"))continue;back++;Must(why.Contains("kill switch"),"Step "+at+" of "+n+" ("+p.Kind+"): the kill switch did not start again, and it only says: "+why);
  }
  Must(back>0,"It never went back, so this shows nothing");
 }
 // The helper is updated during a pause. Setup stops the DNS service first, so it has to start again to end the pause.
 static void TestUpdateInPause(){
  foreach(string dns in new[]{"obscura","quad9"}){
   var w=new FakeWinDns();var p=new FakePlatform{Dns1=w};var e=Make(p);if(dns!="obscura")e.SetDns(DnsChoice.Of(e,Js.Make(("provider",dns))));string filter=w.Rule1;
   e.D.Pause(5);w.On=false;w.Started=()=>w.On=true;e.D.Again();
   Must(w.ServiceRunning(),dns+": the DNS service does not run after the update, so nothing ends the pause");
   Same("paused",e.D.Info().S("health"),dns+": the pause after the update");
   var k=new DnsKeeper(e,w,new FakeProxy());k.Pass();Same(Places.Mullvad,w.Rule1,dns+": lookups during the rest of the pause");
   e.Machine.Set("DnsPausedUntil","0");k.Pass();Same(filter,w.Rule1,dns+": the filter after the pause");
  }
 }
}
}
