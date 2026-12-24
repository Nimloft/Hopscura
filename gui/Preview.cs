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
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Only in the preview build: checks of the logic, and a picture of every page.
partial class Desktop {
#if PREVIEW
 // Real places, to look at the map near, far and across the date line.
 const string MapCities="{\"locations\":{\"gb-lon\":{\"country\":\"UK\",\"city\":\"London\",\"latitude\":51.514125,\"longitude\":-0.093689},\"gb-mnc\":{\"country\":\"UK\",\"city\":\"Manchester\",\"latitude\":53.5,\"longitude\":-2.216667},\"be-bru\":{\"country\":\"Belgium\",\"city\":\"Brussels\",\"latitude\":50.833333,\"longitude\":4.333333},\"nl-ams\":{\"country\":\"Netherlands\",\"city\":\"Amsterdam\",\"latitude\":52.35,\"longitude\":4.916667},\"us-lax\":{\"country\":\"USA\",\"city\":\"Los Angeles, CA\",\"latitude\":34.052235,\"longitude\":-118.243683},\"jp-tyo\":{\"country\":\"Japan\",\"city\":\"Tokyo\",\"latitude\":35.685,\"longitude\":139.751389},\"us-nyc\":{\"country\":\"USA\",\"city\":\"New York, NY\",\"latitude\":40.73061,\"longitude\":-73.935242},\"us-was\":{\"country\":\"USA\",\"city\":\"Washington DC\",\"latitude\":38.889484,\"longitude\":-77.035278},\"jp-osa\":{\"country\":\"Japan\",\"city\":\"Osaka\",\"latitude\":34.672314,\"longitude\":135.484802},\"se-sto\":{\"country\":\"Sweden\",\"city\":\"Stockholm\",\"latitude\":59.3289,\"longitude\":18.0649},\"no-osl\":{\"country\":\"Norway\",\"city\":\"Oslo\",\"latitude\":59.916667,\"longitude\":10.75},\"dk-cph\":{\"country\":\"Denmark\",\"city\":\"Copenhagen\",\"latitude\":55.666667,\"longitude\":12.583333},\"es-mad\":{\"country\":\"Spain\",\"city\":\"Madrid\",\"latitude\":40.408566,\"longitude\":-3.69222},\"it-mil\":{\"country\":\"Italy\",\"city\":\"Milan\",\"latitude\":45.466667,\"longitude\":9.2},\"fr-par\":{\"country\":\"France\",\"city\":\"Paris\",\"latitude\":48.866667,\"longitude\":2.333333},\"ro-buh\":{\"country\":\"Romania\",\"city\":\"Bucharest\",\"latitude\":44.433333,\"longitude\":26.1},\"au-syd\":{\"country\":\"Australia\",\"city\":\"Sydney\",\"latitude\":-33.861481,\"longitude\":151.205475},\"au-mel\":{\"country\":\"Australia\",\"city\":\"Melbourne\",\"latitude\":-37.815018,\"longitude\":144.946014},\"nz-akl\":{\"country\":\"New Zealand\",\"city\":\"Auckland\",\"latitude\":-36.848461,\"longitude\":174.763336}}}";
 const string SampleDevices="{\"success\":true,\"body\":{\"devices\":[{\"PK\":\"2bmen1byrpr\",\"name\":\"Windows PC\",\"resolvers\":{\"uid\":\"2bmen1byrpr\"},\"profile\":{\"PK\":\"x\",\"name\":\"Everyday\"}},{\"PK\":\"bad/../id\",\"name\":\"Bad\"}]}}";
 static void Must(bool ok,string what){if(!ok)throw new Exception("Check failed: "+what);}
 static void Refused(Action a,string what){try{a();}catch{return;}throw new Exception("Check failed, accepted: "+what);}
 // Logic with no window of its own. The preview build stops here if any of it breaks.
 static void Checks(){
  Must(CleanId("nextdns"," https://dns.nextdns.io/ABCDEF/pc ")=="abcdef" && CleanId("controld","https://dns.controld.com/abcd1234")=="abcd1234","IDs from a pasted address");
  Refused(()=>CleanId("nextdns","12345"),"short ID");Refused(()=>CleanId("controld","ab cd;"),"ID with symbols");
  Must(Kinds.All(k=>Suggested(k.Split(':')[0]).Count>=2) && Presets.Concat(Retired).All(c=>KindName(c.Kind)!="") && Presets.All(c=>HomeOf(c.Id)!="" && Brands.Any(h=>h.Id==BrandOf(c.Id))),"the providers and their filters");
  Must(CheckSpread(new[]{"dnssb","quad9"})=="dnssb,quad9" && SpreadIds().Length==4 && SpreadIds().All(x=>Variant(x).Kind=="none"),"spread providers");
  Refused(()=>CheckSpread(new[]{"dnssb"}),"one provider to spread over");
  Must(Known("controld-hagezi-pro") && Known("nextdns") && !Known("dnsforge") && !Known("") && NameOf("controld")=="Control D Premium","known DNS choices");
  // One entry per provider. Free or Premium and what to block follow, and a provider from 1.1.0 is only there where it is in use.
  Func<string,DnsPick> pickOf=id=>{var p=new StackPanel();return new DnsPick(p,p,id,"DNS",true);};
  foreach(var c in Presets.Concat(Retired).Concat(Brands))Must(pickOf(c.Id).Id==c.Id && pickOf(c.Id).List.SelectedIndex>=0,"choosing "+c.Id);
  var plan=pickOf("controld-hagezi-pro");Must(plan.List.Items.Count==Brands.Length && pickOf("dns4eu").List.Items.Count==Brands.Length+1 && pickOf("gone").Id=="obscura","the DNS list");
  plan.Show("controld");Must(plan.Id=="controld","Premium");plan.Show("cloudflare-family");Must(plan.Id=="cloudflare-family" && plan.About.Contains("adult"),"another provider's filter");
  var devices=Endpoints("controld",SampleDevices);
  Must(devices.Count==1 && S(devices[0],"id")=="2bmen1byrpr" && S(devices[0],"profile")=="Everyday","Control D endpoints");
  var profiles=Endpoints("nextdns","{\"data\":[{\"id\":\"c2ke6a\",\"role\":\"owner\",\"name\":null}]}");
  Must(profiles.Count==1 && S(profiles[0],"name")=="Unnamed","NextDNS profiles");
  Must(Endpoints("controld","<html>").Count==0,"unexpected account answer");
  var good=Parse("{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"FR\",\"relay\":{\"only\":\"\",\"exclude\":\"FR\"},\"privacy\":true,\"test\":false,\"dns\":{\"provider\":\"nextdns\",\"id\":\"abcdef\",\"device\":\"My PC\"},\"extra\":1}");
  var text=BackupText(new[]{new KeyValuePair<string,Map>("Travel",good)},Favourites(),k=>k=="SlowPercent"?"70":k=="AppProfiles" || k=="Schedules" || k=="Hotkeys"?Value(k):"");
  var b=ReadBackup(text);var back=(Map)b.Profiles["Travel"];
  Must(b.Skipped==0 && b.Favourites.Count==2 && S(b.Settings,"SlowPercent")=="70" && !back.ContainsKey("extra") && Rows(S(b.Settings,"Schedules")).Count==2 && Rows(S(b.Settings,"AppProfiles")).Count==2 && S(b.Settings,"Hotkeys").Contains("Ctrl+Alt+H") && S((Map)back["dns"],"id")=="abcdef","backup round trip");
  var bad=ReadBackup(text.Replace("\"Travel\"","\"bad name\"").Replace("mullvad-ie","../ie").Replace("\"70\"","\"999\"").Replace("Ctrl+Alt+H","Ctrl+C").Replace("game.exe","game.bat"));
  Must(bad.Profiles.Count==0 && bad.Skipped==3 && bad.Favourites.Count==1 && !bad.Settings.ContainsKey("SlowPercent") && !S(bad.Settings,"Hotkeys").Contains("+C") && Rows(S(bad.Settings,"AppProfiles")).Count==1,"bad backup entries");
  Must(ReadBackup(text.Replace("\"provider\":\"nextdns\"","\"provider\":\"network\"")).Profiles.Count==0,"profile with outside DNS");
  Refused(()=>ReadBackup("{\"app\":\"Other\"}"),"foreign file");
  // Automation: the same rules the engine applies.
  foreach(var fine in new[]{"Ctrl+Alt+H","Ctrl+Shift+5","Ctrl+F9","Win+Alt+Z"})Must(Keys(fine)!=null,"shortcut "+fine);
  foreach(var wrong in new[]{"H","Ctrl+C","Shift+F4","Alt+F4","Ctrl+Ctrl+H","Ctrl+Alt+F12","Ctrl+Alt+","Ctrl+Alt+Delete",""})Must(Keys(wrong)==null,"shortcut accepted: "+wrong);
  Must(Keys("Ctrl+Alt+H")[0]==3 && Keys("Ctrl+Alt+H")[1]==72,"shortcut codes");
  Must(Shortcuts("{\"connect\":\"Ctrl+Alt+H\",\"fresh\":\"Ctrl+Alt+H\",\"evil\":\"Ctrl+Alt+K\"}").Count==1,"duplicate shortcut");
  var screens=new Rect(0,0,2560,1440);
  Must(Spot("100,80,1200,800,1",screens,920,690)[4]==1 && Spot("2500,1400,1200,800,0",screens,920,690)==null && Spot("-3000,80,1200,800,0",screens,920,690)==null && Spot("100,80,300,200,0",screens,920,690)[2]==920 && Spot("0,0,9000,9000,0",screens,920,690)[2]==2560 && Spot("x",screens,920,690)==null && Spot("",screens,920,690)==null,"window place");
  var day=new DateTime(2026,12,22,12,0,0);Func<double,object> at=x=>(object)new DateTimeOffset(day.AddDays(x)).ToUnixTimeMilliseconds();
  Must(Subscription(new Map{{"signedIn",true},{"until",at(20)}},day)=="Subscription ends on 11 January 2027." && Subscription(new Map{{"signedIn",true},{"until",at(2)},{"renews",at(2)}},day).StartsWith("Subscription renews on") && Subscription(new Map{{"signedIn",true},{"until",at(-2)}},day).StartsWith("Subscription ended") && Subscription(new Map{{"signedIn",false}},day)=="Obscura is not signed in." && Subscription(new Map(),day)=="","subscription text");
  Must(EndsSoon(new Map{{"until",at(2)}},day)!="" && EndsSoon(new Map{{"until",at(2)},{"renews",at(2)}},day)=="" && EndsSoon(new Map{{"until",at(9)}},day)=="" && EndsSoon(new Map(),day)=="","subscription warning");
  Func<string,Map> net=s=>new Map{{"state",s},{"network","Home"}};var linked=net("disconnected");linked["networkProfile"]="Work";var held=net("disconnected");held["killSwitch"]="blocking";
  Must(StartStep(true,false,false,net("disconnected"))=="connect" && StartStep(false,false,false,net("disconnected"))=="wait" && StartStep(true,true,false,net("disconnected"))=="wait" && StartStep(true,false,false,new Map())=="wait" && StartStep(true,false,false,new Map{{"state","disconnected"}})=="wait","connect on start, waiting");
  Must(StartStep(true,false,false,net("connected"))=="stop" && StartStep(true,false,false,net("connecting"))=="stop" && StartStep(true,false,true,net("disconnected"))=="stop" && StartStep(true,false,false,linked)=="stop" && StartStep(true,false,false,held)=="stop","connect on start, stopping");
  var hung=net("unknown");Must(StartStep(true,false,false,hung)=="wait","connect on start, while the service starts");
  hung["service"]="stopped";Must(StartStep(true,false,false,hung)=="connect" && StartStep(false,false,false,hung)=="wait" && StartStep(true,false,true,hung)=="stop","connect on start, service stopped");
  var wait=new HashSet<string>();Flip(wait,"tcp");Must(wait.Count==1,"change waiting");Flip(wait,"tcp");Must(wait.Count==0,"change switched back");Flip(wait,"rotateKey");Flip(wait,"rotateKey");Must(wait.Count==1,"key rotated twice");
  Func<string,Map> on53=s=>Parse("{\"state\":\"connected\",\"network\":\"Cafe\",\"relay\":\"BRU-001\""+s+"}");
  Must(Port53(on53(",\"port\":53"),"") && !Port53(on53(",\"port\":53"),"Cafe|BRU-001") && Port53(on53(",\"port\":53"),"Home|BRU-001") && !Port53(on53(",\"port\":443"),"") && !Port53(on53(""),""),"port 53 warning");
  var made=Parse("{\"exit\":\"x1\",\"profile\":\"Work\"}");var known=new[]{"Travel","Work"};
  Must(UsedProfile(made,"x1",false,"Travel",known)=="Work" && UsedProfile(made,"x1",true,"Travel",known)=="Travel" && UsedProfile(made,"x2",false,"Travel",known)=="Travel" && UsedProfile(made,"x1",false,"",new[]{"Travel"})=="" && UsedProfile(new Map(),"",false,"",known)=="","profile for a new exit");
  Func<string,Map> kill=s=>Parse("{\"state\":\"connected\",\"killSwitch\":\"off\""+s+"}");
  Must(TipKill(kill(""),"") && !TipKill(kill(""),"0") && !TipKill(kill(""),"\"0\"") && !TipKill(kill(",\"dns\":{\"provider\":\"network\"}"),"") && !TipKill(Parse("{\"state\":\"connected\",\"killSwitch\":\"on\"}"),"") && !TipKill(Parse("{\"state\":\"disconnected\",\"killSwitch\":\"off\"}"),""),"kill switch tip");
  Must(EntryAllowed("BE","","") && EntryAllowed("BE","BE,NL","FR") && !EntryAllowed("BE","NL","") && !EntryAllowed("BE","","BE") && EntryAllowed("","NL",""),"entry server country");
  var servers=EntryServers("[{\"id\":\"BRU-001\",\"city_name\":\"Brussels\",\"country_code\":\"be\"},{\"id\":\"bad id\",\"city_name\":\"X\",\"country_code\":\"be\"}]");
  Must(servers.Count==1 && servers[0].Text=="Belgium, Brussels  ·  BRU-001" && EntryServers("<html>").Count==0,"entry server list");
  var pin=Parse("{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\",\"id\":\"BRU-001\"},\"privacy\":true,\"test\":false}");
  Must(S((Map)CleanProfile(pin)["relay"],"id")=="BRU-001","entry server in a backup");((Map)pin["relay"])["id"]="a b";Must(CleanProfile(pin)==null,"bad entry server in a backup");
  // 1.3.0: the hop buttons, latency line, job steps and entry server times.
  Must(EntryWarns(new Map{{"killSwitch","off"}},"") && EntryWarns(new Map{{"killSwitch","ready"}},"") && !EntryWarns(new Map{{"killSwitch","on"}},"") && !EntryWarns(new Map{{"killSwitch","off"}},"0"),"entry server warning");
  var timed=EntryServers("[{\"id\":\"BRU-001\",\"city_name\":\"Brussels\",\"country_code\":\"be\"},{\"id\":\"PAR-002\",\"city_name\":\"Paris\",\"country_code\":\"fr\"}]",EntryTimes("[{\"id\":\"par-002\",\"ms\":14},{\"id\":\"a b\",\"ms\":1},{\"id\":\"BRU-001\"}]"));
  Must(timed[0].Id=="PAR-002" && timed[0].Text.EndsWith("PAR-002  ·  14 ms") && !timed[1].Text.Contains(" ms"),"entry server times");
  var lately=Rows("[{\"relay\":\"A\",\"exit\":\"x\",\"ms\":30},{\"relay\":\"A\",\"exit\":\"x\",\"ms\":null},{\"relay\":\"A\",\"exit\":\"x\",\"ms\":20},{\"relay\":\"B\",\"exit\":\"x\",\"ms\":99},{\"relay\":\"A\",\"exit\":\"x\",\"ms\":98}]");
  var line=Recent(lately,"A","x");Must(line.Length==3 && line[0]==20 && double.IsNaN(line[1]) && line[2]==30 && Recent(lately,"C","x").Length==0,"recent latency");
  int stepAt;Must(JobSteps(new Map{{"stage","connecting"},{"entry",true}},false,out stepAt).Length==2 && stepAt==1 && JobSteps(new Map{{"stage","test"}},false,out stepAt).Length==3 && stepAt==1 && JobSteps(new Map{{"stage","ping"}},false,out stepAt).Length==2 && stepAt==0,"job steps");
  Must(Tell(Parse("{\"k\":\"entry\",\"t\":1,\"city\":\"Paris\",\"server\":\"PAR-002\",\"why\":\"app\"}"))[1]=="New entry server in Paris","new entry in the timeline");
  Must(PathOf(5)=="Protection → Firewall" && PathOf(1)=="Profiles" && PathOf(ObscuraPage)=="Settings → Obscura" && PathOf(WelcomePage)=="Welcome","where a page is");
  Func<string,string> figure=s=>Latency(Parse("{\"ms\":36,\"recent\":82"+s+"}"));
  Must(figure("")=="36 ms" && figure(",\"health\":\"slow\",\"reason\":\"latency\"")=="82 ms" && figure(",\"health\":\"slow\",\"reason\":\"loss\"")=="36 ms" && Latency(new Map())=="","the latency shown");
  Func<string,bool,bool,bool> routeUp=(phase,change,was)=>RouteShown(new Map{{"state",phase}},change,was);
  Must(routeUp("connected",false,false) && !routeUp("disconnected",false,true) && routeUp("disconnected",true,true) && !routeUp("disconnected",true,false) && routeUp("connecting",false,true) && !routeUp("connecting",false,false),"when the route card shows");
  Must(NavOrder.Length==Pages.Length-1 && NavOrder.Distinct().Count()==NavOrder.Length && GroupOf(WelcomePage)<0 && PlaceNames.Length==Groups.Length,"every page has one place");
  // My settings
  var fresh=Fresh();Func<Map,bool,string> also=(x,mine)=>string.Join("|",Traits(x,mine).Select(t=>t.Full)),tags=(x,mine)=>string.Join("|",Traits(x,mine).Select(t=>t.Short));Must(CleanProfile(fresh)!=null && also(fresh,true)=="" && Shown("")==AnyExit && Shown("my-settings")==MineTitle && Shown("Work")=="Work","untouched settings");
  Must(NewExitTip("My-settings").EndsWith("with My settings.") && NewExitTip("Work").EndsWith("your profile Work.") && NewExitTip("").EndsWith("outside your country."),"the name in the New exit tip");
  Func<string,string,string,bool> homeStops=(country,where,home)=>{try{CheckHome("LON-001",country,where,home);return false;}catch(Exception){return true;}};
  Must(homeStops("GB","Abroad","GB") && !homeStops("FR","Abroad","GB") && !homeStops("GB","International","GB") && !homeStops("","Abroad","GB") && AllCountries.ContainsKey(Home()),"an entry server at home");
  var abroad=Parse("{\"where\":\"Exclude\",\"countries\":\"\",\"exclude\":\"FR,US\",\"relay\":{\"only\":\"\",\"exclude\":\"FR,US\",\"id\":\"BRU-001\"},\"privacy\":true,\"test\":false,\"strict\":true}");
  var single=WithRoute(abroad,2);Must(S(single,"where")=="International" && S((Map)single["relay"],"exclude")=="" && S((Map)single["relay"],"id")=="BRU-001" && S(single,"exclude")=="FR,US" && Yes(single,"strict") && S(abroad,"where")=="Exclude","leaving a rule for both hops");
  var both=WithRoute(single,0);Must(S((Map)both["relay"],"exclude")=="FR,US" && CleanProfile(both)!=null,"a rule for both hops covers the entry server");
  Must(NeedsCountries(fresh,1) && NeedsCountries(fresh,4) && !NeedsCountries(fresh,0) && !NeedsCountries(abroad,1),"routes that need a country");
  Must(!((Map)WithEntry(abroad,"")["relay"]).ContainsKey("id") && S((Map)WithEntry(fresh,"PAR-002")["relay"],"id")=="PAR-002","entry server in my settings");
  bool refused=false;try{CheckEntry("PAR-002","FR",abroad);}catch(Exception){refused=true;}Must(refused,"entry server in an avoided country");CheckEntry("BRU-001","BE",abroad);
  Must(RouteLine(abroad)=="Avoids France and United States on both hops" && tags(abroad,false)=="Enters at BRU-001|Strict mode" && tags(abroad,true)=="Avoids 2 countries|Strict mode" && RouteLine(fresh)=="Exit outside my country","what a profile does");
  var much=Parse("{\"where\":\"Countries\",\"countries\":\"NL\",\"exclude\":\"FR\",\"relay\":{\"only\":\"BE,DE\",\"exclude\":\"\"},\"separate\":true,\"owned\":true,\"hosts\":\"M247,Tzulo\",\"dns\":{\"provider\":\"quad9\"}}");
  Must(RouteLine(much)=="Exits in Netherlands" && tags(much,false)=="Avoids France|Enters in 2 countries|Different countries|Mullvad-owned|Avoids 2 companies|DNS: Quad9" && tags(much,true)=="Exits in Netherlands|Avoids France|Enters in 2 countries|Avoids 2 companies|DNS: Quad9" && also(much,false).Contains("No exits at M247 and Tzulo"),"the tags of a profile: "+tags(much,false));
  Must(NextText(fresh)=="Connect picks the fastest exit outside your country." && NextText(much)=="Connect picks the fastest exit in Netherlands." && NextText(abroad).EndsWith("neither server in France or United States."),"what Connect will do");
  Must(Lands("FR,US,NL,BE,DE")=="France, United States, Netherlands and 2 more" && Lands("")=="","country names");
  var both2=Rows("[{\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\",\"country\":\"NL\"},{\"server\":\"nl-ams-wg-101\",\"city\":\"Amsterdam\",\"country\":\"NL\"},{\"server\":\"ie-dub-wg-101\",\"city\":\"Dublin\",\"country\":\"IE\"}]");
  Must(string.Join(",",both2.Select(f=>FavouriteTitle(f,both2)))=="Amsterdam  ·  006,Amsterdam  ·  101,Dublin","two favourites in one city");
  // Thursday 24 December 2026, 12:00
  var noon=new DateTime(2026,12,24,12,0,0);Func<string,string> runs=s=>NextRun(SchedulesIn("["+s+"]"),noon);
  Must(runs("{\"id\":\"a\",\"time\":\"13:00\",\"days\":\"1111111\",\"kind\":\"connect\",\"profile\":\"Work\"}")=="Connects with Work at 13:00" && runs("{\"id\":\"a\",\"time\":\"08:30\",\"days\":\"1111100\",\"kind\":\"connect\",\"profile\":\"\"}")=="Connects tomorrow at 08:30"
   && runs("{\"id\":\"a\",\"time\":\"08:30\",\"days\":\"1001000\",\"kind\":\"dns\",\"provider\":\"quad9\"},{\"id\":\"b\",\"time\":\"09:00\",\"days\":\"1111111\",\"kind\":\"connect\",\"profile\":\"Work\",\"on\":false}")=="DNS changes to Quad9 on Monday at 08:30"
   && runs("{\"id\":\"a\",\"time\":\"12:00\",\"days\":\"0001000\",\"kind\":\"connect\",\"profile\":\"Work\"}")=="Connects with Work on Thursday at 12:00" && runs("")=="","the next schedule");
  // 1.4.0: hosting companies, and what a cancelled task says.
  var pair=Parse("{\"state\":\"connected\",\"relayHost\":\"DataPacket\",\"exitHost\":\"DataPacket\"}");
  Must(SameHost(pair)=="DataPacket" && SameHost(Parse("{\"state\":\"connected\",\"relayHost\":\"\",\"exitHost\":\"\"}"))=="" && SameHost(Parse("{\"state\":\"connected\",\"relayHost\":\"DataPacket\",\"exitHost\":\"M247\"}"))=="" && SameHost(Parse("{\"state\":\"disconnected\",\"relayHost\":\"DataPacket\",\"exitHost\":\"DataPacket\"}"))=="","one company for both hops");
  Must(TipHost(pair,"","") && !TipHost(pair,"\"0\"","") && !TipHost(pair,"","M247, datapacket"),"the hosting company tip");
  var hosted=WithHost(WithHost(fresh,"DataPacket"),"datapacket");Must(S(hosted,"hosts")=="DataPacket" && S(CleanProfile(hosted),"hosts")=="DataPacket" && S(WithRoute(hosted,0),"hosts")=="DataPacket" && also(hosted,true)=="No exits at DataPacket" && S(fresh,"hosts")=="","avoiding a hosting company");
  hosted["hosts"]="a;b";Must(CleanProfile(hosted)==null,"a bad hosting company in a backup");
  Func<string,string,string> gone=(codes,avoided)=>HostGap(JoinHosts("{\"exits\":[{\"provider_id\":\"a\",\"country_code\":\"mx\"},{\"provider_id\":\"b\",\"country_code\":\"nl\"},{\"provider_id\":\"c\",\"country_code\":\"nl\"},{\"provider_id\":\"d\",\"country_code\":\"mx\"},{\"provider_id\":\"e\",\"country_code\":\"za\"}]}",
   "{\"wireguard\":{\"relays\":[{\"hostname\":\"a\",\"active\":true,\"provider\":\"DataPacket\"},{\"hostname\":\"b\",\"active\":true,\"provider\":\"DataPacket\"},{\"hostname\":\"c\",\"active\":true,\"provider\":\"M247\"},{\"hostname\":\"d\",\"active\":false,\"provider\":\"Tzulo\"},{\"hostname\":\"e\",\"active\":true,\"provider\":\"DataPacket\"}]}}"),codes.Split(','),avoided);
  Must(gone("MX","datapacket")=="Mexico only has exits at DataPacket, which you avoid, so Hopscura cannot connect with these settings.","a country with only an avoided company");
  Must(gone("ZA,MX","DataPacket")=="Mexico and South Africa only have exits at DataPacket, which you avoid, so Hopscura cannot connect with these settings.","two such countries");
  Must(gone("NL,MX","DataPacket")=="Mexico only has exits at DataPacket, which you avoid, so Hopscura will not connect there. It uses your other countries.","one country that still works");
  Must(gone("NL","M247,DataPacket")=="Netherlands only has exits at DataPacket and M247, which you avoid, so Hopscura cannot connect with these settings.","two avoided companies");
  Must(gone("NL","DataPacket")=="" && gone("MX","M247")=="" && gone("MX","")=="" && gone("FR","DataPacket")=="" && gone("","DataPacket")=="","no needless warning");
  Must(HostGap(new List<string[]>(),new[]{"MX"},"DataPacket")=="" && JoinHosts("","").Count==0,"no lists yet");
  // 1.5.0: only servers Mullvad owns, and what the exit server is.
  Func<string,string,string> own=(codes,avoided)=>OwnedGap(JoinHosts("{\"exits\":[{\"provider_id\":\"a\",\"country_code\":\"mx\"},{\"provider_id\":\"b\",\"country_code\":\"nl\"},{\"provider_id\":\"c\",\"country_code\":\"nl\"}]}",
   "{\"wireguard\":{\"relays\":[{\"hostname\":\"a\",\"active\":true,\"owned\":false,\"provider\":\"DataPacket\"},{\"hostname\":\"b\",\"active\":true,\"owned\":true,\"provider\":\"Blix\"},{\"hostname\":\"c\",\"active\":true,\"owned\":false,\"provider\":\"M247\"}]}}"),codes.Split(','),avoided);
  Must(own("MX","")=="Mexico has no exits that Mullvad owns, so Hopscura cannot connect with these settings.","a country without owned servers");
  Must(own("MX,NL","").EndsWith("It uses your other countries.") && own("NL","")=="" && own("NL","M247")=="" && own("FR","")=="","owned servers elsewhere");
  Must(own("NL","blix")=="Netherlands has no exits that Mullvad owns outside the companies you avoid, so Hopscura cannot connect with these settings.","owned servers at an avoided company");
  var inRam=Fresh();inRam["ram"]=true;Must(!CleanProfile(inRam).ContainsKey("ram"),"a choice that is gone is not kept");
  Must(ActivityKinds.Length==ActivityEvents.Length,"the kinds of the timeline");
  Func<string,string> kinds=k=>string.Join("",Enumerable.Range(0,ActivityKinds.Length).Where(i=>OfKind(Parse("{\"k\":\""+k+"\",\"t\":1}"),i)));
  foreach(var x in new[]{"connected 02","entry 02","disconnected 02","cancelled 02","error 01","dns 04","killswitch 05","obscura 06","drop 0123","back 023","on 02","off 012","moved 02","strict 012","blocking 015","slow 013","loss 013","new "})Must(kinds(x.Split(' ')[0])==x.Split(' ')[1],"the filter of the timeline for "+x+", not "+kinds(x.Split(' ')[0]));
  var mullvads=Fresh();mullvads["owned"]=true;Must(Yes(CleanProfile(mullvads),"owned") && Yes(WithRoute(mullvads,0),"owned") && !CleanProfile(Fresh()).ContainsKey("owned") && also(mullvads,false)==OwnedTitle && also(mullvads,true)=="","a profile with only owned servers");
  Func<string,string> noted=s=>ExitNote(Parse("{\"exitHost\":\"M247\""+s+"}"));
  Must(noted("")=="Hosted by M247" && noted(",\"exitOwned\":false,\"exitRam\":true")=="Rented from M247  ·  RAM-only" && noted(",\"exitOwned\":true,\"exitRam\":false")=="Owned by Mullvad  ·  Not RAM-only" && ExitNote(new Map())=="Hosting company unknown","what the exit server is");
  // Maximum privacy: valid, never at home, and each allowed exit country leaves an entry server in another one.
  foreach(var home in new[]{"GB","CH","PL","FI",""}){
   var most=PrivateProfile(home);var way=(Map)most["relay"];var ins=S(way,"only").Split(',');var outs=S(most,"countries").Split(',');
   Must(CleanProfile(most)!=null && Json.Serialize(CleanProfile(most)["relay"])==Json.Serialize(way) && !ins.Concat(outs).Contains(home) && outs.All(o=>ins.Any(i=>i!=o)),"maximum privacy from "+home);
   Must(Yes(most,"strict") && Yes(most,"separate") && Yes(most,"owned") && Yes(most,"privacy") && !Yes(most,"test") && S(most,"hosts")=="DataPacket" && S(Val(most,"dns") as Map,"provider")=="obscura","what maximum privacy turns on");
  }
  Must(CancelledText(new Map{{"connected",true}}).Contains("kept") && !CancelledText(new Map()).Contains("kept"),"what a cancelled task says");
  Must(CleanTime("8:05")=="08:05","time");Refused(()=>CleanTime("24:00"),"time 24:00");
  Must(AppRules("[{\"app\":\"a.exe\",\"profile\":\"P\"},{\"app\":\"..\\\\a.exe\",\"profile\":\"P\"},{\"app\":\"b.exe\",\"profile\":\"bad name\"}]").Count==1,"program rules");
  Must(SchedulesIn(Value("Schedules")).Count==2 && SchedulesIn(Value("Schedules").Replace("controld-family","network").Replace("08:30","8:30")).Count==0,"schedules");
  var kept=Without("[{\"app\":\"a.exe\",\"profile\":\"Work\"},{\"app\":\"b.exe\",\"profile\":\"Home\"},{\"kind\":\"dns\",\"provider\":\"quad9\"}]","work");
  Must(kept.Count==2 && S(kept[0],"app")=="b.exe","rules of a deleted profile");
  string samples=Path.GetTempFileName();
  try{
   File.WriteAllText(samples,"{\"time\":1,\"exit\":\"a\"}\nbroken\n{\"time\":2,\"exit\":\"b\"}\n{\"ti");
   using(File.Open(samples,FileMode.Append,FileAccess.Write,FileShare.Read)){var read=RouteSamples(samples,"");Must(read.Count==2 && S(read[0],"exit")=="b","route samples");}
  }finally{File.Delete(samples);}
  Must(RouteSamples(samples,"[{\"time\":3}]").Count==1,"route samples from the registry");
  Must(DaysText("1111100")=="Weekdays" && DaysText("1010000")=="Mon, Wed","days");
  Must(RouteMap.Land(2.3,48.8) && RouteMap.Land(-100,40) && RouteMap.Land(134,-25) && RouteMap.Land(494,-25) && !RouteMap.Land(-35,45) && !RouteMap.Land(51,40),"map outlines");
  var places=RouteMap.Cities(SampleCities);
  Must(places.Count==6 && Math.Abs(RouteMap.Country(places,"GB").Lat-52.5)<.1 && RouteMap.Country(places,"XX")==null,"map places");
  var week=LastDays(Rows(Value("Days")),DateTime.Today);
  Must(week.Count==7 && Real(week[0],"up")==0 && Real(week[6],"up")==20000 && TopExits(week)[0].Key=="nl-ams-wg-006","weekly summary");
  var parts=ByHour(Rows(Value("ExitHours")));
  Must(parts.Count==2 && SlowPart(parts[0].Value,5) && !SlowPart(parts[0].Value,1),"exits by time of day");
  Must(CleanSite(" HTTPS://www.Example.com/a?b=1 ")=="www.example.com" && CleanSite("bücher.example")=="xn--bcher-kva.example","site names");
  foreach(var no in new[]{"","localhost","192.168.1.1","router.lan","ftp://example.com","[::1]","a b.com","-x.com"}){var x=no;Refused(()=>CleanSite(x),"site "+x);}
  Must(HasAddress("{\"Status\":0,\"Answer\":[{\"type\":5,\"data\":\"a.b\"},{\"type\":1,\"data\":\"93.184.216.34\"}]}") && !HasAddress("{\"Status\":0,\"Answer\":[{\"type\":1,\"data\":\"0.0.0.0\"}]}") && !HasAddress("{\"Status\":3}"),"DNS answers");
  var d=new Desktop();
  foreach(var c in new[]{"filter|look:0,1,1,0,","no address|info:0,0,1,0,","not answering|look:0,0,0,0,","certificate|look:1,0,0,0,cert","does not answer|look:1,0,0,0,silent,1","not working|look:1,0,0,0,silent,0","refusing|look:1,0,0,403,","problems|look:1,0,0,503,","answers from|ok:1,0,0,404,"}){
   var want=c.Split(':')[0].Split('|');var v=c.Split(':')[1].Split(',');
   var f=d.Judge("a.example",new SiteFacts{Dns=v[0]=="1",Other=v[1]=="1",OtherAsked=v[2]=="1",Code=int.Parse(v[3]),Fail=v[4],Internet=v.Length>5 && v[5]=="1"});
   Must(f.Title.Contains(want[0]) && f.Level==want[1],"site verdict "+c+" gave "+f.Title);
  }
  Must(Verdict(d.Privacy(PrivacyReport()))=="Everything checked is private" && Verdict(d.Privacy(Parse("{\"mullvad\":true,\"dnsOk\":false,\"checked\":1,\"ipv6\":\"leak\"}")))=="2 things to look at","privacy verdict");
  var told=ReadEvents(new[]{"{\"k\":\"drop\",\"t\":1}","garbage","{\"k\":\"new\",\"t\":2}","{\"k\":\"connected\",\"t\":3,\"city\":\"Oslo\",\"why\":\"rotate\",\"about\":\"1\"}"});
  Must(told.Count==3 && Tell(told[0])[1]=="Connected to Oslo" && Tell(told[0])[2]=="Changes exit every hour" && Tell(told[1])==null && Tell(told[2])[0]=="look","timeline");
  var hits=new[]{"Connect to Netherlands|NL country","Networks|","Kill switch|block internet"}.Select(x=>new Hit{Title=x.Split('|')[0],About="",Words=x.Split('|')[1]}).ToList();
  Must(Match(hits,"net")[0].Title=="Networks" && Match(hits,"net").Count==2 && Match(hits,"conn nether").Count==1 && Match(hits,"internet")[0].Title=="Kill switch" && Match(hits,"zzz").Count==0,"search");
  Must(CleanProfile(WelcomeProfile("apart"))!=null,"welcome profile");
  Must(Heading("Delete A? It goes.")[1]=="It goes." && Heading("First\n\nSecond?")[0]=="First" && Heading("Only")[1]=="","question heading");
  Must(Tell(Parse("{\"k\":\"cancelled\",\"t\":1,\"why\":\"app\"}"))[2]=="From the app" && Tell(Parse("{\"k\":\"cancelled\",\"t\":1,\"why\":\"app\",\"kept\":true}"))[2].EndsWith("was kept"),"a cancel without a connection");
  // Every place that can hold something personal holds "SECRET" or an address here. None of it may come out.
  string old="**********************\r\nUsername: PC\\SECRET\r\nHome country  SECRET\r\nRelay SECRET-001 192.0.2.7\r\n",newLog="Hopscura 1.5.0\r\naction connect\r\n   0.4  pinging round=2 of=5\r\n   3.1  obscura on=true mode=set killError=true\r\nerror WebException 0x80131509 at 120<44\r\nerror SECRET\r\n   4.0  failed name=SECRET\r\n";
  var full=Parse("{\"state\":\"connected\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"slow\",\"reason\":\"latency\",\"text\":\"SECRET\",\"network\":\"SECRET\",\"networkProfile\":\"SECRET\",\"server\":\"SECRET\",\"exit\":\"SECRET\",\"city\":\"SECRET\",\"country\":\"SECRET\",\"relay\":\"SECRET\",\"relayHost\":\"SECRET\",\"killError\":\"SECRET 192.0.2.7\",\"networkError\":\"SECRET 192.0.2.7\",\"errorAt\":\"IOException 0x80131620 at 12\",\"connectError\":\"C:\\\\SECRET\"}");
  string report=Report("",full,Parse("{\"strict\":true,\"only\":\"SECRET\",\"relay\":\"SECRET\"}"),Parse("{\"provider\":\"nextdns\",\"id\":\"SECRET\",\"device\":\"SECRET\",\"name\":\"SECRET\",\"servers\":\"192.0.2.7\",\"health\":\"ok\"}"),Parse("{\"quantum\":true}"),"On",true,Parse("{\"stage\":\"error\",\"text\":\"SECRET\"}"),old+newLog);
  Must(!report.Contains("SECRET") && !report.Contains("192.0.2.7"),"diagnostics kept something personal: "+report);
  foreach(var word in new[]{"connected, quic, route Match","31 ms","slow latency","premium account, ok","Strict mode on","entry server chosen","Kill switch: On, with an error","Last task: error","networkError: yes","errorAt: IOException 0x80131620 at 12","connectError: yes","action connect","pinging round=2 of=5","mode=set killError=true","error WebException 0x80131509 at 120<44"})
   Must(report.Contains(word),"diagnostics lost "+word+": "+report);
 }
 // Checks that need the window's own state.
 void WindowChecks(){
  var firms=HostField(new StackPanel(),"m247,Old Host");Must(firms.Codes()=="M247,Old Host","hosting companies that were saved");
  firms.Search.Text="datapacket,";Must(firms.Codes()=="M247,Old Host,DataPacket" && firms.Search.Text=="","typing a hosting company");
  firms.Search.Text="Nobody";Refused(()=>firms.Codes(),"a company that is not in the list");firms.Search.Text="tzu";Must(firms.Codes().EndsWith(",Tzulo"),"the start of a company's name");
  var lands=Countries(new StackPanel(),"Test","nl","exits");lands.Search.Text="UK, bel";Must(lands.Codes()=="NL,GB,BE","countries by name: "+lands.Raw);
  // A task of this window keeps its name. One started elsewhere does not get it.
  requested=1000;expecting=true;runSeen=0;lastAction="entry";testing=true;
  FollowRun(500,"dns");bool early=lastAction=="entry" && expecting;FollowRun(1200,"");FollowRun(1200,"connect");
  Must(early && lastAction=="entry" && testing,"a task of this window");
  FollowRun(5000,"");Must(lastAction=="" && !testing,"a task started elsewhere");FollowRun(5000,"dns");
  runNow=new Map{{"time",5000}};stageNow=new Map();Must(Quiet && StageText()=="Changing DNS…","a DNS change started elsewhere");
  FollowRun(6000,"connect");runNow=new Map{{"time",6000}};Must(!Quiet && StageText()=="Starting","a connection started elsewhere");
  stageNow=new Map{{"stage","connecting"},{"back",true}};Must(StageText()=="Going back to your earlier connection","going back");Forget();
  foreign=false;
  requested=runSeen=0;
  // My settings, changed and not saved yet
  int saves=0;string typed="new",stored="old";
  editor=new Editor{Auto=true,Look=()=>typed,Changed=()=>typed!=stored,Save=()=>{saves++;stored=typed;return Mine;}};
  Must(SaveNow() && !SaveNow() && saves==1,"a change is saved before the window goes");
  editor=new Editor{Auto=false,Look=()=>"",Changed=()=>true,Save=()=>{saves++;return "";}};
  Must(!SaveNow() && saves==1,"a named profile still asks first");editor=null;
 }
 void Render(){
  preview=true;new Application();Build();Checks();WindowChecks();
  state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"ok\",\"ready\":true,\"baseline\":30,\"recent\":31,\"limit\":65,\"failedProbes\":0,\"probeWindow\":5,\"samples\":12,\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1799000000000,\"renews\":1799000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true,\"tracker\":true},\"dns\":{\"provider\":\"controld\",\"name\":\"Control D\",\"id\":\"abcd1234\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}");
  notice.Text="Connected   ·   Network: Home";
  for(int i=0;i<Pages.Length+1;i++){
   if(i==Pages.Length){state.Clear();preview=false;notice.Text="Setup pending   ·   You can create profiles now.";}
   Open(i%Pages.Length);
   var root=Find<Grid>("Root");
   foreach(int w in new int[]{1070,900}){
    int h=w==1070?720:680;
    if(currentHero!=null)currentHero.Height=HeroHeight(w==1070?760:720);
    root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
    var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
    image.Render(root);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
    using(var stream=File.Create(Path.Combine("backup","preview-"+i+(w==900?"-small":"")+".png")))png.Save(stream);
   }
  }
  // Whole pages that scroll in the window.
  preview=true;state=Parse("{\"state\":\"connected\",\"killSwitch\":\"on\",\"network\":\"Cafe\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1799000000000,\"renews\":1799000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true},\"dns\":{\"provider\":\"controld\",\"name\":\"Control D\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}");
  foreach(int tall in NavOrder){
   Open(tall);
   if(tall==DnsPage)ShowEndpoints("controld",Endpoints("controld",SampleDevices));
   var whole=Find<Grid>("Root");whole.Measure(new Size(1070,1500));whole.Arrange(new Rect(0,0,1070,1500));whole.UpdateLayout();
   var full=new RenderTargetBitmap(1070,1500,96,96,PixelFormats.Pbgra32);full.Render(whole);
   var tallPng=new PngBitmapEncoder();tallPng.Frames.Add(BitmapFrame.Create(full));
   using(var stream=File.Create(Path.Combine("backup","preview-tall-"+tall+".png")))tallPng.Save(stream);
  }
  Open(DnsPage);dnsPick.Show("spread");Must(Chosen=="spread" && spreadFields.Visibility==Visibility.Visible,"choosing Spread");
  var list=dnsPick.List;list.ApplyTemplate();var popup=(System.Windows.Controls.Primitives.Popup)list.Template.FindName("PART_Popup",list);var openList=(FrameworkElement)popup.Child;popup.Child=null;
  var listBoard=new Grid{Background=B("#111112")};listBoard.Resources.MergedDictionaries.Add(window.Resources);listBoard.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,window.FontFamily);listBoard.Children.Add(openList);
  listBoard.Measure(new Size(660,400));listBoard.Arrange(new Rect(0,0,660,400));listBoard.UpdateLayout();var listPic=new RenderTargetBitmap(660,400,96,96,PixelFormats.Pbgra32);listPic.Render(listBoard);
  var listPng=new PngBitmapEncoder();listPng.Frames.Add(BitmapFrame.Create(listPic));using(var stream=File.Create(Path.Combine("backup","preview-list.png")))listPng.Save(stream);
  // Search opens a page and scrolls to the setting, so each one must be there.
  foreach(var place in Places){var x=place.Split('|');editor=null;Must(Find1(int.Parse(x[1])),"opening "+x[0]);var r=Find<Grid>("Root");r.Measure(new Size(1070,3000));r.Arrange(new Rect(0,0,1070,3000));r.UpdateLayout();Must(Titled(x[0])!=null,"search finds no "+x[0]+" on "+Pages[int.Parse(x[1])]);}
  // A wide window, a question and the tray menu.
  Open(0);var big=Find<Grid>("Root");big.Measure(new Size(1720,900));big.Arrange(new Rect(0,0,1720,900));big.UpdateLayout();
  Action<Visual,int,int,string> snap=(what,w,h,name)=>{var b=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);b.Render(what);var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(b));using(var stream=File.Create(Path.Combine("backup","preview-"+name+".png")))e.Save(stream);};
  snap(big,1720,900,"wide");
  var asks=new StackPanel{Background=B("#111112")};asks.Resources.MergedDictionaries.Add(window.Resources);Button no;
  asks.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,window.FontFamily);
  Add(asks,DialogCard("Save your changes to Travel?",false,new[]{"Save","Don't save"},i=>{},out no));
  Add(asks,DialogCard("Delete Travel? Networks, programs and schedules that use it no longer will.",true,new[]{"Delete"},i=>{},out no));
  asks.Measure(new Size(508,440));asks.Arrange(new Rect(0,0,508,440));asks.UpdateLayout();snap(asks,508,440,"dialogs");
  System.Windows.Forms.ToolStripManager.Renderer=new MenuLook();
  using(var menu=new System.Windows.Forms.ContextMenuStrip()){
   ready=true;FillTray(menu.Items);menu.PerformLayout();var size=menu.PreferredSize;menu.Size=size;
   using(var pic=new System.Drawing.Bitmap(size.Width,size.Height)){menu.DrawToBitmap(pic,new System.Drawing.Rectangle(0,0,size.Width,size.Height));pic.Save(Path.Combine("backup","preview-tray.png"));}
   ready=false;
  }
  // The guide, search and mini window, then the main pages in light and with larger text.
  Action<string,int,int,int> shoot=(name,index,w,h)=>{
   notice.Text="Connected   ·   Network: Home";Find<System.Windows.Shapes.Ellipse>("FooterDot").Fill=B(Good);
   if(index>=0)Open(index);
   bool fit=h==0;if(fit)h=2600;                              // As tall as the page needs.
   var r=Find<Grid>("Root");r.Measure(new Size(w,h));r.Arrange(new Rect(0,0,w,h));r.UpdateLayout();
   if(fit){h=Math.Max(690,(int)(h-Find<ScrollViewer>("Scroll").ViewportHeight+content.DesiredSize.Height+14));r.Measure(new Size(w,h));r.Arrange(new Rect(0,0,w,h));r.UpdateLayout();}
   snap(r,w,h,name);
  };
  state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"relayHost\":\"DataPacket\",\"exitHost\":\"31173\",\"exitOwned\":true,\"exitRam\":true,\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"ok\",\"ready\":true,\"baseline\":30,\"recent\":31,\"limit\":65,\"failedProbes\":0,\"probeWindow\":5,\"samples\":12,\"killSwitch\":\"on\",\"network\":\"Home\",\"rotateAt\":"+new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(14.5)).ToUnixTimeMilliseconds()+",\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1799000000000,\"renews\":1799000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true},\"dns\":{\"provider\":\"controld-p2\",\"name\":\"Control D Free\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}");
  for(step=0;step<Steps.Length;step++)shoot("welcome-"+(step+1),WelcomePage,1070,720);
  step=Steps.Length-1;tasks=new[]{"Connect","Set DNS","Turn on the kill switch","Check privacy"}.Select(n=>new Task1{Name=n,State="ok"}).ToList();shoot("welcome-done",WelcomePage,1070,900);tasks=null;step=0;
  Action quick=()=>{
   var board=new StackPanel{Background=B("#111112")};board.Resources.MergedDictionaries.Add(window.Resources);board.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,window.FontFamily);
   TextBox field;Add(board,SearchCard(h=>{},out field));field.Text="net";
   var m=Add(board,MiniCard(()=>{},()=>{}));m.Width=400;m.HorizontalAlignment=HorizontalAlignment.Left;
   board.Measure(new Size(608,620));board.Arrange(new Rect(0,0,608,620));board.UpdateLayout();snap(board,608,620,light?"quick-light":"quick");
  };
  Action unfoldAll=()=>{foreach(var x in Under(content).Where(e=>e.Tag is Action).ToList())((Action)x.Tag)();};
  quick();
  shoot("doc-main",0,1070,772);
  foreach(var p in NavOrder){
   if(p==1){state["exit"]="sample";Samples["ActiveProfile"]="{\"exit\":\"sample\",\"profile\":\"Travel\"}";}
   shoot("doc-"+Pages[p].ToLowerInvariant().Replace(" ","-"),p,1070,0);if(p==1){Must(InUse()=="Travel","the profile in use");state.Remove("exit");Samples.Remove("ActiveProfile");}
  }
  Open(0);removed=Favourites()[0];removedAt=0;Samples["Favourites"]=Json.Serialize(Favourites().Skip(1).ToList());UpdateFavourites();shoot("undo",-1,1070,0);Samples.Remove("Favourites");removed=null;
  Open(CheckPage);ShowAll(siteRows,new[]{Judge("ads.example.com",new SiteFacts{Other=true,OtherAsked=true})});siteName.Text="ads.example.com";shoot("doc-site",-1,1070,0);
  // Spreading: what is in use, another kind of filter, and as small as the window gets.
  Action<string> spreading=n=>{
   var before=state["dns"];state["dns"]=new Map{{"provider","spread"},{"name","Spread over 4 providers"},{"relay","spread"},{"over","DNS.SB, Cloudflare, Control D Free, AdGuard DNS"},{"encrypted",true},{"health","ok"},{"servers","127.0.0.54"}};
   Open(DnsPage);shoot(n,-1,1070,0);Under(spreadFields).OfType<RadioButton>().First(r=>(string)r.Content=="Ads and trackers").IsChecked=true;shoot(n+"-ads",-1,920,0);state["dns"]=before;
  };
  spreading("doc-spread");
  Open(4);unfoldAll();shoot("history-open",-1,1070,0);Open(AutoPage);unfoldAll();shoot("automation-open",-1,1070,0);Open(DnsPage);unfoldAll();shoot("dns-open",-1,1070,0);
  Open(5);var drop=(ContextMenu)Under(content).OfType<Button>().Select(x=>x.DataContext).First(x=>x is ContextMenu);drop.Measure(new Size(400,400));drop.Arrange(new Rect(drop.DesiredSize));drop.UpdateLayout();snap(drop,(int)drop.DesiredSize.Width+1,(int)drop.DesiredSize.Height+1,"menu");
  Open(BackupPage);Under(content).OfType<Button>().First(b=>b.Content as string=="Show diagnostics").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));shoot("diagnostics",-1,1070,0);
  activityKind=5;shoot("timeline-kind",ActivityPage,1070,0);activityKind=4;shoot("timeline-dns",ActivityPage,1070,0);activityKind=0;
  step=1;shoot("doc-welcome",WelcomePage,1070,0);step=0;
  Recolour(true);
  foreach(var p in NavOrder.Concat(new[]{WelcomePage}))shoot("light-"+p,p,1070,0);
  shoot("doc-light",0,1070,772);spreading("light-spread");
  quick();
  Recolour(false);zoom=1.5;Scale(Find<Grid>("Root"));
  foreach(var p in new[]{0,3,AutoPage})shoot("large-"+p,p,1380,1000);
  zoom=1;Scale(Find<Grid>("Root"));
  // The map near and far, and the hare at work.
  foreach(var scene in new[]{"near:gb-lon:be-bru:nl-ams:2","far:gb-lon:us-lax:jp-tyo:9","same:gb-lon:gb-lon:gb-mnc:2","city:nl-ams:nl-ams:nl-ams:2","us:us-nyc:us-nyc:us-was:2","jp:jp-tyo:jp-osa:jp-tyo:2","north:se-sto:no-osl:dk-cph:2","south:es-mad:it-mil:fr-par:2","mid:gb-lon:se-sto:ro-buh:2","au:au-syd:au-mel:nz-akl:2","pacific:jp-tyo:us-lax:au-syd:2","light:gb-lon:be-bru:nl-ams:2"}){
   var p=scene.Split(':');var all=RouteMap.Cities(MapCities);Recolour(p[0]=="light");all[p[1]]=new RouteMap.Place{Name=all[p[1]].Name,Lat=all[p[1]].Lat,Lon=all[p[1]].Lon};
   var m=new RouteMap{Width=790,Height=190,Beat=int.Parse(p[4])};all[p[1]].Name="Your country";m.Show(all[p[1]],all[p[2]],all[p[3]]);
   m.Measure(new Size(790,190));m.Arrange(new Rect(0,0,790,190));m.UpdateLayout();
   var bmp=new RenderTargetBitmap(790,190,96,96,PixelFormats.Pbgra32);bmp.Render(m);
   var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(bmp));using(var stream=File.Create(Path.Combine("backup","preview-map-"+p[0]+".png")))e.Save(stream);
  }
  // Not connected, and a wide map.
  preview=true;state=Parse("{\"state\":\"disconnected\",\"killSwitch\":\"off\",\"network\":\"Home\"}");shoot("off",0,1070,772);
  state=Parse("{\"state\":\"unknown\",\"service\":\"stopped\",\"text\":\"Its Windows service has stopped. Connect starts it.\",\"killSwitch\":\"off\",\"network\":\"Home\"}");shoot("service",0,1070,772);
  Must(toggle.IsEnabled && toggle.Content as string=="Connect" && TrayStatus()!="Waiting for status","connecting while the service is stopped");
  // Changed while connected, a named profile's options, and My settings in full.
  state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"port\":50000,\"route\":\"Match\",\"ms\":34,\"ready\":false,\"samples\":2,\"baseline\":30,\"killSwitch\":\"off\",\"dns\":{\"provider\":\"cloudflare\",\"name\":\"Cloudflare\",\"health\":\"ok\"}}");
  picked=true;shoot("apply",0,1070,900);shoot("apply-small",0,900,680);Recolour(true);shoot("apply-light",0,1070,900);ShowBeat(19);shoot("hare-light",-1,1070,900);Recolour(false);picked=false;
  state["relayHost"]=state["exitHost"]="DataPacket";state["exitOwned"]=false;state["exitRam"]=true;state["killSwitch"]="on";shoot("host",0,1070,772);shoot("host-small",0,900,680);
  state["route"]="Entry mismatch";shoot("mismatch",0,1070,772);
  Open(1);EditProfile("Travel");shoot("form",-1,1070,0);unfoldAll();shoot("form-open",-1,1070,0);shoot("form-small",-1,920,0);Recolour(true);shoot("form-light",-1,1070,0);Recolour(false);editor=null;
  Open(1);EditProfile("Travel");Under(content).OfType<TextBox>().First().Text="Trip";shoot("rename",-1,920,0);editor=null;
  state["obscura"]=new Map{{"quantum",true},{"padding",false},{"lan",true}};Open(1);NewPrivate();shoot("private",-1,1070,0);state.Remove("obscura");unfoldAll();shoot("private-small",-1,920,0);Recolour(true);shoot("private-light",-1,1070,0);Recolour(false);editor=null;
  Open(1);EditProfile(Mine);shoot("mine",-1,1070,0);editor=null;
  Must(RouteGap("International","TR","","DataPacket")=="" && RouteGap("Countries","TR,NL","NL","DataPacket").EndsWith("with these settings.") && RouteGap("Countries","TR","TR","DataPacket")=="","the routes that can run out of exits");
  Func<string[]> warned=()=>Under(content).OfType<TextBlock>().Where(t=>t.Visibility==Visibility.Visible && t.ActualHeight>0 && t.Text.Contains("which you avoid")).Select(t=>t.Text).ToArray();
  Func<CheckBox> owned1=()=>(CheckBox)Titled(OwnedTitle);
  var turkey=Fresh();turkey["where"]="Countries";turkey["countries"]="TR";
  foreach(bool pale in new[]{false,true}){
   Recolour(pale);EditProfile("",-1,turkey);shoot("gap-none",-1,1070,0);Must(warned().Length==0,"a warning without an avoided company");
   Under(content).OfType<TextBox>().First(t=>System.Windows.Automation.AutomationProperties.GetName(t)==HostTitle).Text="DataPacket,";
   shoot("gap-closed",-1,1070,0);Must(warned().Length==1,"the warning while its group is closed");
   unfoldAll();owned1().IsChecked=true;owned1().IsChecked=false;shoot(pale?"gap-host-light":"gap-host",-1,1070,0);Must(warned().Length==1,"the warning after choosing a company");
   turkey["hosts"]="DataPacket";EditProfile("",-1,turkey);shoot(pale?"gap-light":"gap",-1,1070,0);Must(warned().Length==1,"the warning when opening a profile");turkey["hosts"]="";
  }
  Recolour(false);editor=null;
  var rented=Fresh();rented["where"]="Countries";rented["countries"]="TR";EditProfile("",-1,rented);
  owned1().IsChecked=true;shoot("owned",-1,1070,0);
  Must(Under(content).OfType<TextBlock>().Count(t=>t.Visibility==Visibility.Visible && t.ActualHeight>0 && t.Text.Contains("no exits that Mullvad owns"))==1 && editor.Changed(),"the warning after allowing only owned servers");editor=null;
  // The same on Overview, and in search.
  sampleMine=Fresh();sampleMine["where"]="Countries";sampleMine["countries"]="MX,NL";sampleMine["hosts"]="DataPacket";
  Must(Traits(sampleMine,true)[0].Full=="Exits in Mexico and Netherlands","country names on Overview");
  shoot("gap-overview",0,1070,900);Must(warned().Length==1,"the warning on Overview");
  Must(Everything().First(h=>h.Title=="Connect to "+CountryName("MX")).About=="Only at companies you avoid" && Everything().First(h=>h.Title=="Connect to "+CountryName("NL")).About=="Fastest exit there","the warning in search");
  sampleMine=null;
  sampleNamed=Parse("{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"separate\":true,\"owned\":true,\"strict\":true,\"hosts\":\"DataPacket\",\"privacy\":true,\"test\":true}");Samples["LastProfile"]="Travel";
  shoot("named",0,1070,900);Under(content).OfType<Button>().First(b=>b.Content as string=="+2 more").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));shoot("named-open",-1,1070,900);
  sampleNamed=null;Samples.Remove("LastProfile");
  // A job under way: testing exits, a new entry server, and the smallest window.
  foreach(var job in new[]{"test:{\"stage\":\"test\",\"round\":2,\"of\":3,\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\"}","entry:{\"stage\":\"connecting\",\"entry\":true,\"city\":\"Amsterdam\"}","entry-small:{\"stage\":\"connecting\",\"entry\":true,\"city\":\"Amsterdam\"}","back:{\"stage\":\"connecting\",\"back\":true}"}){
   int cut=job.IndexOf(':');string name=job.Substring(0,cut);
   state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"ready\":true,\"killSwitch\":\"on\"}");
   busy=true;testing=name=="test";lastAction=testing?"connect":"entry";stageNow=Parse(job.Substring(cut+1));runNow=new Map();
   if(name=="entry-small"){shoot("job-"+name,0,900,680);}else shoot("job-"+name,0,1070,772);
  }
  busy=testing=false;lastAction="";Forget();
  // The two warnings, tall enough to show the limit card.
  foreach(var reason in new[]{"loss","latency"}){
   state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":36,\"health\":\"slow\",\"reason\":\""+reason+"\",\"ready\":true,\"baseline\":30,\"recent\":"+(reason=="loss"?"36":"82")+",\"limit\":65,\"failedProbes\":"+(reason=="loss"?"3":"0")+",\"probeWindow\":5,\"samples\":12}");
   if(reason!="loss")state["port"]=53;else{state["killSwitch"]="blocking";state["offer"]=new Map{{"id","1"},{"app","game.exe"},{"profile","Gaming"},{"opened",true}};}
   Open(0);if(reason=="loss"){ShowBeat(19);}
   var page=Find<Grid>("Root");page.Measure(new Size(1070,1120));page.Arrange(new Rect(0,0,1070,1120));page.UpdateLayout();
   var shot=new RenderTargetBitmap(1070,1120,96,96,PixelFormats.Pbgra32);shot.Render(page);
   var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(shot));
   using(var stream=File.Create(Path.Combine("backup","preview-"+reason+".png")))file.Save(stream);
  }
 }
#endif
}
