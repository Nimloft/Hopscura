using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The companies that host the servers: which ones to avoid, and when one of them has both ends of the route.
partial class Desktop {
 // As Mullvad names them. The helper and the key settings have the same list (HostNames in engine/02-general.ps1, HOSTS in ui/pi.html).
 static readonly string[] HostNames={"DataPacket","Tzulo","M247","31173","xtom","Eisenia","hostuniversal","HostRoyale","Zenlayer","Blix","techfutures","iRegister","Creanova","Veloxserv","PrivateLayer"};
 const string HostPattern=@"\A[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}\z",HostTitle="Hosting companies to avoid for your exit",OwnedTitle="Only exit at servers Mullvad owns",RamTitle="Only exit at servers that run from RAM",
  OwnedAbout="Mullvad rents most of its servers. The ones it owns are in fewer countries, so there is less to choose from.",RamAbout="They keep nothing after a restart. When this version was made, that was all of Mullvad's servers, so it only matters if that changes.";
 static string[] HostList(string saved){return saved.Split(',').Select(h=>h.Trim()).Where(h=>h!="").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();}
 static bool ValidHosts(string saved){var all=HostList(saved);return all.Length<=30 && all.All(h=>Regex.IsMatch(h,HostPattern));}
 static Map WithHost(Map p,string host){
  var made=Parse(Json.Serialize(p));made["hosts"]=string.Join(",",HostList(S(p,"hosts")+","+host));return made;
 }
 // Returns what is ticked now.
 static Func<string> HostField(Panel p,string saved,Action changed=null){
  Label(p,HostTitle);
  var chosen=HostList(saved);var wrap=Add(p,new WrapPanel());
  // One that was saved and is not in the list stays, so saving does not quietly drop it.
  var ticks=HostNames.Concat(chosen.Where(h=>!HostNames.Contains(h,StringComparer.OrdinalIgnoreCase)))
   .Select(h=>{var c=Check(wrap,h,chosen.Contains(h,StringComparer.OrdinalIgnoreCase));c.Width=196;c.Margin=new Thickness(0,3,40,3);if(changed!=null)c.Click+=(o,e)=>changed();return c;}).ToList();
  Hint(p,"Your entry server can still be at one of them. Nearly all of Obscura's are at DataPacket, so avoiding it for your exit usually keeps one company from hosting both ends.");
  return ()=>string.Join(",",ticks.Where(c=>c.IsChecked==true).Select(c=>(string)c.Content));
 }

 static CheckBox OwnedField(Panel p,bool on,Action changed){
  Gap(p,8);var c=Check(p,OwnedTitle,on);c.Click+=(o,e)=>changed();
  Hint(p,OwnedAbout);
  return c;
 }
 static CheckBox RamField(Panel p,bool on,Action changed){
  Gap(p,8);var c=Check(p,RamTitle,on);c.Click+=(o,e)=>changed();
  Hint(p,RamAbout);
  return c;
 }

 // Country and company of every exit in use, whether Mullvad owns it, and whether it runs from RAM, from the lists the helper saved last. Empty until it has run once.
 List<string[]> hostExits=new List<string[]>();
#if PREVIEW
 List<string[]> HostExits(){return hostExits="TR DataPacket,TR DataPacket,MX DataPacket,NL DataPacket,NL M247,SK M247,SK DataPacket,BE ,GB M247".Split(',').Select(x=>x.Split(' ')).Select(x=>new[]{x[0],x[1],x[0]=="NL" && x[1]=="M247"?"owned":"",x[0]=="GB"?"":"ram"}).ToList();}
#else
 string hostExitsFrom="";
 List<string[]> HostExits(){
  try{
   string exits=Path.Combine(dir,"catalog","exits.json"),servers=Path.Combine(dir,"catalog","mullvad.json");
   string from=File.GetLastWriteTimeUtc(exits).Ticks+" "+File.GetLastWriteTimeUtc(servers).Ticks;
   if(from!=hostExitsFrom){hostExits=JoinHosts(File.ReadAllText(exits),File.ReadAllText(servers));hostExitsFrom=from;}
  }catch(IOException){}catch(UnauthorizedAccessException){}
  return hostExits;
 }
#endif
 static List<string[]> JoinHosts(string exits,string servers){
  Func<object,IEnumerable<Map>> rows=list=>(list as System.Collections.IEnumerable??new object[0]).OfType<Map>();
  var hosts=new Dictionary<string,Map>();
  foreach(var m in rows(Val(Val(Parse(servers),"wireguard") as Map??new Map(),"relays")))if(Yes(m,"active"))hosts[S(m,"hostname")]=m;
  return rows(Val(Parse(exits),"exits")).Where(x=>hosts.ContainsKey(S(x,"provider_id"))).Select(x=>{var m=hosts[S(x,"provider_id")];return new[]{S(x,"country_code").ToUpperInvariant(),S(m,"provider"),Yes(m,"owned")?"owned":"",Yes(m,"stboot")?"ram":""};}).ToList();
 }
 static string Listed(IEnumerable<string> words){var all=words.ToArray();return all.Length<2?string.Join("",all):string.Join(", ",all.Take(all.Length-1))+" and "+all.Last();}
 static string Outcome(bool open){return ", so Hopscura "+(open?"will not connect there. It uses your other countries.":"cannot connect with these settings.");}
 // The same when only servers Mullvad owns, or only those that run from RAM, are allowed, with or without companies to avoid.
 static string KindGap(List<string[]> exits,IEnumerable<string> countries,string avoided,bool owned,bool ram){
  var avoid=HostList(avoided);var shut=new List<string>();bool open=false,elsewhere=false;
  foreach(var code in countries.Where(c=>c!="").Distinct()){
   var here=exits.Where(x=>x[0]==code).ToArray();var own=here.Where(x=>(!owned || x[2]!="") && (!ram || x[3]!="")).ToArray();
   if(own.Any(x=>avoid.Length==0 || (x[1]!="" && !avoid.Contains(x[1],StringComparer.OrdinalIgnoreCase))))open=true;
   else if(here.Length>0){shut.Add(CountryName(code));if(own.Length>0)elsewhere=true;}
  }
  if(shut.Count==0)return "";
  return Listed(shut.OrderBy(n=>n))+(shut.Count==1?" has":" have")+" no exits that "+(owned?"Mullvad owns":"")+(owned && ram?" and that ":"")+(ram?"run from RAM":"")+(elsewhere?" outside the companies you avoid":"")+Outcome(open);
 }
 // What to say when avoiding companies leaves a chosen country without exits. The helper filters in the same way (Get-Ranking).
 static string HostGap(List<string[]> exits,IEnumerable<string> countries,string avoided){
  var avoid=HostList(avoided);var shut=new List<string>();var at=new List<string>();bool open=false;
  if(avoid.Length>0)foreach(var code in countries.Where(c=>c!="").Distinct()){
   var hosts=exits.Where(x=>x[0]==code).Select(x=>x[1]).Distinct().ToArray();
   var hit=hosts.Where(h=>avoid.Contains(h,StringComparer.OrdinalIgnoreCase)).ToArray();
   if(hosts.Any(h=>h!="" && !hit.Contains(h)))open=true;else if(hit.Length>0){shut.Add(CountryName(code));at.AddRange(hit);}
  }
  if(shut.Count==0)return "";
  return Listed(shut.OrderBy(n=>n))+(shut.Count==1?" only has":" only have")+" exits at "+Listed(at.Distinct().OrderBy(n=>n))+", which you avoid"+Outcome(open);
 }
 // Only a route that names its exit country can run out of exits like this.
 string RouteGap(string where,string countries,string exclude,string avoided,bool owned=false,bool ram=false){
  if((avoided=="" && !owned && !ram) || (where!="Countries" && where!="Local"))return "";
  var codes=(where=="Local"?Home():countries).Split(',').Except(exclude.Split(','));
  return owned || ram?KindGap(HostExits(),codes,avoided,owned,ram):HostGap(HostExits(),codes,avoided);
 }
 string RouteGap(Map p){return RouteGap(S(p,"where"),S(p,"countries"),S(p,"exclude"),S(p,"hosts"),Yes(p,"owned"),Yes(p,"ram"));}
 static TextBlock Warning(Panel p){var t=Text(p,"",13,Amber);t.Margin=new Thickness(0,8,0,4);t.Visibility=Visibility.Collapsed;return t;}
 static void Warn(TextBlock t,string words){t.Text=words;t.Visibility=words==""?Visibility.Collapsed:Visibility.Visible;}

 // The helper leaves a company empty when it does not know it. Then nothing is claimed.
 static string SameHost(Map state){string a=S(state,"relayHost");return S(state,"state")=="connected" && a!="" && a==S(state,"exitHost")?a:"";}
 static string HostedBy(string host){return host==""?"Hosting company unknown":"Hosted by "+host;}
 // An older helper does not say who owns the exit. Then only the company shows.
 static string ExitNote(Map state){
  string host=S(state,"exitHost");
  string note=!(Val(state,"exitOwned") is bool)?HostedBy(host):Yes(state,"exitOwned")?"Owned by Mullvad":host==""?"Rented by Mullvad":"Rented from "+host;
  return note+(!(Val(state,"exitRam") is bool)?"":Yes(state,"exitRam")?"  ·  RAM-only":"  ·  Not RAM-only");
 }
 static bool TipHost(Map state,string answer,string avoided){string host=SameHost(state);return host!="" && answer.Trim('"')!="0" && !HostList(avoided).Contains(host,StringComparer.OrdinalIgnoreCase);}
 static Map ChosenRules(){string name=LastProfile();return name=="" || IsMine(name)?MineNow():Profile(name);}
 Border hostTip;TextBlock hostText;
 void HostCard(){
  var tip=Box(content);hostTip=(Border)tip.Parent;hostTip.Padding=new Thickness(24,7,12,8);
  var row=Add(tip,new DockPanel());var buttons=Line(row);DockPanel.SetDock(buttons,Dock.Right);
  Soft(Btn(buttons,"Avoid it",AvoidHost),"Avoid this hosting company").ToolTip="Leaves out this company's exits from the next connection on. Saved in the settings chosen under Connection.";
  var hide=Soft(Btn(buttons,"",()=>{Save("HostTip","0");UpdateOverview();}),"Hide the hosting company tip");hide.Content=Glyph("\uE711");hide.ToolTip="Hide";hide.Margin=new Thickness(0);
  hostText=Text(row,"",13,Muted);hostText.VerticalAlignment=VerticalAlignment.Center;
 }
 void AvoidHost(){
  string host=SameHost(state);if(host=="")return;
  string name=LastProfile();var made=WithHost(ChosenRules(),host);
  if(name=="" || IsMine(name))SaveMine(made);else Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,name,Json.Serialize(made));
  picked=true;FillRoute();UpdateOverview();
  Note("Saved in "+Shown(LastProfile())+". Choose Apply now to move to another company.");
 }
}
