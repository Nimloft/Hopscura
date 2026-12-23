using System;
using System.Collections.Generic;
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
 const string HostPattern=@"\A[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}\z",HostTitle="Hosting companies to avoid";
 static string[] HostList(string saved){return saved.Split(',').Select(h=>h.Trim()).Where(h=>h!="").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();}
 static bool ValidHosts(string saved){var all=HostList(saved);return all.Length<=30 && all.All(h=>Regex.IsMatch(h,HostPattern));}
 static Map WithHost(Map p,string host){
  var made=Parse(Json.Serialize(p));made["hosts"]=string.Join(",",HostList(S(p,"hosts")+","+host));return made;
 }
 // Returns what is ticked now.
 static Func<string> HostField(Panel p,string saved){
  Label(p,HostTitle);
  var chosen=HostList(saved);var wrap=Add(p,new WrapPanel());
  // One that was saved and is not in the list stays, so saving does not quietly drop it.
  var ticks=HostNames.Concat(chosen.Where(h=>!HostNames.Contains(h,StringComparer.OrdinalIgnoreCase)))
   .Select(h=>{var c=Check(wrap,h,chosen.Contains(h,StringComparer.OrdinalIgnoreCase));c.Width=196;c.Margin=new Thickness(0,3,40,3);return c;}).ToList();
  Hint(p,"Never exit at these companies. DataPacket also runs most of Obscura's entry servers, so avoiding its exits usually keeps one company from hosting both ends.");
  return ()=>string.Join(",",ticks.Where(c=>c.IsChecked==true).Select(c=>(string)c.Content));
 }

 // The helper leaves a company empty when it does not know it. Then nothing is claimed.
 static string SameHost(Map state){string a=S(state,"relayHost");return S(state,"state")=="connected" && a!="" && a==S(state,"exitHost")?a:"";}
 static string HostedBy(string host){return host==""?"Hosting company unknown":"Hosted by "+host;}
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
