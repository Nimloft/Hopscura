using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The DNS page: which provider answers lookups, the user's own Control D or NextDNS setup, and a speed test.
partial class Desktop {
 const int DnsPage=7;
 sealed class Preset {public readonly string Id,Name,Kind,About;public Preset(string id,string name,string kind,string about){Id=id;Name=name;Kind=kind;About=about;}public override string ToString(){return Name;}}
 // The engine holds the addresses (DnsList in src/Engine/Dns.cs).
 static readonly Preset[] Presets={
  new Preset("cloudflare","Cloudflare: unfiltered","none","No filtering."),
  new Preset("cloudflare-security","Cloudflare: blocks malware","malware","Blocks malware."),
  new Preset("cloudflare-family","Cloudflare: family filter","family","Blocks malware and adult sites."),
  new Preset("controld-p0","Control D Free: unfiltered","none","No account needed. No filtering and no logs."),
  new Preset("controld-p1","Control D Free: blocks malware","malware","No account needed. Blocks malware."),
  new Preset("controld-p2","Control D Free: blocks ads and trackers","ads","No account needed. Blocks malware, ads and trackers."),
  new Preset("controld-family","Control D Free: family filter","family","No account needed. Blocks malware, ads, trackers and adult sites."),
  new Preset("nextdns-free","NextDNS Free: unfiltered","none","No account needed, and no filtering. To block ads or malware, choose Premium."),
  new Preset("dnssb","DNS.SB: unfiltered","none","No filtering. States that it keeps no logs."),
  new Preset("adguard-unfiltered","AdGuard DNS: unfiltered","none","No filtering."),
  new Preset("adguard","AdGuard DNS: blocks ads and trackers","ads","Blocks ads and trackers."),
  new Preset("adguard-family","AdGuard DNS: family filter","family","Blocks ads, trackers and adult sites, and turns on safe search."),
  new Preset("quad9","Quad9: blocks malware","malware","A Swiss non-profit. Blocks malware and phishing.")
 };
 // Offered by 1.1.0. They keep working, and are only shown where one is already in use.
 static readonly Preset[] Retired={
  new Preset("controld-p3","Control D Free: blocks ads and social media","ads","Blocks malware, ads, trackers and social media."),
  new Preset("controld-oisd-basic","Control D Free: OISD Basic","ads","The smaller OISD list."),
  new Preset("controld-oisd","Control D Free: OISD Full","ads","The full OISD list."),
  new Preset("controld-hagezi-light","Control D Free: Hagezi Light","ads","The light Hagezi list."),
  new Preset("controld-hagezi-normal","Control D Free: Hagezi Normal","ads","The balanced Hagezi list."),
  new Preset("controld-hagezi-pro","Control D Free: Hagezi Pro","ads","The stricter Hagezi list."),
  new Preset("controld-hagezi-proplus","Control D Free: Hagezi Pro Plus","ads","The aggressive Hagezi list."),
  new Preset("controld-hagezi-ultimate","Control D Free: Hagezi Ultimate","ads","The strictest Hagezi list."),
  new Preset("controld-hagezi-tif","Control D Free: Hagezi Threat Intelligence","malware","Blocks malware, phishing and scams, not ads."),
  new Preset("dns4eu","DNS4EU: blocks malware","malware","Blocks malware and phishing."),
  new Preset("dns4eu-noads","DNS4EU: blocks malware and ads","ads","Blocks malware, phishing and ads."),
  new Preset("dns4eu-child","DNS4EU: child protection filter","family","Blocks malware, phishing and sites unsuitable for children."),
  new Preset("dns4eu-unfiltered","DNS4EU: unfiltered","none","No filtering, except blocks ordered by a court.")
 };
 // Spreading keeps to one kind, because mixing them would block a site or not depending on where it lands.
 static readonly string[] Kinds={"none:Nothing","malware:Malware","ads:Ads and trackers","family:Family filter"};
 // The list: each provider once. What it blocks, and Free or Premium, are chosen under it.
 static readonly Preset[] Brands={
  new Preset("obscura","Obscura DNS (default)","","Mullvad's DNS inside the VPN, with the content blocking you choose below."),
  new Preset("cloudflare","Cloudflare","",""),
  new Preset("controld","Control D","","Your own Control D profile. Find the resolver ID on the endpoint in your Control D dashboard."),
  new Preset("nextdns","NextDNS","","Your own NextDNS profile, through servers near your exit. A free NextDNS account has one too. Find the ID at my.nextdns.io under Setup."),
  new Preset("dnssb","DNS.SB","",""),
  new Preset("adguard","AdGuard DNS","",""),
  new Preset("quad9","Quad9","",""),
  new Preset("spread","Spread across providers","","Each website sticks to one of the providers you choose, so none of them sees everything. If one is down, the next takes over."),
  new Preset("oblivious","Hide my IP address (Oblivious DNS)","","A relay passes on each lookup, sealed. The relay cannot read it, and the DNS provider sees the relay's IP address instead of your VPN exit's. Slower, and run by volunteers."),
  new Preset("custom","Custom servers","",(Os.Win?"Any DNS servers. Windows asks for administrator approval when you change them.":"Any DNS servers on the internet. For encryption, add their DNS over TLS name, such as dns.quad9.net.")),
  new Preset("network","My network's DNS (outside the VPN)","","Your router answers lookups outside the VPN. The DNS provider sees your home IP address.")
 };
 static string BrandOf(string id){return id.Split('-')[0];}
 static Preset Variant(string id){return Presets.Concat(Retired).FirstOrDefault(c=>c.Id==id);}
 // Everything the helper accepts: a provider's own filter, or a choice without one.
 static bool Known(string id){return Variant(id)!=null || Brands.Any(b=>b.Id==id);}
 // One that is not known here, for example from a newer version, goes by its id.
 static string NameOf(string id){var brand=Brands.FirstOrDefault(b=>b.Id==id);return Variant(id)!=null?Variant(id).Name:brand==null?id:brand.Name+(Personal(id)?" Premium":"");}

 // A provider, then Free or Premium, then what to block. The DNS page, profiles and schedules all use it.
 sealed class DnsPick {
  public readonly ComboBox List;public string Id="";public Action Changed=()=>{};
  readonly StackPanel more;readonly string kept;readonly Preset[] brands;
  public DnsPick(Panel row,Panel below,string id,string name,bool network,params Preset[] first){
   var known=first.Concat(Brands.Where(b=>network || b.Id!="network")).ToArray();
   if(!Known(id))id=known[0].Id;
   kept=id;Id=id;
   brands=(known.Any(b=>b.Id==BrandOf(id))?known:known.Concat(Retired.Where(c=>c.Id==id)).ToArray());
   List=Named(Choice(row,brands.Select(b=>b.Name),Math.Max(0,Array.FindIndex(brands,b=>b.Id==id || b.Id==BrandOf(id)))),name);
   List.MaxDropDownHeight=460;more=Add(below,new StackPanel());
   List.SelectionChanged+=(o,e)=>{if(List.SelectedIndex<0)return;Id=Start(brands[List.SelectedIndex].Id);Fill();Changed();};
   Fill();
  }
  public string About {get{var v=Variant(Id);return v!=null?v.About:Id==""?"":Brands.First(b=>b.Id==Id).About;}}
  public void Show(string id){Id=id;List.SelectedIndex=Array.FindIndex(brands,b=>b.Id==BrandOf(id));Id=id;Fill();Changed();}
  Preset[] Filters(string brand){return Presets.Concat(Retired.Where(c=>c.Id==kept)).Where(c=>BrandOf(c.Id)==brand).ToArray();}
  // Back to what was set, else the profile saved on this PC, else no filter.
  string Start(string brand){
   if(brand==kept || BrandOf(kept)==brand)return kept;
   return Personal(brand) && SavedId(brand)!="" || Filters(brand).Length==0?brand:Filters(brand)[0].Id;
  }
  void Fill(){
   more.Children.Clear();string brand=BrandOf(Id);var filters=Filters(brand);
   if(Personal(brand)){
    Label(more,"Plan");var plan=Add(more,new WrapPanel());var blocks=new StackPanel();more.Children.Add(blocks);
    Pill(plan,"Free",Id!=brand,()=>{Id=kept!=brand && BrandOf(kept)==brand?kept:filters[0].Id;FillFilters(blocks,filters);Changed();});
    Pill(plan,"Premium",Id==brand,()=>{Id=brand;FillFilters(blocks,filters);Changed();});
    FillFilters(blocks,filters);
   }else FillFilters(more,filters);
  }
  void FillFilters(Panel p,Preset[] filters){
   p.Children.Clear();if(filters.Length<2 || Personal(Id))return;
   Label(p,"What to block");var line=Add(p,new WrapPanel());
   foreach(var f in filters){string id=f.Id;Pill(line,Retired.Contains(f)?f.Name.Split(new[]{": "},StringSplitOptions.None)[1]:KindName(f.Kind),Id==id,()=>{Id=id;Changed();});}
  }
 }
 static string KindName(string kind){return Kinds.First(k=>k.StartsWith(kind+":")).Split(':')[1];}
 static void Pill(Panel p,string text,bool on,Action pick){
  Add(p,new RadioButton{Content=text,Style=(Style)shared.FindResource("Pill"),Margin=new Thickness(0,0,8,8),IsChecked=on}).Checked+=(o,e)=>pick();
 }
 const string SpreadDefault="dnssb,cloudflare,controld-p0,adguard-unfiltered";
 static string[] SpreadIds(){
  var ids=Value("DnsSpread").Split(',').Where(x=>Presets.Any(c=>c.Id==x)).Distinct().ToArray();
  return ids.Length>=2?ids:SpreadDefault.Split(',');
 }
 static string CheckSpread(IEnumerable<string> ids){
  var list=ids.ToArray();if(list.Length<2)throw new Exception("Choose at least 2 providers.");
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
  return h=="failing"?S(Dns,"name","Your DNS provider")+" is not answering lookups.":h=="stopped"?(Os.Win?"The background DNS task stopped.":"The DNS service stopped.")+" Apply your DNS provider again.":"";
 }}
 static string TimeLeft(long until){long min=Math.Max(1,(until-Now+59999)/60000);return min+" min";}
 TextBlock dnsName,dnsAbout,dnsSecure,dnsHealth,dnsServers,choiceAbout,accountNote,blockNote,dnsStatus;
 Button dnsPause,dnsReset,dnsApply,dnsSpeed,blockSave;
 StackPanel spreadFields,personalFields,customFields,accountCard,accountList,speedRows;
 TextBox dnsId,dnsDevice,dnsIps,dnsTemplate;
 PasswordBox accountKey;
 DnsPick dnsPick;Cells spreadList;TextBlock spreadCount;string spreadKind;
 readonly Dictionary<string,CheckBox> spreadPicks=new Dictionary<string,CheckBox>();
 readonly Dictionary<string,CheckBox> blocks=new Dictionary<string,CheckBox>();
 bool blocksShown;
 string Chosen {get{return dnsPick.Id;}}

 void DnsView(){
  var now=Box(content);
  Text(now,"DNS in use",14,Muted,true);
  dnsName=Text(now,"",23,White,true);
  dnsAbout=Text(now,"",13,Muted);dnsAbout.Margin=new Thickness(0,4,0,14);
  var facts=Columns(now,3);
  dnsSecure=Metric(facts,"\U000F10E0","Encryption");dnsHealth=Metric(facts,"\U000F0E2C","Health");dnsServers=Metric(facts,"\U000F15E0","Servers");
  dnsServers.FontSize=14;
  Gap(now,14);
  var bar=Line(now);
  dnsPause=Btn(bar,"Pause filter for 5 minutes",()=>Send(new Map{{"action","dns"},{"mode",S(Dns,"health")=="paused"?"resume":"pause"},{"minutes",5}}));
  dnsPause.ToolTip="Turns filtering off for a site that will not load. Lookups stay inside the VPN.";
  dnsReset=Btn(bar,"Use Obscura DNS",()=>Send(new Map{{"action","dns"},{"mode","set"},{"provider","obscura"}}));

  // Beside each other, unless the choice has fields that need the room.
  var sides=Pair(content,12);sides.Whole=c=>dnsPick!=null && (Chosen=="spread" || Chosen=="custom" || Personal(Chosen));
  var pick=Box(sides);DnsSpeedCard(sides);
  Text(pick,"Choose a provider",17,White,true);Gap(pick,10);
  var row=Add(pick,new DockPanel());
  dnsApply=Btn(Line(row),"Apply",ApplyDns,true);dnsApply.Margin=new Thickness(0);DockPanel.SetDock((UIElement)dnsApply.Parent,Dock.Right);
  string current=S(Dns,"provider","obscura");
  dnsPick=new DnsPick(row,pick,current,"DNS provider",Os.Win);
  choiceAbout=Text(pick,"",13,Muted);choiceAbout.Margin=new Thickness(0,9,0,0);
  personalFields=Add(pick,new StackPanel());
  var pair=Columns(personalFields,2);
  dnsId=Input(Add(pair,new StackPanel()),"Profile or resolver ID");
  dnsDevice=Input(Add(pair,new StackPanel()),"Device name for its logs (optional)");dnsDevice.MaxLength=40;
  spreadFields=Add(pick,new StackPanel());
  Label(spreadFields,"What to block");
  spreadKind=Variant(SpreadIds()[0]).Kind;
  spreadChosen.Clear();spreadChosen[spreadKind]=SpreadIds().ToList();
  var kinds=Add(spreadFields,new WrapPanel());Named(kinds,"Kind of filter");
  foreach(var k in Kinds){
   string id=k.Split(':')[0];Pill(kinds,k.Split(':')[1],id==spreadKind,()=>{spreadKind=id;FillSpread();});
  }
  spreadCount=Text(spreadFields,"",13,Muted);spreadCount.Margin=new Thickness(0,6,0,10);
  spreadList=Columns(spreadFields,3);spreadList.Gap=8;
  FillSpread();
  customFields=Add(pick,new StackPanel());
  var both=Columns(customFields,2);
  dnsIps=Input(Add(both,new StackPanel()),"Server IP addresses, separated by commas");
  dnsTemplate=Input(Add(both,new StackPanel()),Os.Win?"DNS over HTTPS address (blank for unencrypted)":"DNS over TLS name (blank for unencrypted)");
  accountCard=Box(content);
  Account();
  dnsPick.Changed=()=>{ShowChoice();sides.InvalidateMeasure();UpdateDns();};
  ShowChoice();

  // Only for Obscura's own DNS, in use or chosen above. Search can still show it, with a line that says so.
  var block=Box(content);blockCard=(Border)block.Parent;blockAsked=false;block.Tag=new Action(()=>{blockAsked=true;UpdateDns();});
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
  UpdateDns();
 }
 void DnsSpeedCard(Panel to){
  var speed=Box(to);
  Text(speed,DnsSpeedTitle,17,White,true);
  Hint(speed,"Looks up example.com with each provider through the VPN. Your DNS and connection do not change.");
  var row=Add(speed,new DockPanel{Margin=new Thickness(0,12,0,0)});
  dnsSpeed=Btn(Line(row),"Test DNS speed",()=>Send(new Map{{"action","dns"},{"mode","speed"}}));dnsSpeed.Margin=new Thickness(0);DockPanel.SetDock((UIElement)dnsSpeed.Parent,Dock.Left);
  speedLine=Line(row);speedLine.Margin=new Thickness(12,0,0,0);speedLine.VerticalAlignment=VerticalAlignment.Center;Bare(Btn(speedLine,"Show last results",ShowSpeedRows),"Show the last DNS speed results");
  // Closed until a test is run. The last results are a press away.
  speedRows=Add(speed,new StackPanel{Visibility=Visibility.Collapsed});speedRows.Tag=new Action(ShowSpeedRows);
  FillSpeed();speedLine.Visibility=speedRows.Children.Count==0?Visibility.Collapsed:Visibility.Visible;
 }
 const string DnsSpeedTitle="DNS speed from your exit";
 StackPanel speedLine;Border blockCard;bool blockAsked;
 void ShowSpeedRows(){speedRows.Visibility=Visibility.Visible;speedLine.Visibility=Visibility.Collapsed;}
 // What is chosen for each kind, so looking at another kind loses nothing.
 readonly Dictionary<string,List<string>> spreadChosen=new Dictionary<string,List<string>>();
 static readonly string[] Homes={"cloudflare:United States","controld:Canada","nextdns:United States","dnssb:Germany","adguard:Cyprus","quad9:Switzerland"};
 static string HomeOf(string id){return Homes.First(h=>h.StartsWith(BrandOf(id)+":")).Split(':')[1];}
 static List<string> Suggested(string kind){return kind=="none"?SpreadDefault.Split(',').ToList():Presets.Where(c=>c.Kind==kind).Select(c=>c.Id).ToList();}
 void FillSpread(){
  string kind=spreadKind;if(!spreadChosen.ContainsKey(kind))spreadChosen[kind]=Suggested(kind);
  var chosen=spreadChosen[kind];
  spreadList.Children.Clear();spreadPicks.Clear();
  foreach(var c in Presets.Where(c=>c.Kind==kind)){
   string id=c.Id;var lines=new StackPanel();
   Text(lines,c.Name.Split(':')[0],14,White,true);Text(lines,HomeOf(id),12,Muted);
   var box=Named(Add(spreadList,new CheckBox{Content=lines,IsChecked=chosen.Contains(id),Style=(Style)window.FindResource("Tile"),Margin=new Thickness(0,0,0,8),ToolTip=c.Name+"\n"+c.About}),c.Name+", "+HomeOf(id));
   box.Checked+=(o,e)=>{if(!chosen.Contains(id))chosen.Add(id);CountSpread();};box.Unchecked+=(o,e)=>{chosen.Remove(id);CountSpread();};
   spreadPicks[id]=box;
  }
  CountSpread();
 }
 void CountSpread(){
  int n=spreadPicks.Values.Count(b=>b.IsChecked==true);
  spreadCount.Text=n<2?"Choose at least 2 providers.":n+" chosen.";
  spreadCount.Foreground=B(n<2?Amber:Muted);
  ShowApply();
 }
 // Only when there is something to apply. A provider that does not answer can be set again.
 void ShowApply(){
  if(dnsPick==null || dnsApply==null)return;
  string id=Chosen;bool spread=id=="spread";var picks=spreadPicks.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();
  bool same=Dns.Count>0 && id==S(Dns,"provider") && DnsProblem=="" && !(id=="custom" || Personal(id)) && (!spread || new HashSet<string>(picks).SetEquals(SpreadIds()));
  dnsApply.Background=B(same?"#211F1E":"#FF6A33");dnsApply.Foreground=B(same?"#F5F1EA":"#171310");
  dnsApply.IsEnabled=!same && (ready && !busy || preview) && (!spread || picks.Length>=2);dnsApply.ToolTip=same?"In use now":null;ToolTipService.SetShowOnDisabled(dnsApply,true);
 }
 void ShowChoice(){
  string id=Chosen;
  choiceAbout.Text=dnsPick.About;ShowApply();
  Unveil(personalFields,Personal(id));
  Unveil(spreadFields,id=="spread");
  Unveil(customFields,id=="custom");
  ((FrameworkElement)accountCard.Parent).Visibility=personalFields.Visibility;
  if(Personal(id)){dnsId.Text=SavedId(id);dnsDevice.Text=SavedDevice(id);Account();}
  if(id=="custom" && dnsIps.Text==""){var c=ApprovedDns();dnsIps.Text=string.Join(", ",(Val(c,"servers") as System.Collections.IEnumerable??new object[0]).Cast<object>());Uri named;dnsTemplate.Text=Os.Win?S(c,"template"):Uri.TryCreate(S(c,"template"),UriKind.Absolute,out named)?named.Host:"";}
 }
 // Before something keeps this provider for later: without its ID or servers, the helper would refuse it every time.
 static void MustBeSetUp(string id){if(id=="custom"?Val(ApprovedDns(),"servers")==null:Personal(id) && SavedId(id)=="")throw new Exception("Set this provider up under "+PathOf(DnsPage)+" first.");}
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
  if(!ready)throw new Exception(HelperFirst);
  if(busy || Running())throw new Exception("A VPN task is already running.");
  var ips=dnsIps.Text.Split(new[]{',',';',' '},StringSplitOptions.RemoveEmptyEntries);
  IPAddress parsed;var wrong=ips.FirstOrDefault(x=>!Regex.IsMatch(x,@"\A([0-9]{1,3}(\.[0-9]{1,3}){3}|[0-9A-Fa-f:.]*:[0-9A-Fa-f:.]*)\z") || !IPAddress.TryParse(x,out parsed));     // 8.8.8 would be read as 8.8.0.8.
  if(ips.Length==0 || ips.Length>4)throw new Exception("Enter one to four DNS server IP addresses.");
  if(wrong!=null)throw new Exception("Not a valid IP address: "+wrong);
  string template=dnsTemplate.Text.Trim();
  if(!Os.Win && template!="" && !Regex.IsMatch(template,@"\A(https://)?[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+(/[^\s]*)?\z"))throw new Exception("The DNS over TLS name must look like dns.example.com.");
  if(Os.Win && template!="" && !Regex.IsMatch(template,@"\Ahttps://[A-Za-z0-9.-]+(:[0-9]{1,5})?/"))throw new Exception("The DNS over HTTPS address must start with https:// and include a path, such as https://host/dns-query.");
  if(template=="" && !Ask("Use these servers without encryption? Lookups to public servers still travel inside the VPN to your exit.","Use them"))return;
  // On Linux every change of DNS asks for a password, so the helper takes these like any other provider.
  if(!Os.Win){Send(new Map{{"action","dns"},{"mode","custom"},{"servers",ips},{"template",template}});return;}
  var spec=Convert.ToBase64String(Encoding.UTF8.GetBytes(Json.Serialize(new Map{{"servers",ips},{"template",template}})));

  requested=Now;foreign=false;lastAction="dns";
  Elevate(new[]{"-DnsAction","custom","-DnsSpec",spec,"-StatusFile",F("status.json")},ok=>{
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
   :health=="waiting"?(own?"Obscura is disconnected, "+(Os.Win?"so Windows uses your normal DNS.":"so your computer uses its normal DNS."):"Obscura is disconnected. This provider is used once it connects.")
   :provider=="network"?"Lookups go to your network, outside the VPN."
   :S(d,"note")!=""?"Nearest servers: "+S(d,"note")
   :S(d,"relay")=="spread"?"Each website sticks to one provider."
   :S(d,"relay")=="oblivious"?"A relay passes on sealed lookups. The DNS provider sees the relay's IP address, not your exit's."
   :own?"Lookups stay inside the VPN.":"Lookups go through the VPN to this provider.";
  dnsAbout.Foreground=B(DnsProblem!="" || paused || provider=="network"?Amber:Muted);
  bool live=known && health!="waiting";
  dnsSecure.Text=!live?"—":own || paused?"Inside the VPN":provider=="network"?"Outside the VPN":!Yes(d,"encrypted")?"Not encrypted":S(d,"relay")=="oblivious"?"Sealed, through a relay":S(d,"relay")!=""?"Encrypted":S(d,"via")=="quic"?"DNS over QUIC":S(d,"via")=="tls"?"DNS over TLS":S(d,"via")=="windows"?"DNS over HTTPS, by Windows":Os.Win?"DNS over HTTPS":"DNS over TLS";
  dnsSecure.Foreground=B(!live?Muted:Yes(d,"encrypted") || own || paused?Good:Amber);
  dnsHealth.Text=!live?"—":health=="ok"?(own?"Active":"Answering"):health=="checking" || health=="applying"?"Checking":paused?"Paused":health=="failing"?"Not answering":"Stopped";
  dnsHealth.Foreground=B(health=="ok"?Good:health=="failing" || health=="stopped" || paused?Amber:Muted);
  dnsServers.Text=!live?"—":S(d,"relay")=="spread" && !paused?S(d,"over"):S(d,"relay")!="" && !paused?"dnscry.pt, through a relay":S(d,"servers").Replace(";","\n");
  bool idle=ready && !busy || preview;dnsSpeed.IsEnabled=idle && S(state,"state")=="connected";
  dnsPause.Content=paused?"Resume filter":"Pause filter for 5 minutes";
  dnsPause.IsEnabled=idle && live && (paused || !own || blocking);
  dnsReset.Visibility=known && !own?Visibility.Visible:Visibility.Collapsed;dnsReset.IsEnabled=idle;
  ShowApply();blockSave.IsEnabled=idle && blocksShown;
  var active=Val(state,"dnsBlock") as Map;
  if(!blocksShown && active!=null){blocksShown=true;foreach(var b in blocks)b.Value.IsChecked=Yes(active,b.Key);blockSave.IsEnabled=idle;}
  blockCard.Visibility=known && !own && !blockAsked && dnsPick.Id!="obscura"?Visibility.Collapsed:Visibility.Visible;
  blockNote.Text=known && !own?"These filters only work with Obscura DNS. "+S(d,"name")+" is in use now.":"Mullvad's own filters, applied by Obscura. They also apply in the official Obscura app.";
 }
 // The speed test names a provider once, whichever of its filters is in use.
 static bool Tested(string id,Map dns){
  string now=S(dns,"provider");var used=now=="spread"?SpreadIds():new[]{now};
  return id!="" && used.Any(u=>BrandOf(u)==id);
 }
 void FillSpeed(){
  speedRows.Children.Clear();
  var last=Parse(Value("DnsBenchmark"));
#if PREVIEW
  last=new Map{{"time",Now-3600000},{"city","Amsterdam"},{"rows","cloudflare:Cloudflare,nextdns:NextDNS,controld:Control D,adguard:AdGuard DNS,quad9:Quad9,dnssb:DNS.SB,obscura:Obscura DNS".Split(',').Select((x,i)=>new Map{{"provider",x.Split(':')[0]},{"name",x.Split(':')[1]},{"ms",Math.Round(2.1+i*3.4,1)},{"failed",0}}).ToArray()}};
#endif
  // An earlier version tested more providers.
  var rows=Rows(Json.Serialize(Val(last,"rows"))).Where(x=>Brands.Any(b=>b.Id==S(x,"provider"))).ToList();
  if(rows.Count==0)return;
  Hint(speedRows,"From "+S(last,"city")+", "+Stamp(last,"time")+".");
  Header(speedRows,new[]{"Provider","","Lookup","Failed"});
  foreach(var x in rows){
   var line=Header(speedRows,new[]{S(x,"name"),"",Ms(x,"ms"),S(x,"failed")+"/6"},false);if(!Tested(S(x,"provider"),Dns))continue;
   var tag=InUseTag(line,"This provider answers your lookups now.");tag.HorizontalAlignment=HorizontalAlignment.Left;tag.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(tag,1);
  }
 }

 // ---- The user's own Control D or NextDNS account. Read-only: it lists what the key can see and never changes it.
 static readonly byte[] Salt=Encoding.UTF8.GetBytes("Hopscura account key");
 static string KeyName(string provider){return provider=="nextdns"?"NextDnsKey":"ControlDKey";}
 static bool HasKey(string provider){return Value(KeyName(provider))!="";}
 static void PutKey(string provider,string kept){Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,KeyName(provider),kept);}
 // The keyring of a Linux desktop may have to be unlocked first, so never where the window waits for it.
 static void ForgetKey(string provider){
  string name=KeyName(provider),kept=Value(name);using(var key=Registry.CurrentUser.OpenSubKey(HK,true))if(key!=null)key.DeleteValue(name,false);
  Task.Run(()=>{try{Hopscura.Keyring.Forget(name,kept);}catch(Exception){}});
 }
 static string KeyPlace(bool saved,bool ring){
  return Os.Win?saved?"Your key is saved, encrypted for your Windows account.":"The key is encrypted for your Windows account and stays on this PC."
   :saved?ring?"Your key is saved in your desktop's keyring, which is encrypted.":"Your key is saved in a file only your user can read. It is not encrypted, because no keyring accepted it."
   :"The key goes into your desktop's keyring, which is encrypted. Without a keyring it is saved in a file only your user can read.";
 }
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
  bool next=provider=="nextdns",saved=HasKey(provider);
  string brand=next?"NextDNS":"Control D";
  accountCard.Children.Clear();
  Text(accountCard,"Pick from your "+brand+" account (optional)",17,White,true);
  Hint(accountCard,next?"Paste the API key from the bottom of my.nextdns.io/account. Hopscura only reads your list of profiles."
   :"Create a Read token under API in your Control D dashboard. Leave Allowed IPs empty, because your VPN exit changes. Hopscura only reads your list of endpoints.");
  if(!saved)Label(accountCard,next?"API key":"API token");
  var row=Add(accountCard,new DockPanel{Margin=new Thickness(0,saved?6:0,0,0)});var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  if(saved){
   Btn(right,"Remove key",()=>{ForgetKey(provider);Account();Note("Removed the "+brand+" key.");}).Margin=new Thickness(0);
   Btn(Line(row),next?"Show my profiles":"Show my endpoints",()=>LoadAccount(provider,null,false));
  }else{
   Btn(right,"Connect",()=>{
    string key=accountKey.Password.Trim();
    if(!Regex.IsMatch(key,@"\A[\x21-\x7e]{8,300}\z"))throw new Exception("Paste your "+brand+" key first.");
    LoadAccount(provider,key,true);
   }).Margin=new Thickness(0);
   accountKey=Named(Add(row,new PasswordBox{Margin=new Thickness(0,0,12,0),MaxLength=300}),brand+" key");
  }
  accountNote=Text(accountCard,KeyPlace(saved,Hopscura.Keyring.Holds(Value(KeyName(provider)))),13,Muted);
  accountNote.Margin=new Thickness(0,9,0,0);
  accountList=Add(accountCard,new StackPanel());
 }
 // key: one typed just now, or null for the saved one.
 void LoadAccount(string provider,string key,bool save){
  if(preview)return;
  string name=KeyName(provider),kept=Value(name);var list=accountList;accountNote.Text="Reading your account…";accountNote.Foreground=B(Muted);
  Task.Run(()=>{
   List<Map> rows=null;string error=null,put=null;
   if(key==null)try{key=Hopscura.Keyring.Open(name,kept,out put);}catch(Exception){key="";}
   try{
    if(key=="")throw new Exception(Hopscura.Keyring.Holds(kept)?"Your desktop's keyring did not give the key. Unlock it and try again, or remove the key and paste it again.":"The saved key cannot be read. Remove it and paste it again.");
    rows=Endpoints(provider,Download(provider,key));if(save)put=Hopscura.Keyring.Close(name,key);
   }catch(Exception e){error=e.Message;}
   window.Dispatcher.BeginInvoke(new Action(()=>Safe(()=>{
    // Not when it was removed meanwhile.
    if(put!=null && Value(name)==kept)PutKey(provider,put);
    if(page!=DnsPage || list!=accountList)return;      // The user moved on.
    if(error!=null){accountNote.Text=error;accountNote.Foreground=B(Amber);return;}
    if(put!=null)Account();
    ShowEndpoints(provider,rows);
   })));
  });
 }
 void ShowEndpoints(string provider,List<Map> rows){
  accountList.Children.Clear();
  if(rows.Count==0){Hint(accountList,provider=="nextdns"?"This account has no profiles yet.":"This account has no endpoints yet. Add one in your Control D dashboard.");return;}
  foreach(var item in rows){
   var x=item;var line=Item(accountList);
   var use=Btn(Line(line),"Use",()=>{dnsId.Text=S(x,"id");ApplyDns();});WordOnly(use,true);DockPanel.SetDock((UIElement)use.Parent,Dock.Right);
   Named(use,"Use "+S(x,"name"));
   Text(line,S(x,"name")+(S(x,"profile")==""?"":"   ·   "+S(x,"profile")),15,White,true).Margin=new Thickness(0,0,12,0);
   Mono(line,S(x,"id"));
  }
 }

 // ---- DNS in a profile. An absent value leaves whatever DNS is set.
 sealed class DnsField {
  public DnsPick Pick;public TextBox Id,Device;
  public string Raw {get{return Pick.Id+"|"+Id.Text.Trim()+"|"+Device.Text.Trim();}}
  public Map Read(){
   string provider=Pick.Id;if(provider=="")return null;
   var m=new Map{{"provider",provider}};
   if(Personal(provider)){m["id"]=CleanId(provider,Id.Text);m["device"]=CleanDevice(Device.Text);}else MustBeSetUp(provider);
   return m;
  }
 }
 static DnsField DnsPicker(Panel p,Map saved){
  Label(p,"Provider");
  var f=new DnsField{Pick=new DnsPick(p,p,S(saved,"provider"),"DNS for this profile",false,new Preset("","Keep whatever DNS is set","",""))};
  var own=Add(p,new StackPanel());var pair=Columns(own,2);
  f.Id=Input(Add(pair,new StackPanel()),"Profile or resolver ID",S(saved,"id"));
  f.Device=Input(Add(pair,new StackPanel()),"Device name for its logs (optional)",S(saved,"device"));f.Device.MaxLength=40;
  Action show=()=>Unveil(own,Personal(f.Pick.Id));
  f.Pick.Changed=()=>{var id=f.Pick.Id;if(Personal(id)){f.Id.Text=SavedId(id);f.Device.Text=SavedDevice(id);}show();};
  show();return f;
 }
 static bool ValidDns(Map m){
  string provider=S(m,"provider"),id=S(m,"id");
  if(provider=="network" || !Known(provider))return false;
  return Personal(provider)?ValidId(provider,id) && Regex.IsMatch(S(m,"device"),@"\A[A-Za-z0-9 \-]{0,40}\z"):true;
 }
}
