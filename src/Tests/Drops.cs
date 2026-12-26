using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Hopscura {
// What 1.7.0 added to the helper: it says when the VPN dropped, a program's rule can be paused, and a measured exit can be connected to.
static partial class Tests {
 static void TestDropped(){
  // The monitor looks once a second or so. Each entry is what Obscura says from then on, and whether that counts as dropped.
  foreach(var x in new[]{"connecting|True|back by itself","disconnected|False|someone disconnected"}){
   var v=x.Split('|');var p=new FakePlatform();string before="",during="",after="";
   Watched(p,24,(n,e)=>{
    if(n==6)before=Status(e).Is("dropped").ToString();
    if(n==7)p.Vpn=v[0];
    if(n==14){during=Status(e).Is("dropped").ToString();p.Vpn="connected";}
    if(n==22)after=Status(e).Is("dropped").ToString();
   });
   Same("False",before,"Dropped while connected");Same(v[1],during,"Dropped, when "+v[2]);Same("False",after,"Still dropped after connecting again");
  }
  // Obscura's service stops while connected.
  var q=new FakePlatform();bool gone=false,early=true;Watched(q,24,(n,e)=>{if(n==6){early=Status(e).Is("dropped");q.ServiceNow="stopped";}if(n==20)gone=Status(e).Is("dropped");});
  Must(!early && gone,"The service stopped while connected, and that does not count as dropped");
  // It was not connected before, so nothing dropped.
  q=new FakePlatform{Vpn="connecting"};bool any=false;Watched(q,12,(n,e)=>any|=Status(e).Is("dropped"));Must(!any,"Connecting for the first time counts as dropped");
 }
 static void TestPausedProgram(){
  string exe=Os.Win?".exe":"";Func<string,string,string> rule=(app,on)=>"{\"app\":\""+app+exe+"\",\"profile\":\"Game\",\"auto\":true"+on+"}";
  foreach(var x in new[]{(",\"on\":false",0),(",\"on\":true",1),("",1)}){
   var a=new Auto();a.E.Profiles.Set("Travel","{}");a.E.Profiles.Set("Game","{}");a.E.User.Set("AppProfiles","["+rule("game",x.Item1)+"]");a.E.User.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Travel\"}");
   a.P.Running=new List<string>{"game"};for(int i=1;i<9;i++)a.A.Programs(OnX,0,a.T.AddSeconds(i));
   Same(x.Item2,a.Sent.Count,"Switched for a rule with '"+x.Item1+"'");
  }
  // The next rule takes over from a paused one.
  var b=new Auto();b.E.Profiles.Set("Game","{}");b.E.Profiles.Set("Travel","{}");b.E.User.Set("AppProfiles","["+rule("game",",\"on\":false")+","+rule("work","")+"]");b.E.User.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Travel\"}");
  b.P.Running=new List<string>{"game","work"};for(int i=1;i<9;i++)b.A.Programs(OnX,0,b.T.AddSeconds(i));Must(b.Sent.Count==1 && b.A.App=="work"+exe,"A paused rule stands in the way of the next: "+b.A.App);
 }
 static void TestMeasuredExit(){
  var p=Known(new FakePlatform{Rate=100});var e=Make(p);string why="";try{e.SpeedTest();}catch(Exception x){why=x.Message;}
  var rows=e.User.Rows("Benchmarks");Must(rows.Count==1 && rows[0].S("id")=="old-exit","The measurement does not say which exit it was: "+why+" "+string.Join(" ",rows.Select(r=>Js.Text(r))));
 }
}
}
