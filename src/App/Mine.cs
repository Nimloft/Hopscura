using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// "My settings": the route used when no profile is chosen. It saves as it is changed, like a Stream Deck key. It is kept
// as a profile with a reserved name, so the helper and the keys can use it like any other. Until something is changed
// there is none, and Hopscura connects to the fastest exit outside the home country.
partial class Desktop {
 const string Mine="My-settings",MineTitle="My settings";
 static readonly string[] RouteNames={"Both hops outside my country","Avoid countries on both hops","Exit outside my country","Exit in my country","Choose exit countries"};
 const string SplitTitle="Different countries for each hop";
 static bool IsMine(string name){return name.Equals(Mine,StringComparison.OrdinalIgnoreCase);}
#if PREVIEW
 static string Own(){return sampleMine==null?"":Mine;}
#else
 static string Own(){return Registry.GetValue(@"HKEY_CURRENT_USER\"+Profiles,Mine,null) is string?Mine:"";}
#endif
 // Everything a connection can be made with. Names() has only the ones the person named.
 static string[] All(){return Own()==""?Names():Names().Concat(new[]{Mine}).ToArray();}
 static string Shown(string name){return name=="" || IsMine(name)?MineTitle:name;}
 static Map Fresh(){return new Map{{"where","International"},{"countries",""},{"exclude",""},{"relay",new Map{{"only",""},{"exclude",""}}},{"privacy",true},{"test",false},{"strict",false},{"separate",false}};}
 static Map MineNow(){return Own()==""?Fresh():Profile(Mine);}
 static void SaveMine(Map data){
  bool chosen=LastProfile()=="" || IsMine(LastProfile());
  Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,Mine,Json.Serialize(data));
  if(chosen){Remember(Mine);picked=true;}
 }
 // "Both hops outside my country" cannot use an entry server at home. The helper finds the country in the same way.
 static void CheckHome(string id,string country,string where,string home){
  if(id!="" && country!="" && where==Modes[0] && country==home)throw new Exception("Entry server "+id+" is in "+CountryName(home)+", "+(Os.Win?"your country in Windows":"your country")+". Choose another entry server or another route.");
 }
 static string Home(){
  string geo=(Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\International\Geo","Name",null) as string??"").ToUpperInvariant();
  return AllCountries.ContainsKey(geo)?geo:System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName.ToUpperInvariant();
 }
 // Names of countries and cities from their codes. The rest is counted when there are more than three.
 static string Lands(string codes,string word="and"){
  var all=codes.Split(',').Where(c=>c!="").Select(PlaceName).ToArray();
  return all.Length>3?string.Join(", ",all.Take(3))+" "+word+" "+(all.Length-3)+" more":all.Length<2?string.Join("",all):string.Join(", ",all.Take(all.Length-1))+" "+word+" "+all.Last();
 }
 static int RouteOf(Map p){return Math.Max(0,Array.IndexOf(Modes,S(p,"where")));}
 // The route in one line, with its countries where it is about those.
 static string RouteLine(Map p){
  string where=S(p,"where");
  return where=="Countries" && ExitsOf(p)!=""?"Exits in "+Lands(ExitsOf(p)):where=="Exclude" && S(p,"exclude")!=""?"Avoids "+Lands(S(p,"exclude"))+" on both hops":RouteNames[RouteOf(p)];
 }
 // What else is set, without what RouteLine says.
 static List<Trait> Traits(Map p){
  var r=Val(p,"relay") as Map;var all=new List<Trait>();int route=RouteOf(p);
  Action<string,string> add=(s,full)=>all.Add(new Trait{Short=s,Full=full});
  Action<string,string> lands=(verb,codes)=>{if(codes!="")add(verb+(codes.Contains(",")?" "+codes.Split(',').Length+" countries":" "+Lands(codes)),verb+" "+Lands(codes));};
  if(route!=4)lands("Exits in",S(p,"countries"));
  if(route!=1)lands("Avoids",S(p,"exclude"));
  if(route>1){lands("Enters in",S(r,"only"));lands("Never enters in",S(r,"exclude"));}
  if(S(r,"id")!="")add("Enters at "+S(r,"id"),"Enters at "+S(r,"id"));
  all.AddRange(Options(p));
  var dns=Val(p,"dns") as Map;if(dns!=null)add("DNS: "+DnsOf(p),"DNS: "+NameOf(S(dns,"provider")));
  return all;
 }
 static string DnsOf(Map p){var dns=Val(p,"dns") as Map;return dns==null?"":NameOf(S(dns,"provider")).Split(':','(')[0].Trim();}
 static List<Trait> Options(Map p){
  var all=new List<Trait>();Action<string,string> add=(s,full)=>all.Add(new Trait{Short=s,Full=full});
  if(Yes(p,"separate"))add("Different countries",SplitTitle);
  if(Yes(p,"owned"))add("Mullvad-owned",OwnedTitle);
  var hosts=HostList(S(p,"hosts"));if(hosts.Length>0)add(hosts.Length==1?"Not "+hosts[0]:"Avoids "+hosts.Length+" companies","No exits at "+Listed(hosts));
  if(Yes(p,"strict"))add("Strict mode","Strict mode: disconnects if a hop ends up in the wrong country");
  if(Yes(p,"test"))add("Tests exits first","Tests the best five exits before connecting");
  return all;
 }
 // A profile in full, for its card: what each line is about, what it says, and whether someone chose that.
 static List<(string About,string Says,bool Set)> Sheet(string name,Map p){
  Func<string,string> lands=codes=>Listed(codes.Split(',').Where(c=>c!="").Select(PlaceName));Func<string,string> low=s=>char.ToLowerInvariant(s[0])+s.Substring(1);
  var r=Val(p,"relay") as Map;int at=RouteOf(p);string to=ExitsOf(p),never=S(p,"exclude"),only=S(r,"only"),not=S(r,"exclude");
  string route=at==4 && to!=""?"Exits in "+lands(to):at==1 && never!=""?"Avoids "+lands(never)+" on both hops":RouteNames[at];
  if(at!=4 && to!="")route+=". Exits in "+lands(to);if(at!=1 && never!="")route+=". Avoids "+lands(never);
  var entry=new List<string>();if(S(r,"id")!="")entry.Add(S(r,"id"));if(at>1 && only!="")entry.Add((entry.Count>0?"only in ":"In ")+lands(only));if(at>1 && not!="")entry.Add((entry.Count>0?"never in ":"Never in ")+lands(not));
  var extras=Options(p).Select((x,i)=>i==0 || x.Short.StartsWith("Mullvad")?x.Short:low(x.Short)).ToList();
  var when=new List<string>();Func<Map,bool> mine=x=>S(x,"profile")!="" && Same(S(x,"profile"),name);
  when.AddRange(Rows(Value("Networks")).Where(mine).Select(x=>"on "+S(x,"network")));when.AddRange(AppRules(Value("AppProfiles")).Where(x=>mine(x) && Yes(x,"on")).Select(x=>"with "+S(x,"app")));
  when.AddRange(SchedulesIn(Value("Schedules")).Where(x=>mine(x) && Yes(x,"on") && S(x,"kind")=="connect").Select(x=>"at "+S(x,"time")+", "+low(DaysText(S(x,"days")))));
  string used=string.Join("; ",when);if(used!="")used=char.ToUpperInvariant(used[0])+used.Substring(1);
  return new List<(string,string,bool)>{("Route",route,true),("Entry",entry.Count==0?"Fastest":string.Join(", ",entry),entry.Count>0),("DNS",DnsOf(p)==""?"Not changed":DnsOf(p),DnsOf(p)!=""),
   ("Options",extras.Count==0?"Standard":string.Join(", ",extras),extras.Count>0),("Used",used!=""?used:IsMine(name)?"When no profile is chosen":"When you choose it",used!="")};
 }
 // Where to is beside the button already. This is what else to expect of Connect.
 static string NextText(Map p){return Yes(p,"test")?"Tests the best five exits first, which takes a few minutes.":"";}


 // The profile stays as it is.
 void UseAsMine(string name){
  var made=Profile(name);string now=Json.Serialize(MineNow());
  if(Own()!="" && now!=Json.Serialize(Fresh()) && now!=Json.Serialize(made) && !Ask("Replace My settings with "+name+"? The options you have in My settings now are lost.","Replace"))return;
  SaveMine(made);Remember(Mine);picked=true;Edited(Mine);Note("My settings now has the options of "+name+".");
 }

 // ---- My settings in the editor saves by itself, once a change has stood for a moment
 void AutoSave(){
  if(editor==null || !editor.Auto || !editor.Changed())return;
  string now=editor.Look();
  if(now!=editor.Seen){editor.Seen=now;editor.Tried=false;return;}
  if(editor.Tried)return;
  editor.Tried=true;
  try{editor.Save();Note("Saved. Used the next time you connect.");}catch(Exception e){Note(e.Message+" Not saved yet.",true);}
 }
 // Saves a change at once, for when it cannot wait. True when there was one.
 bool SaveNow(){
  if(editor==null || !editor.Auto || !editor.Changed())return false;
  editor.Seen=editor.Look();editor.Tried=true;
  try{editor.Save();}catch(Exception e){throw new Exception("Your last change to My settings is not saved. "+e.Message);}
  return true;
 }
 // The window is going away, and a change is only saved by itself while it is on screen.
 void Leaving(){
  if(exiting)return;
  try{SaveNow();}catch(Exception e){Note(e.Message,true);balloonAnswers=false;tray.ShowBalloonTip(5000,"Hopscura",e.Message,System.Windows.Forms.ToolTipIcon.Warning);}
 }
}
