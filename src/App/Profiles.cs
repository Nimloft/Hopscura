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

// Profiles and the networks that use them.
partial class Desktop {
 // The open profile page: whether it differs from what is stored, and how to store it.
 sealed class Editor {public bool Auto,Tried;public string Seen;public Func<string> Look;public string Name;public Func<bool> Changed;public Func<string> Save;}
 bool MayLeave(){
  if(editor==null || !editor.Changed())return true;
  if(editor.Auto){
   string why;try{editor.Save();return true;}catch(Exception e){why=e.Message;}
   return Choose("Leave without saving your last change? "+why,false,"Leave")==0;
  }
  int answer=Choose("Save your changes to "+(editor.Name==""?"the new profile":editor.Name)+"?",false,"Save","Don't save");
  return answer==1 || (answer==0 && editor.Save()!=null);
 }
 // Every profile with what it does. The form opens for one of them, or a new one.
 void ProfileList(){
  content.Children.Clear();Find<ScrollViewer>("Scroll").ScrollToTop();var actions=Find<StackPanel>("PageActions");actions.Children.Clear();useTags.Clear();useButtons.Clear();
  var add=MenuButton(actions,"New profile","New profile",new[]{"Empty profile","Private profile"},i=>{if(i==0)EditProfile("");else NewPrivate();});add.Margin=new Thickness(0);OnCard(add,true);
  foreach(var t in ((StackPanel)add.Content).Children.OfType<TextBlock>())t.Foreground=add.Foreground;((MenuItem)((ContextMenu)add.DataContext).Items[1]).ToolTip="Filled in for the most privacy. You can change it before you save.";
  useCards.Clear();reachMaps.Clear();
  var cards=Pair(content,12,12);cards.LayoutUpdated+=(o,e)=>FillReach();
  foreach(var item in new[]{Mine}.Concat(Names())){
   string name=item;bool mine=IsMine(name);var p=mine?MineNow():Profile(name);
   var card=new DockPanel();useCards[name]=Add(cards,new Border{Background=B("#141211"),CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1),Padding=new Thickness(21,15,21,17),ClipToBounds=true,Child=card});
   ReachCard(card,p);
   var foot=Line(card);foot.Margin=new Thickness(0,14,0,0);DockPanel.SetDock(foot,Dock.Bottom);
   useButtons[name]=HopButton(Btn(foot,"Connect",()=>{string n=mine?Own():name;Remember(n);Connect(n,false,false);}),"");
   HopButton(Btn(foot,"Edit",()=>EditProfile(name)),"Edit "+Shown(name));
   var words=Add(card,new StackPanel{VerticalAlignment=VerticalAlignment.Top});
   var top=Add(words,new DockPanel{MinHeight=25,Margin=new Thickness(0,0,0,6)});useTags[name]=InUseTag(top,"You are connected with this profile.");DockPanel.SetDock(useTags[name],Dock.Right);
   Small(Text(top,Shown(name),18,White,true));
   foreach(var fact in Sheet(name,p)){
    var line=Add(words,new DockPanel{Margin=new Thickness(0,6,0,0)});var about=Text(line,fact.About,13,Muted);about.Width=74;about.Margin=new Thickness(0,1,0,0);about.VerticalAlignment=VerticalAlignment.Top;DockPanel.SetDock(about,Dock.Left);
    Text(line,fact.Says,14,fact.Set?"#DDD7CD":Muted);
   }
  }
  NeverCard();
  if(Names().Length==0)Hint(content,"No profiles of your own yet. A profile keeps a route and its options under a name, for a network, a program or a schedule.");
  ShowInUse();
 }
 // Which profile the connection was made with. None for a favourite, or an exit chosen in another app.
 readonly Dictionary<string,Border> useTags=new Dictionary<string,Border>();readonly Dictionary<string,Button> useButtons=new Dictionary<string,Button>();readonly Dictionary<string,Border> useCards=new Dictionary<string,Border>();
 string InUse(){
  var made=Parse(Value("ActiveProfile"));string exit=S(state,"exit");
  return S(state,"state")=="connected" && exit!="" && S(made,"exit")==exit?Called(S(made,"profile")):"";
 }
 void ShowInUse(){string now=InUse();foreach(var t in useTags){bool here=now!="" && Same(t.Key,now);t.Value.Visibility=here?Visibility.Visible:Visibility.Collapsed;useCards[t.Key].Background=B(here?"#2C1A12":"#141211");useCards[t.Key].BorderBrush=B(here?"#8A4023":"#2A2826");var go=useButtons[t.Key];string does=here?"Reconnect":"Connect";go.Content=does;Named(go,does+" with "+Shown(t.Key));}}
 const string NameRule="Letters, digits, hyphens, underscores and single spaces, up to 32.";
 // "route" opens it on a route that still needs a country. "seed" fills in a new profile. "max" is for the one in Private.cs.
 void EditProfile(string name,int route=-1,Map seed=null,bool max=false){
  extraRows=null;bool inside=content.IsKeyboardFocusWithin;
  content.Children.Clear();Find<ScrollViewer>("Scroll").ScrollToTop();Find<StackPanel>("PageActions").Children.Clear();
  bool mine=IsMine(name);var p=mine?MineNow():seed??Profile(name);var r=Val(p,"relay") as Map;
  var back=Bare(Btn(Line(content),"",()=>Open(1)),"All profiles");((FrameworkElement)back.Parent).Margin=new Thickness(-9,-4,0,8);
  var backWords=new StackPanel{Orientation=Orientation.Horizontal};Icon(backWords,"\U000F0048",White,12).Margin=new Thickness(0,1,8,0);var allOf=Text(backWords,"All profiles",13,White,true);allOf.VerticalAlignment=VerticalAlignment.Center;back.Content=backWords;
  if(max){
   var about=Box(content);Text(about,PrivateTitle,17,White,true);
   Hint(about,"Two servers in two countries, hosted by two companies, with an exit that Mullvad owns. The countries it starts with are outside the Fourteen Eyes intelligence alliance, and yours is left out. Which ones to trust is your choice, so change them if you like.");
   Hint(about,"Few servers fit, so it can be slower. If none is available, Hopscura does not connect.");
  }
  var box=Box(content);
  var pair=Columns(box,2);var a=Add(pair,new StackPanel());var b=Add(pair,new StackPanel());
  var title=Input(a,"Profile name",max?PrivateName:name);
  var renames=Text(a,"",13,Muted);renames.Margin=new Thickness(0,6,0,0);renames.Visibility=Visibility.Collapsed;
  Action naming=()=>{
   string to=title.Text.Trim();bool bad=to!="" && !Regex.IsMatch(to,NamePattern);
   renames.Text=bad?NameRule:name!="" && to!="" && to!=name?"Renames "+name+" everywhere it is used.":name==""?NameRule:"";
   renames.Foreground=B(bad?Amber:Muted);renames.Visibility=renames.Text==""?Visibility.Collapsed:Visibility.Visible;
  };title.TextChanged+=(o,e)=>naming();naming();
  if(mine){a.Children.Clear();Text(a,MineTitle,17,White,true).Margin=new Thickness(0,9,0,0);Hint(a,"Used when no profile is chosen. Saves as you change it.");}
  else if(name=="")title.Loaded+=(o,e)=>title.Focus();
  Label(b,"Route");
  var mode=Choice(b,RouteNames,route>=0?route:RouteOf(p));Named(mode,"Route");
  var shared=Add(box,new StackPanel());
  var avoid=Countries(shared,"Never use on either hop",S(p,"exclude"),"exits","relays");
  var guidance=Text(shared,"",13,Muted);guidance.Margin=new Thickness(0,6,0,5);
  var individual=Add(box,new StackPanel());
  var countries=Countries(individual,"Exit in one of these countries",S(p,"countries"),"exits");
  var cityPick=CityField(individual,S(p,"cities"));
  var countryGap=Warning(individual);
  var excluded=Countries(individual,"Never exit in",S(p,"exclude"),"exits");
  var split=Check(box,SplitTitle,Yes(p,"separate"));split.Margin=new Thickness(0,14,0,2);

  // The rest is closed, and says what is set.
  Fold entries=null,exits=null,lookups=null,advanced=null;
  EntryPick entry=null;PickField only=null,deny=null,hosts=null;CheckBox owned=null,strict=null,privacy=null,test=null;DnsField dnsField=null;
  Func<string> first=()=>entry.Id();
  // Two beside each other. One that is open has the full width.
  var groups=Pair(content);groups.Whole=c=>new[]{entries,exits,lookups,advanced}.Any(f=>f!=null && f.Card==c && f.Shown);
  entries=Group(groups,"Entry server",()=>{
   if(entry==null)return "";
   var parts=new List<string>{first()==""?"Fastest":first()};
   if(mode.SelectedIndex>1){if(only.Chosen.Count>0)parts.Add("only in "+Lands(string.Join(",",only.Chosen)));if(deny.Chosen.Count>0)parts.Add("never in "+Lands(string.Join(",",deny.Chosen)));}
   return string.Join(", ",parts);});
  entry=EntryField(entries.Body,S(r,"id"),false,"Connecting with a profile replaces the entry server rules under "+PathOf(5)+".");
  var cols=Columns(entries.Body,2);
  only=Countries(Add(cols,new StackPanel()),"Entry server only in (optional)",S(r,"only"),"relays");
  deny=Countries(Add(cols,new StackPanel()),"Entry server never in (optional)",S(r,"exclude"),"relays");

  exits=Group(groups,"Exit servers",()=>{
   if(hosts==null)return "";
   var parts=new List<string>();if(owned.IsChecked==true)parts.Add("Mullvad-owned");
   if(hosts.Chosen.Count>0)parts.Add((parts.Count==0?"Not ":"not ")+(hosts.Chosen.Count>3?"at "+hosts.Chosen.Count+" companies":Listed(hosts.Chosen).Replace(" and "," or ")));
   return parts.Count==0?"Any":string.Join(", ",parts);});
  owned=Explain(Check(exits.Body,OwnedTitle,Yes(p,"owned")),exits.Body,OwnedAbout);
  hosts=HostField(exits.Body,S(p,"hosts"));var hostGap=Warning(exits.Body);

  lookups=Group(groups,"DNS",()=>dnsField==null?"":dnsField.Pick.Id==""?"Not changed":NameOf(dnsField.Pick.Id));
  dnsField=DnsPicker(lookups.Body,Val(p,"dns") as Map);

  advanced=Group(groups,"Advanced",()=>{
   if(test==null)return "";
   var parts=new List<string>();if(strict.IsChecked==true)parts.Add("Strict mode");if(privacy.IsChecked==true)parts.Add((parts.Count==0?"N":"n")+"o pings");if(test.IsChecked==true)parts.Add((parts.Count==0?"T":"t")+"ests exits first");
   return parts.Count==0?"Standard":string.Join(", ",parts);});
  strict=Check(advanced.Body,"Strict mode: disconnect if a hop ends up in the wrong country",Yes(p,"strict"));
  Hint(advanced.Body,"After disconnecting, your traffic can leave outside the VPN. It works "+("while this app is running, also in the tray")+".");
  privacy=Check(advanced.Body,"Don't ping servers to choose an exit",(name=="" && seed==null) || Yes(p,"privacy"));
  Hint(advanced.Body,"Pings go out from your own connection. Without them, earlier results and distance decide.");
  test=Check(advanced.Body,"Test the best five exits before connecting (takes a few minutes)",Yes(p,"test"));
  foreach(var f in new[]{entries,exits,lookups,advanced})f.Update();
  if(max)ExtraCard();
  if(inside)IntoPage();

  Action adjust=()=>{
   bool both=mode.SelectedIndex<2;
   shared.Visibility=both?Visibility.Visible:Visibility.Collapsed;
   individual.Visibility=cols.Visibility=both?Visibility.Collapsed:Visibility.Visible;
   countries.Root.Visibility=cityPick.Root.Visibility=mode.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;
   guidance.Text=mode.SelectedIndex==0?(Os.Win?"The country set in Windows":"Your own country")+" is avoided automatically. Adding more is optional.":"Choose at least one country to avoid.";
   entries.Update();
  };
  // Shown beside what was changed last, because the two are far apart in a small window. In a closed group nobody would see it.
  Action<bool> gap=byHost=>{
   string words=RouteGap(Modes[mode.SelectedIndex],string.Join(",",countries.Chosen.Concat(cityPick.Chosen)),string.Join(",",excluded.Chosen),string.Join(",",hosts.Chosen),owned.IsChecked==true);
   byHost=byHost && exits.Shown;Warn(countryGap,byHost?"":words);Warn(hostGap,byHost?words:"");
  };
  countries.Changed=cityPick.Changed=excluded.Changed=()=>gap(false);hosts.Changed=()=>gap(true);
  exits.Changed=()=>{if(!exits.Shown)gap(false);};
  RoutedEventHandler ticked=(o,e)=>gap(true);owned.Checked+=ticked;owned.Unchecked+=ticked;
  mode.SelectionChanged+=(o,e)=>{adjust();gap(false);};adjust();gap(false);

  var actions=Find<StackPanel>("PageActions");
  string stored="";Func<string> fields=null;
  // Opens the group with the mistake in it.
  Action<Fold,Action> within=(f,check)=>{try{check();}catch{f.Show(true);throw;}};
  Func<string> save=()=>{
   string n=mine?Mine:title.Text.Trim();
   if(!Regex.IsMatch(n,NamePattern))throw new Exception("Use 1–32 letters, digits, hyphens, underscores or single spaces for the profile name.");
   if(Hopscura.Values.Reserved(n))throw new Exception("Windows keeps the name "+n+" for itself. Choose another.");
   if(!mine && (IsMine(n) || Same(n,MineTitle)))throw new Exception("That name is taken by My settings. Choose another.");
   int i=mode.SelectedIndex;
   var include=i==4?countries.Codes():"";var towns=i==4?cityPick.Codes():"";
   var skip=i<2?avoid.Codes():excluded.Codes();
   if((i==4 && include+towns=="") || (i==1 && skip==""))throw new Exception(i==4?"Choose at least one country or city.":"Choose at least one country.");
   string allow="",block=skip,companies="";Map profileDns=null;
   within(entries,()=>{
    if(i>1){allow=only.Codes();block=deny.Codes();}
    if(first()!="" && !EntryAllowed(entry.Country(),allow,block))throw new Exception("Entry server "+first()+" is in a country this profile does not allow.");
    CheckHome(first(),entry.Country(),Modes[i],Home());
    if(allow.Split(',').Intersect(block.Split(',')).Any(x=>x!=""))throw new Exception("The entry server cannot be both only in and never in the same country.");
   });
   within(exits,()=>companies=hosts.Codes());
   within(lookups,()=>profileDns=dnsField.Read());
   if(!mine && !n.Equals(name,StringComparison.OrdinalIgnoreCase) && Names().Contains(n,StringComparer.OrdinalIgnoreCase) && !Ask("Replace profile "+n+"?"+(name==""?"":" "+name+" takes its name and its place, and what "+n+" does now is lost."),"Replace"))return null;
   var data=new Map{{"where",Modes[i]},{"countries",include},{"exclude",skip},{"relay",new Map{{"only",allow},{"exclude",block}}},
    {"privacy",privacy.IsChecked==true},{"test",test.IsChecked==true},{"strict",strict.IsChecked==true},{"separate",split.IsChecked==true}};
   if(first()!="")((Map)data["relay"])["id"]=first();
   if(towns!="")data["cities"]=towns;
   if(companies!="")data["hosts"]=companies;
   if(owned.IsChecked==true)data["owned"]=true;
   if(profileDns!=null)data["dns"]=profileDns;
   if(mine){SaveMine(data);Edited(Mine);stored=fields();return Mine;}
   bool rename=name!="" && n!=name;
   if(rename)Rename(name,n,Json.Serialize(data));else{Put(n,Json.Serialize(data));KeepRenames(n,"");}
   Edited(n);
   editor=null;ProfileList();Note(rename?"Renamed "+name+" to "+n:"Saved "+n);return n;
  };
  fields=()=>string.Join("\n",new object[]{title.Text.Trim(),mode.SelectedIndex,avoid.Raw,countries.Raw,cityPick.Raw,excluded.Raw,only.Raw,deny.Raw,first(),split.IsChecked,strict.IsChecked,privacy.IsChecked,test.IsChecked,hosts.Raw,owned.IsChecked,dnsField.Raw});
  stored=fields();
  editor=new Editor{Auto=mine,Look=fields,Name=name,Changed=()=>fields()!=stored,Save=save};
  if(mine){
   Btn(actions,"Save as profile",()=>{if(MayLeave())EditProfile("",-1,MineNow());});
   Btn(actions,"Connect",()=>{save();Remember(Mine);Connect(Mine,false,false);},true).Margin=new Thickness(0);
   return;
  }
  Btn(actions,"Save profile",()=>save(),true);
  Btn(actions,"Save & connect",()=>{var n=save();if(n!=null){Remember(n);Connect(n,false,false);}});
  if(name!=""){var take=Soft(Btn(Line(content),"Use as My settings",()=>UseAsMine(name)),"Use "+name+" as My settings");take.Margin=new Thickness(0,0,0,8);take.ToolTip="Copies the saved options of this profile to My settings. The profile stays as it is.";}
  Button drop=null;if(name!="")drop=Bare(Btn(Line(content),"Delete profile",()=>{
   if(!Ask("Delete "+name+"? Networks, programs and schedules that use it no longer will.","Delete",true))return;
   foreach(var rules in new[]{"Networks","AppProfiles","Schedules"})if(Value(rules)!="")Save(rules,Without(Value(rules),name));
   using(var key=Registry.CurrentUser.OpenSubKey(Profiles,true)){key.DeleteValue(name);}
   KeepRenames(name,name);
   if(Value("LastProfile").Trim('"')==name)Remember(Own());
   editor=null;ProfileList();Note("Deleted "+name);
  }),"Delete "+name);
  if(drop!=null){drop.Foreground=B(Amber);drop.Margin=new Thickness(-9,0,0,14);}
  ((Button)actions.Children[actions.Children.Count-1]).Margin=new Thickness(0);
 }
 // ---- Another name for a profile
 // Stream Deck keys, scripts and a task that is running may still have the old name. The helper and the plugin look it up here.
 static List<Map> Renames(){return Rows(Value("Renamed")).Where(x=>x!=null && Regex.IsMatch(S(x,"from"),NamePattern) && Regex.IsMatch(S(x,"to"),NamePattern)).ToList();}
 static bool Same(string a,string b){return a.Equals(b,StringComparison.OrdinalIgnoreCase);}
 // A name that is taken again is no old name, and one that led to a deleted profile leads nowhere.
 static void KeepRenames(string taken,string gone){
  var all=Renames();var left=all.Where(x=>!Same(S(x,"from"),taken) && !Same(S(x,"to"),gone)).ToList();
  if(left.Count<all.Count)Save("Renamed",left);
 }
 // Windows keeps the capitals a value was first saved with. A name typed differently replaces them.
 static void Put(string name,string data){
  using(var key=Registry.CurrentUser.CreateSubKey(Profiles)){
   var old=key.GetValueNames().FirstOrDefault(n=>Same(n,name));
   if(old!=null && old!=name)key.DeleteValue(old,false);
   key.SetValue(name,data);
  }
 }
 // What a profile is called now.
 static string Called(string name){
  var known=Names().FirstOrDefault(n=>Same(n,name));if(known!=null)return known;
  var now=Renames().FirstOrDefault(x=>Same(S(x,"from"),name));return now==null?name:S(now,"to");
 }
 // The old name must be gone before a rule changes. Otherwise the monitor sees another profile for this network, and reconnects.
 static void Rename(string from,string to,string data){
  Put(to,data);
  if(!Same(from,to)){
   var old=Renames().Where(x=>!Same(S(x,"from"),to) && !Same(S(x,"from"),from)).ToList();
   foreach(var x in old)if(Same(S(x,"to"),from))x["to"]=to;
   old.Add(new Map{{"from",from},{"to",to}});Save("Renamed",old.Skip(Math.Max(0,old.Count-50)).ToList());
   using(var key=Registry.CurrentUser.OpenSubKey(Profiles,true))key.DeleteValue(from,false);
  }
  foreach(var rules in new[]{"Networks","AppProfiles","Schedules"}){
   var all=Rows(Value(rules));var uses=all.Where(x=>Same(S(x,"profile"),from)).ToList();
   foreach(var x in uses)x["profile"]=to;
   if(uses.Count>0)Save(rules,all);
  }
  if(Same(Value("LastProfile").Trim('"'),from))Remember(to);
  var made=Parse(Value("ActiveProfile"));if(Same(S(made,"profile"),from)){made["profile"]=to;Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,"ActiveProfile",Json.Serialize(made));}
 }
 // Rules for networks, programs and times, without those that use a profile.
 static List<Map> Without(string rules,string profile){return Rows(rules).Where(x=>!S(x,"profile").Equals(profile,StringComparison.OrdinalIgnoreCase)).ToList();}
 void Networks(){
  var box=Box(content);
  Text(box,(Os.Win?"Current Windows network":"Current network"),14,Muted,true);
  var here=Add(box,new WrapPanel());networkLabel=Text(here,S(state,"network")==""?"Waiting for a network…":S(state,"network"),23,White,true);networkLabel.Margin=new Thickness(0,0,14,0);
  trustedLabel=Text(here,"Trusted",15,Good,true);trustedLabel.VerticalAlignment=VerticalAlignment.Center;
  Hint(box,"Link a profile to this network and it applies each time this PC joins. Trust a network where you do not need the VPN.");
  Gap(box);
  var row=Add(box,new DockPanel());
  var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  var select=linkPick=Named(Choice(row,Names(),-1),"Profile for this network");select.PlaceholderText="Choose a profile";linkFor=null;select.SelectionChanged+=(o,e)=>UpdateGuard();
  linkHere=Btn(right,"Link profile",()=>{
   var network=S(state,"network");if(network=="" || select.SelectedIndex<0)throw new Exception("Wait for a network and choose a saved profile.");
   var n=select.SelectedItem.ToString();
   if(!Ask("Link "+n+" to "+network+"? It applies now, and each time this PC joins that network. This can reconnect the VPN.","Link profile"))return;
   var list=Rows(Value("Networks"));list.RemoveAll(x=>S(x,"network")==network);
   list.Add(new Map{{"network",network},{"profile",n}});Save("Networks",list);Open(2);
  });linkHere.Margin=new Thickness(0);
  if(select.Items.Count==0){select.Items.Add("No profiles saved");select.SelectedIndex=0;select.IsEnabled=false;Btn(Line(box),"Create profile",()=>{if(Open(1))EditProfile("");}).Margin=new Thickness(0,12,0,0);}
  trust=Btn(Line(box),"Trust this network",()=>Trust(S(state,"network"),true));trust.Margin=new Thickness(0,12,0,0);
  NetworkCard();GuardCard();UpdateGuard();
 }
}
