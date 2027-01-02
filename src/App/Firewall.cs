using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Protection → Kill switch, with the entry servers that Obscura may use.
partial class Desktop {
 // The rules are those of the profile the connection was made with, or else of the one Connect uses.
 string RulesFrom(){string now=InUse();return now!="" && All().Contains(now)?now:LastProfile()==""?Mine:LastProfile();}
 void ChangeRules(){
  string name=RulesFrom();if(!Open(1))return;
  EditProfile(name);var p=IsMine(name)?MineNow():Profile(name);Reveal(RouteOf(p)>1 || S(Val(p,"relay") as Map,"id")!=""?"Entry server":"Never use on either hop");
 }
 Fold entryServers;const string EntryTitle="Allowed entry servers";
 void Firewall(){
  KillCard();
  entryServers=Group(content,EntryTitle,()=>RulesText(policy));entryServers.Show(true);entryServers.Card.Margin=new Thickness(0);var b=entryServers.Body;
  Hint(b,(Os.Win?"Windows Firewall stops Obscura from using entry servers you have ruled out. This also affects the official Obscura app, and stays":"A firewall rule stops Obscura from using entry servers you have ruled out. It also counts for Obscura's own command, and stays")+" on after you disconnect.");
  Gap(b,5);
  var limits=Columns(b,3);
  Metric(limits,"\U000F0144","Allowed countries").Text=CountryNames(S(policy,"only"),"Any");
  Metric(limits,"\U000F01C0","Avoided countries").Text=CountryNames(S(policy,"exclude"),"None");
  Metric(limits,"\U000F15E0","Entry server").Text=S(policy,"relay")!=""?S(policy,"relay"):S(policy,"skip")!=""?"Not "+S(policy,"skip").Replace(",",", ")+" for now":"Fastest";
  Hint(b,"These come from the profile you connect with. After changing them in "+Shown(RulesFrom())+", connect with it again.");
  Gap(b,7);
  var actions=Line(b);
  Action<string> run=m=>{
   MustBeFree();
   if(m=="reset" && !Ask("Restore the defaults? This unblocks every entry server, and turns off different countries and strict mode.","Restore"))return;
   Send(new Map{{"action","firewall"},{"mode",m}});
  };
  Btn(actions,"Change rules",ChangeRules,true);
  var check=Btn(actions,"Check blocked servers",()=>run("inspect"));
  MenuButton(actions,"More","More for allowed entry servers",new[]{"Update server list","Restore defaults"},i=>run(i==0?"refresh":"reset"));
  var report=Parse(Value("FirewallReport"));
  if(report.Count==0){check.ToolTip="Shows which ones Obscura cannot use. Not checked yet.";return;}
  Gap(b,18);var table=b;
  Text(table,Yes(report,"enabled")?"Blocking is on":"Nothing is blocked",16,White,true);
  if(Num(report,"time")>0)Hint(table,"Checked "+Stamp(report,"time"));
  var ips=Val(report,"addresses") as object[]??new object[0];
  var list=Rows(Json.Serialize(Val(report,"blocked")));
  Header(table,new[]{"Server","Address","City","Country","Blocked"});
  foreach(var x in list)Header(table,new[]{S(x,"id"),S(x,"ip"),S(x,"city"),S(x,"country").ToUpperInvariant(),Yes(x,"listed")?"Yes":"Missing"},false);
  foreach(var ip in ips.Where(ip=>!list.Any(x=>S(x,"ip")==ip.ToString())))Hint(table,"Old address, no longer in use   "+ip);
 }
}
