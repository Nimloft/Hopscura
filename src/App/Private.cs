using System;
using System.Collections.Generic;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

// "New profile → Private profile": a new profile that is filled in already, and the settings of this PC that belong with it.
// It is an ordinary profile, so networks, schedules and Stream Deck keys can use it, and everything in it can be changed.
partial class Desktop {
 // Outside the Fourteen Eyes, in Europe. For exits, also where Mullvad owns servers that are not at the company behind
 // Obscura's entry servers. The terminal has the same lists (PrivateProfile in src/Engine/Route.cs).
 const string PrivateName="Private",PrivateTitle="Private profile",PrivateExits="CH,EE,FI,PL",PrivateEntries="CH,CZ,PL",PrivateHosts="DataPacket";
 // Neither server is ever in the home country.
 static Map PrivateProfile(string home){
  Func<string,string> abroad=codes=>string.Join(",",codes.Split(',').Where(c=>c!=home));
  return new Map{{"where","Countries"},{"countries",abroad(PrivateExits)},{"exclude",""},{"relay",new Map{{"only",abroad(PrivateEntries)},{"exclude",""}}},
   {"privacy",true},{"test",false},{"strict",true},{"separate",true},{"hosts",PrivateHosts},{"owned",true},{"dns",new Map{{"provider","obscura"}}}};
 }
 void NewPrivate(){Microsoft.Win32.Home.Forget();if(HomeCode()=="")throw new Exception("Your time zone does not say which country you are in. Set it to a city in your country, then try again.");EditProfile("",-1,PrivateProfile(Home()),true);}

 // What a profile cannot hold, because it is set for the whole PC. Each has its own button: nothing is changed unasked.
 StackPanel extraRows;string extraSeen;
 List<Finding> Extras(){
  var now=ObscuraNow;var all=new List<Finding>();
  Action<string,string,bool,bool,Action> add=(title,about,known,on,go)=>all.Add(on?Found("ok",title,about):known?Found("look",title,about,"Turn on",go):Found("info",title,"Waiting for the background monitor…"));
  add("Kill switch","Strict mode disconnects when a hop is in the wrong country. This stops your traffic from leaving outside the VPN if it drops.",state.ContainsKey("killSwitch"),KillText()!="Off",()=>KillOn(KeepLan));
  foreach(var id in new[]{"quantum","padding"}){var row=ObscuraRows.First(r=>r[0]==id);add(row[1],row[2],now.ContainsKey(id),Yes(now,id),()=>Send(new Map{{"action","obscura"},{"name",row[0]},{"on",true}}));}
  add("New WireGuard key for every connection","The exit server sees this key. A new one each time makes your connections harder to link.",true,Value("KeyChange").Trim('"')=="connect",
   ()=>{Save("KeyChange","connect");Note("Saved. The key changes every time Hopscura connects.");UpdateExtras();});
  // The other way round: this one is private when it is off.
  bool lan=Yes(now,"lan");string near=Os.Win?"Local networks behind your router":"Local networks outside the VPN";
  all.Add(!now.ContainsKey("lan")?Found("info",near,"Waiting for the background monitor…"):lan?Found("look",near,"Reaching them is on, so traffic to them goes outside the VPN. "+(Os.Win?"Devices on your own network work without it.":"Printers and other devices on your network need it."),"Turn off",()=>Send(new Map{{"action","obscura"},{"name","lan"},{"on",false}}))
   :Found("ok",near,"Reaching them is off, so traffic to them does not go outside the VPN."));
  return all;
 }
 void ExtraCard(){
  var box=Box(content);Text(box,"Also for this PC",17,White,true);
  Hint(box,"These are not part of the profile. They apply to every connection.");
  extraRows=Add(box,new StackPanel());extraSeen=null;UpdateExtras();
 }
 // Only when something changed, so a button keeps the keyboard.
 void UpdateExtras(){
  if(extraRows==null)return;
  var all=Extras();string seen=string.Join("|",all.Select(f=>f.Level));if(seen==extraSeen)return;
  extraSeen=seen;extraRows.Children.Clear();
  foreach(var f in all){string title=f.Title;Show(extraRows,f,(row,text,go)=>Named(Btn(row,text,go),text+": "+title));}
 }
}
