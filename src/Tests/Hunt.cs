using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Hopscura {
// Found in the review of 1.8.0. Each part failed before its fault was fixed.
static partial class Tests {
 // A profile that asks for Obscura's own DNS, such as the private profile, while another provider is set.
 static void TestProfileOwnDns(){
  var w=new FakeWinDns();var p=Known(new FakePlatform{Dns1=w});var e=Make(p);e.SetDns(DnsChoice.Of(e,Js.Make(("provider","quad9"))));Same("9.9.9.9;149.112.112.112",w.Rule1,"Quad9 first");
  e.Profiles.Set("Private",LocalOnly.Replace("Local","International").Replace("\"test\"","\"dns\":{\"provider\":\"obscura\"},\"test\""));
  Ask(e,"{\"action\":\"connect\",\"profile\":\"Private\",\"newExit\":true}");Same("connected",Status(e).S("stage"),"Connected");
  Same("100.64.0.1",w.Rule1,"Where lookups go");Must(!w.Exists && e.Machine.Object("Dns")==null,"A DNS service for no provider");
  Same("obscura",new WindowsDns(e,w).Info().S("provider"),"DNS in use");
 }
 // The computer wakes up with two schedules that are due. The list has them as they were added.
 static void TestScheduleOrder(){
  var a=new Auto();a.E.User.Set("Schedules","[{\"id\":\"late\",\"time\":\"20:05\",\"days\":\"1111111\",\"kind\":\"connect\",\"profile\":\"\"},{\"id\":\"early\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"disconnect\"}]");
  a.A.Schedule(OnX,"",a.T.AddMinutes(6));a.A.Schedule(Off1,"",a.T.AddMinutes(6.1));a.A.Schedule(Off1,"",a.T.AddMinutes(6.2));
  Same("disconnect connect",string.Join(" ",a.Sent.Select(x=>x.S("action"))),"In the order of the clock");
 }
 // One that waits for an answer from Obscura does not hold up the others.
 static void TestScheduleWaits(){
  var a=new Auto();a.E.User.Set("Schedules","[{\"id\":\"a\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":5},{\"id\":\"b\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"dns\",\"provider\":\"quad9\"}]");
  for(int i=0;i<5;i++)a.A.Schedule(Trying,"obscura",a.T.AddMinutes(i));
  Same("dns",string.Join(" ",a.Sent.Select(x=>x.S("action"))),"The DNS change, while Obscura is connecting");
 }
 // An exit someone chose by hand, without a profile. Changing it regularly stays in that city, as moving away from a slow one does.
 static void TestRotateChosen(){
  var a=new Auto();var u=a.E.User;u.Set("RotateHours","1");u.Set("LastProfile","\"Travel\"");a.E.Profiles.Set("Travel","{\"where\":\"Countries\",\"countries\":\"US\"}");
  u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"\",\"chosen\":true}");a.A.Rotate(OnX,0,a.T);for(int i=0;i<200 && a.Sent.Count==0;i++)a.A.Rotate(OnX,0,a.T.AddMinutes(61).AddSeconds(i));
  Same(1,a.Sent.Count,"Changes exit");Same("",a.Sent[0].S("profile"),"The profile it goes to");Must(a.Sent[0].Is("sameCity") && !a.Sent[0].Has("newExit"),"Leaves the city");
 }
 // My settings are what the app connects with when nothing else was chosen yet, such as after bringing a backup to a new computer.
 static void TestMineAtFirst(){
  var a=new Auto();a.E.Profiles.Set("My-settings",LocalOnly);Same("My-settings",a.E.LastProfile(),"The choice at first");
  a.E.User.Set("NetworkGuard","1");a.A.Guard("Cafe",Off1,"",a.T);Same("My-settings",a.Sent[0].S("profile"),"On a network that is not trusted");
  a.E.User.Set("LastProfile","\"Gone\"");Same("My-settings",a.E.LastProfile(),"After its profile was removed");
 }
}
}
