using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The DNS page: which provider answers lookups, the user's own Control D or NextDNS setup, and a speed test.
partial class Desktop {
 const int DnsPage=7;
 sealed class Preset {public readonly string Id,Name,About,Kind;public Preset(string id,string name,string about,string kind=""){Id=id;Name=name;About=about;Kind=kind;}public string Group {get{return GroupOf(this);}}public override string ToString(){return Name;}}
 // The engine holds the addresses (Get-DnsCatalog in Hopscura.cmd). tests/dns.ps1 checks that both list the same ids.
 static readonly Preset[] Presets={
  new Preset("controld-p0","Control D Free: unfiltered","No filtering and no logs."),
  new Preset("controld-p1","Control D Free: blocks malware","Blocks malware."),
  new Preset("controld-p2","Control D Free: blocks ads and trackers","Blocks malware, ads and trackers."),
  new Preset("controld-p3","Control D Free: blocks ads and social media","Blocks malware, ads, trackers and social media."),
  new Preset("controld-family","Control D Free: family friendly","Blocks malware, ads, trackers and adult sites."),
  new Preset("controld-oisd-basic","Control D Free: OISD Basic","The smaller OISD list. Blocks mostly ads."),
  new Preset("controld-oisd","Control D Free: OISD Full","The full OISD list. Blocks ads, trackers and malware."),
  new Preset("controld-hagezi-light","Control D Free: Hagezi Light","A light list that rarely breaks sites."),
  new Preset("controld-hagezi-normal","Control D Free: Hagezi Normal","A balanced list against ads, trackers and malware."),
  new Preset("controld-hagezi-pro","Control D Free: Hagezi Pro","A stricter list. A few sites may need a pause."),
  new Preset("controld-hagezi-proplus","Control D Free: Hagezi Pro Plus","An aggressive list. Some sites and apps may break."),
  new Preset("controld-hagezi-ultimate","Control D Free: Hagezi Ultimate","The strictest Hagezi list. Expect some sites and apps to break."),
  new Preset("controld-hagezi-tif","Control D Free: Hagezi Threat Intelligence","Blocks malware, phishing and scams, not ads."),
  new Preset("quad9","Quad9: blocks malware","A Swiss non-profit. Blocks malware and phishing."),
  new Preset("adguard","AdGuard: blocks ads and trackers","Blocks ads and trackers."),
  new Preset("adguard-unfiltered","AdGuard: unfiltered","No filtering."),
  new Preset("adguard-family","AdGuard: family filter","Blocks ads, trackers and adult sites, and turns on safe search."),
  new Preset("cloudflare","Cloudflare: unfiltered","No filtering."),
  new Preset("cloudflare-security","Cloudflare: blocks malware","Blocks malware."),
  new Preset("cloudflare-family","Cloudflare: family filter","Blocks malware and adult sites."),
  new Preset("dns4eu","DNS4EU: blocks malware","An EU-funded service. Blocks malware and phishing."),
  new Preset("dns4eu-noads","DNS4EU: blocks malware and ads","Blocks malware, phishing and ads."),
  new Preset("dns4eu-child","DNS4EU: child protection filter","Blocks malware, phishing and sites unsuitable for children."),
  new Preset("dns4eu-child-noads","DNS4EU: child protection filter and no ads","Blocks malware, phishing, ads and sites unsuitable for children."),
  new Preset("dns4eu-unfiltered","DNS4EU: unfiltered","No filtering, except blocks ordered by a court."),
  new Preset("dnssb","DNS.SB: unfiltered","German. States that it keeps no logs.","none"),
  new Preset("dnsforge","dnsforge: blocks ads and trackers","German. Blocks ads, trackers and malware. States that it keeps no logs.","ads"),
  new Preset("dnsforge-clean","dnsforge: family filter","German. Blocks ads, trackers, malware and adult sites.","family"),
  new Preset("dnsforge-hard","dnsforge: strict filter","German. A stricter list against ads, trackers and malware. Some sites may break.","ads"),
  new Preset("dnsforge-blank","dnsforge: unfiltered","German. States that it keeps no logs.","none"),
  new Preset("ledns","le_dns: unfiltered","French. Keeps some data to fix problems and prevent abuse.","none"),
  new Preset("dnsbunker","DNSBunker: blocks ads and trackers","German. Blocks ads, trackers and malware. States that it keeps no logs of lookups.","ads"),
  new Preset("appliedprivacy","Applied Privacy: unfiltered","An Austrian non-profit.","none"),
  new Preset("ffmuc","FFMUC: unfiltered","Run by Freifunk Munich, a German community network. States that it does not log lookups.","none"),
  new Preset("digitalcourage","Digitalcourage: unfiltered","A German digital rights group. Logs errors only, without your address.","none"),
  new Preset("nksc","NKSC Lithuania: blocks malware","Run by Lithuania’s cyber security centre, for people in Lithuania. Also applies court-ordered blocks.","malware"),
  new Preset("certlv","CERT.LV Latvia: blocks malware","Run by Latvia’s cyber security centre, which receives the address behind lookups of malicious sites. Also applies regulator blocks.","malware"),
  new Preset("uncensoreddns","UncensoredDNS Denmark: unfiltered","Danish. States that it keeps no logs.","none"),
  new Preset("uncensoreddns-anycast","UncensoredDNS anycast: unfiltered","The same service from several places, one of them in the US.","none"),
  new Preset("cznic","CZ.NIC: unfiltered","Run by the Czech domain registry. Keeps addresses for a few minutes at most.","none"),
  new Preset("restena","Restena: unfiltered","Run by Luxembourg’s research network.","none"),
  new Preset("dns4all","DNS4ALL: unfiltered","Dutch. Blocks only organisations under EU sanctions. States that it keeps no addresses or lookups.","none"),
  new Preset("fdn","FDN ns0: unfiltered","A French non-profit internet provider. States that it does not log lookups.","none"),
  new Preset("fdn-ns1","FDN ns1: unfiltered","The second FDN server.","none"),
  new Preset("aquilenet","Aquilenet: unfiltered","A French non-profit internet provider. States that it keeps no logs.","none"),
  new Preset("lacontrevoie","La Contre-Voie: unfiltered","A French non-profit. Does not store lookups, and deletes connection logs after 14 days.","none"),
  new Preset("dismail","dismail.de fdns1: blocks ads and trackers","German. Blocks ads, trackers and malware. Keeps errors and abuse for three days.","ads"),
  new Preset("dismail-2","dismail.de fdns2: blocks ads and trackers","The second dismail.de server.","ads")
 };
 // The kind of filter. Spreading keeps to one, because mixing them would block a site or not depending on where it lands.
 static readonly string[] Kinds={"ads:Blocks ads and trackers","malware:Blocks malware","family:Family filters","none:Unfiltered"};
 static string KindOf(Preset p){
  if(p.Kind!="")return p.Kind;string n=p.Name;
  return n.Contains("unfiltered")?"none":n.Contains("family") || n.Contains("child")?"family":n.Contains("Threat") || n.EndsWith("blocks malware")?"malware":"ads";
 }
 // The heading a choice is listed under. Choices keeps each group together, so an index means the same in the list and here.
 static string GroupOf(Preset p){
  return p.Id=="" || p.Id=="obscura" || p.Id=="spread" || p.Id=="oblivious"?"General":Personal(p.Id) || p.Id=="custom" || p.Id=="network"?"Your own":Kinds.First(k=>k.StartsWith(KindOf(p)+":")).Split(':')[1];
 }
 static readonly Preset[] Choices=new[]{
  new Preset("obscura","Obscura DNS (default)","Mullvad's DNS inside the VPN, with the content blocking you choose below."),
  new Preset("spread","Spread across providers","Each website sticks to one of the providers you choose, so none of them sees everything. If one is down, the next takes over."),
  new Preset("oblivious","Hide my IP address (Oblivious DNS)","A relay passes on each lookup, sealed. The relay cannot read it, and the DNS provider sees the relay's IP address instead of your VPN exit's. Slower, and run by volunteers."),
  new Preset("controld","My Control D","Your own Control D profile. Find the resolver ID on the endpoint in your Control D dashboard."),
  new Preset("nextdns","My NextDNS","Your own NextDNS profile, through servers near your exit. Find the ID at my.nextdns.io under Setup."),
  new Preset("custom","Custom servers","Any DNS servers. Windows asks for administrator approval when you change them."),
  new Preset("network","My network's DNS (outside the VPN)","Your router answers lookups outside the VPN. The DNS provider sees your home IP address.")
 }.Concat(Kinds.SelectMany(k=>Presets.Where(c=>k.StartsWith(KindOf(c)+":")))).ToArray();
 // A long list under headings.
 static ComboBox Grouped(Panel p,Preset[] options,int i,string name){
  var c=Named(Choice(p,new string[0]),name);
  var view=new System.Windows.Data.ListCollectionView(options);view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription("Group"));
  c.IsSynchronizedWithCurrentItem=false;c.MaxDropDownHeight=380;
  c.GroupStyle.Add(new GroupStyle{HeaderTemplate=(DataTemplate)shared.FindResource("GroupHead")});
  c.ItemsSource=view;c.SelectedIndex=i;return c;
 }
 const string SpreadDefault="dnssb,ledns,ffmuc,aquilenet";
 static string[] SpreadIds(){
  var ids=Value("DnsSpread").Split(',').Where(x=>Presets.Any(c=>c.Id==x)).Distinct().ToArray();
  return ids.Length>=2 && ids.Length<=8?ids:SpreadDefault.Split(',');
 }
 static string CheckSpread(IEnumerable<string> ids){
  var list=ids.ToArray();if(list.Length<2 || list.Length>8)throw new Exception("Choose 2 to 8 providers.");
  return string.Join(",",list);
 }
 static bool Personal(string id){return id=="nextdns" || id=="controld";}
 static string SavedId(string provider){return Value(provider=="nextdns"?"NextDnsProfile":"ControlDResolver");}
 static string SavedDevice(string provider){return Value(provider=="nextdns"?"NextDnsDevice":"ControlDDevice").Replace("--"," ");}
 static bool ValidId(string provider,string id){return Regex.IsMatch(id,provider=="nextdns"?@"\A[0-9a-z]{6}\z":@"\A[a-z0-9]{4,32}\z");}
 // Accepts the bare ID or the whole address copied from the provider.
 static string CleanId(string provider,string text){
  text=text.Trim().ToLowerInvariant();
  var m=Regex.Match(text,provider=="nextdns"?@"dns\.nextdns\.io/([0-9a-z]{6})":@"dns\.controld\.com/([a-z0-9]{4,32})");
  if(m.Success)text=m.Groups[1].Value;
  if(!ValidId(provider,text))throw new Exception(provider=="nextdns"?"A NextDNS profile ID has 6 characters, from my.nextdns.io > Setup.":"Enter the resolver ID of an endpoint in your Control D dashboard, with letters and digits only.");
  return text;
 }
 static string CleanDevice(string text){return Regex.Replace(text,@"[^A-Za-z0-9 \-]","").Trim();}

 Map Dns {get{return Val(state,"dns") as Map??new Map();}}
 string DnsProblem {get{
  string h=S(Dns,"health");
  return h=="failing"?S(Dns,"name","Your DNS provider")+" is not answering lookups.":h=="stopped"?"The background DNS task stopped. Apply your DNS provider again.":"";
 }}
 static string TimeLeft(long until){long min=Math.Max(1,(until-Now+59999)/60000);return min+" min";}
 TextBlock dnsName,dnsAbout,dnsSecure,dnsHealth,dnsServers,choiceAbout,accountNote,blockNote,dnsStatus;
 Button dnsPause,dnsReset,dnsApply,dnsSpeed,blockSave;
 StackPanel spreadFields,personalFields,customFields,accountCard,accountList,speedRows;
 TextBox dnsId,dnsDevice,dnsIps,dnsTemplate;
 PasswordBox accountKey;
 ComboBox dnsChoice;Cells spreadList;TextBlock spreadCount;string spreadKind;
 readonly Dictionary<string,CheckBox> spreadPicks=new Dictionary<string,CheckBox>();
 readonly Dictionary<string,CheckBox> blocks=new Dictionary<string,CheckBox>();
 bool blocksShown;
 string Chosen {get{return Choices[Math.Max(0,dnsChoice.SelectedIndex)].Id;}}

 void DnsView(){
  var now=Box(content);
  Text(now,"DNS in use",14,Muted,true);
  dnsName=Text(now,"",23,White,true);
  dnsAbout=Text(now,"",13,Muted);dnsAbout.Margin=new Thickness(0,4,0,14);
  var facts=Columns(now,3);
  dnsSecure=Metric(facts,"\uE72E","Encryption");dnsHealth=Metric(facts,"\uE95E","Health");dnsServers=Metric(facts,"\uE968","Servers");
  dnsServers.FontSize=14;
  Gap(now,14);
  var bar=Line(now);
  dnsPause=Btn(bar,"Pause for 5 minutes",()=>Send(new Map{{"action","dns"},{"mode",S(Dns,"health")=="paused"?"resume":"pause"},{"minutes",5}}));
  dnsPause.ToolTip="Turns filtering off for a site that will not load. Lookups stay inside the VPN.";
  dnsReset=Btn(bar,"Use Obscura DNS",()=>Send(new Map{{"action","dns"},{"mode","set"},{"provider","obscura"}}));

  var pick=Box(content);
  Text(pick,"Choose a provider",17,White,true);Gap(pick,10);
  var row=Add(pick,new DockPanel());
  dnsApply=Btn(Line(row),"Apply",ApplyDns,true);dnsApply.Margin=new Thickness(0);DockPanel.SetDock((UIElement)dnsApply.Parent,Dock.Right);
  string current=S(Dns,"provider","obscura");
  dnsChoice=Grouped(row,Choices,Math.Max(0,Array.FindIndex(Choices,c=>c.Id==current)),"DNS provider");
  choiceAbout=Text(pick,"",13,Muted);choiceAbout.Margin=new Thickness(0,9,0,0);
  personalFields=Add(pick,new StackPanel());
  var pair=Columns(personalFields,2);
  dnsId=Input(Add(pair,new StackPanel()),"Profile or resolver ID");
  dnsDevice=Input(Add(pair,new StackPanel()),"Device name for its logs (optional)");dnsDevice.MaxLength=40;
  spreadFields=Add(pick,new StackPanel());
  Gap(spreadFields,14);
  spreadKind=KindOf(Presets.First(c=>c.Id==SpreadIds()[0]));
  spreadChosen.Clear();spreadChosen[spreadKind]=SpreadIds().ToList();
  var kinds=Add(spreadFields,new WrapPanel());Named(kinds,"Kind of filter");
  foreach(var k in Kinds){
   string id=k.Split(':')[0];
   var pill=Add(kinds,new RadioButton{Content=k.Split(':')[1],GroupName="spreadKind",Style=(Style)window.FindResource("Pill"),Margin=new Thickness(0,0,8,8),IsChecked=id==spreadKind});
   pill.Checked+=(o,e)=>{spreadKind=id;FillSpread();};
  }
  spreadCount=Text(spreadFields,"",13,Muted);spreadCount.Margin=new Thickness(0,6,0,10);
  spreadList=Columns(spreadFields,3);spreadList.Gap=8;
  FillSpread();
  customFields=Add(pick,new StackPanel());
  var both=Columns(customFields,2);
  dnsIps=Input(Add(both,new StackPanel()),"Server IP addresses, separated by commas");
  dnsTemplate=Input(Add(both,new StackPanel()),"DNS over HTTPS address (blank for unencrypted)");
  accountCard=Box(content);
  Account();
  dnsChoice.SelectionChanged+=(o,e)=>ShowChoice();
  ShowChoice();

  var speed=Box(content);
  var head=Add(speed,new DockPanel());
  dnsSpeed=Btn(Line(head),"Run speed test",()=>Send(new Map{{"action","dns"},{"mode","speed"}}));dnsSpeed.Margin=new Thickness(0);DockPanel.SetDock((UIElement)dnsSpeed.Parent,Dock.Right);
  Text(head,"DNS speed from your exit",17,White,true);
  Hint(speed,"Looks up example.com with each provider through the VPN. Your DNS and connection do not change.");
  speedRows=Add(speed,new StackPanel());FillSpeed();

  var block=Box(content);
  var title=Add(block,new DockPanel());
  blockSave=Btn(Line(title),"Save blocking",()=>{
   var req=new Map{{"action","dns"},{"mode","blocking"}};
   foreach(var b in blocks)req[b.Key]=b.Value.IsChecked==true;
   Send(req);
  });
  blockSave.Margin=new Thickness(0);DockPanel.SetDock((UIElement)blockSave.Parent,Dock.Right);
  Text(title,"Obscura content blocking",17,White,true);
  blockNote=Text(block,"",13,Muted);blockNote.Margin=new Thickness(0,6,0,6);
  var grid=Columns(block,2);blocks.Clear();blocksShown=false;
  foreach(var b in new[]{"ad:Ads","tracker:Trackers","malware:Malware","adult:Adult sites","gambling:Gambling","socialMedia:Social media"}){
   var box=Check(grid,b.Split(':')[1],false);box.Margin=new Thickness(0,6,b.StartsWith("ad:") || b.StartsWith("malware") || b.StartsWith("gambling")?16:0,6);blocks[b.Split(':')[0]]=box;
  }
  Btn(Find<StackPanel>("PageActions"),"Check privacy",RunPrivacy).Margin=new Thickness(0);
  UpdateDns();
 }
 // What is chosen for each kind, so looking at another kind loses nothing.
 readonly Dictionary<string,List<string>> spreadChosen=new Dictionary<string,List<string>>();
 static readonly string[] Homes={"controld:Canada","quad9:Switzerland","adguard:Cyprus","cloudflare:United States","dns4eu:EU","dnssb:Germany","dnsforge:Germany","ledns:France","dnsbunker:Germany","appliedprivacy:Austria","ffmuc:Germany","digitalcourage:Germany","nksc:Lithuania","certlv:Latvia","uncensoreddns:Denmark","cznic:Czechia","restena:Luxembourg","dns4all:Netherlands","fdn:France","aquilenet:France","lacontrevoie:France","dismail:Germany"};
 static string HomeOf(string id){return Homes.First(h=>id==h.Split(':')[0] || id.StartsWith(h.Split(':')[0]+"-")).Split(':')[1];}
 // A tile's two lines, and who runs it. One of several filters goes by the filter's name, unless the kind already says it.
 static string[] TileText(Preset c){
  var part=c.Name.Split(new[]{": "},2,StringSplitOptions.None);string home=HomeOf(c.Id),name=part[0],what=part.Length>1?part[1]:"";
  if(name.EndsWith(" "+home))name=name.Substring(0,name.Length-home.Length-1);
  if(what=="unfiltered" || what=="blocks malware" || what=="blocks malware and ads" || what=="blocks ads and trackers" || what=="family filter" || what=="family friendly")what="";
  what=Regex.Replace(what,"^blocks ","");
  return what==""?new[]{name,home,name}:new[]{char.ToUpperInvariant(what[0])+what.Substring(1),name+" · "+home,name};
 }
 // To start with: up to four, each from someone else.
 static List<string> Suggested(string kind){return Presets.Where(c=>KindOf(c)==kind).GroupBy(c=>TileText(c)[2]).Select(g=>g.First().Id).Take(4).ToList();}
 void FillSpread(){
  string kind=spreadKind;if(!spreadChosen.ContainsKey(kind))spreadChosen[kind]=Suggested(kind);
  var chosen=spreadChosen[kind];
  spreadList.Children.Clear();spreadPicks.Clear();
  foreach(var c in Presets.Where(c=>KindOf(c)==kind)){
   string id=c.Id;var words=TileText(c);var lines=new StackPanel();
   foreach(var t in new[]{Text(lines,words[0],14,White,true),Text(lines,words[1],12,Muted)}){t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;}
   var box=Named(Add(spreadList,new CheckBox{Content=lines,IsChecked=chosen.Contains(id),Style=(Style)window.FindResource("Tile"),Margin=new Thickness(0,0,0,8),ToolTip=c.Name+"\n"+c.About}),c.Name+", "+HomeOf(id));
   ToolTipService.SetShowOnDisabled(box,true);
   box.Checked+=(o,e)=>{if(!chosen.Contains(id))chosen.Add(id);CountSpread();};box.Unchecked+=(o,e)=>{chosen.Remove(id);CountSpread();};
   spreadPicks[id]=box;
  }
  CountSpread();
 }
 void CountSpread(){
  int n=spreadPicks.Values.Count(b=>b.IsChecked==true);
  spreadCount.Text=n<2?"Choose at least 2 providers.":n>=8?"8 chosen, the most you can use.":n+" chosen. You can use 2 to 8.";
  spreadCount.Foreground=B(n<2?Amber:Muted);
  foreach(var b in spreadPicks.Values)b.IsEnabled=n<8 || b.IsChecked==true;
  ShowApply();
 }
 // Orange when there is something to apply. It still works otherwise, to set the same provider again.
 void ShowApply(){
  if(dnsChoice==null || dnsApply==null)return;
  string id=Chosen;bool spread=id=="spread";var picks=spreadPicks.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();
  bool same=id==S(Dns,"provider","obscura") && DnsProblem=="" && !(id=="custom" || Personal(id)) && (!spread || new HashSet<string>(picks).SetEquals(SpreadIds()));
  dnsApply.Background=B(same?"#303033":"#FF6025");dnsApply.Foreground=B(same?"#F7F6F5":"#180E0B");
  dnsApply.IsEnabled=(ready && !busy || preview) && (!spread || picks.Length>=2);
 }
 void ShowChoice(){
  string id=Chosen;
  choiceAbout.Text=Choices[Math.Max(0,dnsChoice.SelectedIndex)].About;ShowApply();
  personalFields.Visibility=Personal(id)?Visibility.Visible:Visibility.Collapsed;
  spreadFields.Visibility=id=="spread"?Visibility.Visible:Visibility.Collapsed;
  customFields.Visibility=id=="custom"?Visibility.Visible:Visibility.Collapsed;
  ((FrameworkElement)accountCard.Parent).Visibility=personalFields.Visibility;
  if(Personal(id)){dnsId.Text=SavedId(id);dnsDevice.Text=SavedDevice(id);Account();}
  if(id=="custom" && dnsIps.Text==""){var c=ApprovedDns();dnsIps.Text=string.Join(", ",(Val(c,"servers") as System.Collections.IEnumerable??new object[0]).Cast<object>());dnsTemplate.Text=S(c,"template");}
 }
 static Map ApprovedDns(){
#if PREVIEW
  return new Map();
#else
  return Parse((string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+HK,"DnsCustom","")??"");
#endif
 }
 void ApplyDns(){
  string id=Chosen;
  if(id=="custom"){ApplyCustom();return;}
  if(id=="network" && !Ask("Send DNS lookups outside the VPN?\n\nYour router and its DNS provider will see the sites you look up and your home IP address.","Use my network"))return;
  var req=new Map{{"action","dns"},{"mode","set"},{"provider",id}};
  if(id=="spread")req["providers"]=CheckSpread(spreadPicks.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key));
  if(Personal(id)){req["id"]=CleanId(id,dnsId.Text);var device=CleanDevice(dnsDevice.Text);if(device!="")req["device"]=device;}
  Send(req);
 }
 // The helper only accepts custom servers an administrator approved, so other programs cannot redirect this PC's DNS.
 void ApplyCustom(){
  if(preview)return;
  if(!ready)throw new Exception("Set up the background helper first.");
  if(busy || Running())throw new Exception("A VPN task is already running.");
  var ips=dnsIps.Text.Split(new[]{',',';',' '},StringSplitOptions.RemoveEmptyEntries);
  IPAddress parsed;var wrong=ips.FirstOrDefault(x=>!IPAddress.TryParse(x,out parsed));
  if(ips.Length==0 || ips.Length>4)throw new Exception("Enter one to four DNS server IP addresses.");
  if(wrong!=null)throw new Exception("Not a valid IP address: "+wrong);
  string template=dnsTemplate.Text.Trim();
  if(template!="" && !Regex.IsMatch(template,@"\Ahttps://[A-Za-z0-9.-]+(:[0-9]{1,5})?/"))throw new Exception("The DNS over HTTPS address must start with https:// and include a path, such as https://host/dns-query.");
  if(template=="" && !Ask("Use these servers without encryption? Lookups to public servers still travel inside the VPN to your exit.","Use them"))return;
  var spec=Convert.ToBase64String(Encoding.UTF8.GetBytes(Json.Serialize(new Map{{"servers",ips},{"template",template}})));
  string script="& ([ScriptBlock]::Create([IO.File]::ReadAllText('"+Path.Combine(installed,"Hopscura.cmd").Replace("'","''")+"'))) -DnsAction custom -DnsSpec '"+spec+"' -StatusFile '"+F("status.json").Replace("'","''")+"'";
  requested=Now;lastAction="dns";
  Elevate("-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),ok=>{
   if(!ok && S(Read("status.json"),"stage")!="error")Note("The custom DNS servers were not applied.",true);
  });
  Note("Applying your DNS servers…");
 }
 void UpdateDns(){
  var d=Dns;string health=S(d,"health"),provider=S(d,"provider");bool known=d.Count>0,paused=health=="paused",own=provider=="obscura";
  bool blocking=(Val(state,"dnsBlock") as Map??new Map()).Values.Any(v=>Equals(v,true));
  dnsName.Text=known?S(d,"name")+(own && blocking?" with content blocking":""):"Waiting for the background monitor…";
  dnsAbout.Text=!known?"":paused?"Filtering is off for another "+TimeLeft(Num(d,"pausedUntil"))+". Lookups use Mullvad DNS inside the VPN."
   :DnsProblem!=""?DnsProblem+(health=="failing"?" Sites may not load. Hopscura will not switch to unencrypted DNS by itself.":"")
   :health=="waiting"?(own?"Obscura is disconnected, so Windows uses your normal DNS.":"Obscura is disconnected. This provider is used once it connects.")
   :provider=="network"?"Lookups go to your network, outside the VPN."
   :S(d,"note")!=""?"Nearest servers: "+S(d,"note")
   :S(d,"relay")=="spread"?"Each website sticks to one provider."
   :S(d,"relay")=="oblivious"?"A relay passes on sealed lookups. The DNS provider sees the relay's IP address, not your exit's."
   :own?"Lookups stay inside the VPN.":"Lookups go through the VPN to this provider.";
  dnsAbout.Foreground=B(DnsProblem!="" || paused || provider=="network"?Amber:Muted);
  bool live=known && health!="waiting";
  dnsSecure.Text=!live?"—":own || paused?"Inside the VPN":provider=="network"?"Outside the VPN":!Yes(d,"encrypted")?"Not encrypted":S(d,"relay")=="oblivious"?"Sealed, through a relay":S(d,"relay")!=""?"Encrypted":"DNS over HTTPS";
  dnsSecure.Foreground=B(!live?Muted:Yes(d,"encrypted") || own || paused?Good:Amber);
  dnsHealth.Text=!live?"—":health=="ok"?(own?"Active":"Answering"):health=="checking" || health=="applying"?"Checking":paused?"Paused":health=="failing"?"Not answering":"Stopped";
  dnsHealth.Foreground=B(health=="ok"?Good:health=="failing" || health=="stopped" || paused?Amber:Muted);
  dnsServers.Text=!live?"—":S(d,"relay")=="spread" && !paused?S(d,"over"):S(d,"relay")!="" && !paused?"dnscry.pt, through a relay":S(d,"servers").Replace(";","\n");
  bool idle=ready && !busy || preview;
  dnsPause.Content=paused?"Resume filtering":"Pause for 5 minutes";
  dnsPause.IsEnabled=idle && live && (paused || !own || blocking);
  dnsReset.Visibility=known && !own?Visibility.Visible:Visibility.Collapsed;dnsReset.IsEnabled=idle;
  ShowApply();blockSave.IsEnabled=idle && blocksShown;
  dnsSpeed.IsEnabled=idle && S(state,"state")=="connected";
  var active=Val(state,"dnsBlock") as Map;
  if(!blocksShown && active!=null){blocksShown=true;foreach(var b in blocks)b.Value.IsChecked=Yes(active,b.Key);blockSave.IsEnabled=idle;}
  blockNote.Text=known && !own?"These filters only work with Obscura DNS. "+S(d,"name")+" is in use now.":"Mullvad's own filters, applied by Obscura. They also apply in the official Obscura app.";
 }
 // The speed test names a provider once, whichever of its filters is in use.
 static bool Tested(string id,Map dns){
  string now=S(dns,"provider");var used=now=="spread"?SpreadIds():new[]{now};
  return id!="" && used.Any(u=>u==id || u.StartsWith(id+"-"));
 }
 void FillSpeed(bool all=false){
  speedRows.Children.Clear();
  var last=Parse(Value("DnsBenchmark"));
#if PREVIEW
  last=new Map{{"time",Now-3600000},{"city","Amsterdam"},{"rows","cloudflare:Cloudflare,nextdns:NextDNS,dnsforge:dnsforge,controld:Control D,adguard:AdGuard,quad9:Quad9,ffmuc:FFMUC,dnssb:DNS.SB,ledns:le_dns,fdn:FDN,certlv:CERT.LV Latvia".Split(',').Select((x,i)=>new Map{{"provider",x.Split(':')[0]},{"name",x.Split(':')[1]},{"ms",i==10?null:(object)Math.Round(2.1+i*3.4,1)},{"failed",i==10?6:0}}).ToArray()}};
#endif
  var rows=Rows(Json.Serialize(Val(last,"rows")));
  if(rows.Count==0)return;
  Hint(speedRows,"From "+S(last,"city")+", "+Stamp(last,"time")+".");
  Header(speedRows,new[]{"Provider","","Lookup","Failed"});
  // The fastest eight, and the one in use wherever it came.
  foreach(var x in rows.Where((x,i)=>all || i<8 || Tested(S(x,"provider"),Dns)))Header(speedRows,new[]{S(x,"name"),Tested(S(x,"provider"),Dns)?"In use":"",Ms(x,"ms"),S(x,"failed")+"/6"},false);
  if(!all && rows.Count>8){var more=Btn(Line(speedRows),"Show all "+rows.Count,()=>FillSpeed(true));((FrameworkElement)more.Parent).Margin=new Thickness(0,12,0,0);}
 }

 // ---- The user's own Control D or NextDNS account. Read-only: it lists what the key can see and never changes it.
 static readonly byte[] Salt=Encoding.UTF8.GetBytes("Hopscura account key");
 static string KeyName(string provider){return provider=="nextdns"?"NextDnsKey":"ControlDKey";}
 static string ReadKey(string provider){
  try{return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Value(KeyName(provider))),Salt,DataProtectionScope.CurrentUser));}catch{return "";}
 }
 static void ForgetKey(string provider){using(var key=Registry.CurrentUser.OpenSubKey(HK,true))if(key!=null)key.DeleteValue(KeyName(provider),false);}
 static string Download(string provider,string key){
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
  var web=(HttpWebRequest)WebRequest.Create(provider=="nextdns"?"https://api.nextdns.io/profiles":"https://api.controld.com/devices");
  web.Timeout=web.ReadWriteTimeout=12000;web.UserAgent="Hopscura";web.Accept="application/json";
  web.AllowAutoRedirect=false;                          // Never carry the key to another address.
  if(provider=="nextdns")web.Headers["X-Api-Key"]=key;else web.Headers["Authorization"]="Bearer "+key;
  try{
   using(var reply=(HttpWebResponse)web.GetResponse())using(var reader=new StreamReader(reply.GetResponseStream())){
    if(reply.StatusCode!=HttpStatusCode.OK)throw new Exception("Unexpected answer from the provider.");
    return reader.ReadToEnd();
   }
  }catch(WebException e){
   var reply=e.Response as HttpWebResponse;int code=reply==null?0:(int)reply.StatusCode;
   if(reply!=null)reply.Close();
   throw new Exception(code==401 || code==403?"The key was not accepted. Check it, and any allowed IPs set for it.":code>0?"The provider answered with error "+code+".":"The provider could not be reached.");
  }
 }
 // One row per endpoint or profile: id, name and, for Control D, the profile the endpoint uses.
 static List<Map> Endpoints(string provider,string json){
  var root=Parse(json);
  var body=provider=="nextdns"?root:Val(root,"body") as Map;
  return Rows(Json.Serialize(Val(body,provider=="nextdns"?"data":"devices"))).Select(x=>new Map{
   {"id",provider=="nextdns"?S(x,"id"):S(Val(x,"resolvers") as Map,"uid",S(x,"PK"))},{"name",S(x,"name","Unnamed")},{"profile",S(Val(x,"profile") as Map,"name")}
  }).Where(x=>ValidId(provider,S(x,"id"))).ToList();
 }
 void Account(){
  string provider=Chosen;if(!Personal(provider))return;
  bool next=provider=="nextdns",saved=ReadKey(provider)!="";
  string brand=next?"NextDNS":"Control D";
  accountCard.Children.Clear();
  Text(accountCard,"Pick from your "+brand+" account (optional)",17,White,true);
  Hint(accountCard,next?"Paste the API key from the bottom of my.nextdns.io/account. Hopscura only reads your list of profiles."
   :"Create a Read token under API in your Control D dashboard. Leave Allowed IPs empty, because your VPN exit changes. Hopscura only reads your list of endpoints.");
  if(!saved)Label(accountCard,next?"API key":"API token");
  var row=Add(accountCard,new DockPanel{Margin=new Thickness(0,saved?6:0,0,0)});var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  if(saved){
   Btn(right,"Forget key",()=>{ForgetKey(provider);Account();Note("Forgot the "+brand+" key.");}).Margin=new Thickness(0);
   Btn(Line(row),next?"Show my profiles":"Show my endpoints",()=>LoadAccount(provider,ReadKey(provider),false));
  }else{
   Btn(right,"Connect",()=>{
    string key=accountKey.Password.Trim();
    if(!Regex.IsMatch(key,@"\A[\x21-\x7e]{8,300}\z"))throw new Exception("Paste your "+brand+" key first.");
    LoadAccount(provider,key,true);
   }).Margin=new Thickness(0);
   accountKey=Named(Add(row,new PasswordBox{Margin=new Thickness(0,0,12,0),MaxLength=300}),brand+" key");
  }
  accountNote=Text(accountCard,saved?"Your key is saved, encrypted for your Windows account.":"The key is encrypted for your Windows account and stays on this PC.",13,Muted);
  accountNote.Margin=new Thickness(0,9,0,0);
  accountList=Add(accountCard,new StackPanel());
 }
 void LoadAccount(string provider,string key,bool save){
  if(preview)return;
  var list=accountList;accountNote.Text="Reading your account…";accountNote.Foreground=B(Muted);
  Task.Run(()=>{
   List<Map> rows=null;string error=null;
   try{rows=Endpoints(provider,Download(provider,key));}catch(Exception e){error=e.Message;}
   window.Dispatcher.BeginInvoke(new Action(()=>Safe(()=>{
    if(error==null && save)Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,KeyName(provider),Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key),Salt,DataProtectionScope.CurrentUser)));
    if(page!=DnsPage || list!=accountList)return;      // The user moved on.
    if(error!=null){accountNote.Text=error;accountNote.Foreground=B(Amber);return;}
    if(save)Account();
    ShowEndpoints(provider,rows);
   })));
  });
 }
 void ShowEndpoints(string provider,List<Map> rows){
  accountList.Children.Clear();
  if(rows.Count==0){Hint(accountList,provider=="nextdns"?"This account has no profiles yet.":"This account has no endpoints yet. Add one in your Control D dashboard.");return;}
  foreach(var item in rows){
   var x=item;var line=Item(accountList);
   var use=Btn(Line(line),"Use",()=>{dnsId.Text=S(x,"id");ApplyDns();});use.Margin=new Thickness(0);DockPanel.SetDock((UIElement)use.Parent,Dock.Right);
   Named(use,"Use "+S(x,"name"));
   Text(line,S(x,"name")+(S(x,"profile")==""?"":"   ·   "+S(x,"profile")),15,White,true).Margin=new Thickness(0,0,12,0);
   Mono(line,S(x,"id"));
  }
 }

 // ---- DNS in a profile. An absent value leaves whatever DNS is set.
 sealed class DnsField {
  public ComboBox Pick;public TextBox Id,Device;public string[] Ids;
  public string Raw {get{return Pick.SelectedIndex+"|"+Id.Text.Trim()+"|"+Device.Text.Trim();}}
  public Map Read(){
   string provider=Ids[Math.Max(0,Pick.SelectedIndex)];if(provider=="")return null;
   var m=new Map{{"provider",provider}};
   if(Personal(provider)){m["id"]=CleanId(provider,Id.Text);m["device"]=CleanDevice(Device.Text);}
   return m;
  }
 }
 static DnsField DnsPicker(Panel p,Map saved){
  Label(p,"DNS");
  var options=new[]{new Preset("","Keep whatever DNS is set","")}.Concat(Choices.Where(c=>c.Id!="network")).ToArray();
  var f=new DnsField{Ids=options.Select(o=>o.Id).ToArray()};
  f.Pick=Grouped(p,options,Math.Max(0,Array.IndexOf(f.Ids,S(saved,"provider"))),"DNS for this profile");
  var own=Add(p,new StackPanel());var pair=Columns(own,2);
  f.Id=Input(Add(pair,new StackPanel()),"Profile or resolver ID",S(saved,"id"));
  f.Device=Input(Add(pair,new StackPanel()),"Device name for its logs (optional)",S(saved,"device"));f.Device.MaxLength=40;
  Action show=()=>own.Visibility=Personal(f.Ids[Math.Max(0,f.Pick.SelectedIndex)])?Visibility.Visible:Visibility.Collapsed;
  f.Pick.SelectionChanged+=(o,e)=>{var id=f.Ids[Math.Max(0,f.Pick.SelectedIndex)];if(Personal(id)){f.Id.Text=SavedId(id);f.Device.Text=SavedDevice(id);}show();};
  show();return f;
 }
 static bool ValidDns(Map m){
  string provider=S(m,"provider"),id=S(m,"id");
  if(provider=="network" || !Choices.Any(c=>c.Id==provider))return false;
  return Personal(provider)?ValidId(provider,id) && Regex.IsMatch(S(m,"device"),@"\A[A-Za-z0-9 \-]{0,40}\z"):true;
 }
}
