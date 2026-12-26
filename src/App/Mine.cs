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
 // True when the route cannot be used until a country is chosen.
 static bool NeedsCountries(Map p,int route){return (Modes[route]=="Countries" && S(p,"countries")=="") || (Modes[route]=="Exclude" && S(p,"exclude")=="");}
 static Map WithRoute(Map p,int route){
  var made=Parse(Json.Serialize(p));var r=Val(made,"relay") as Map;
  bool both=route<2,wasBoth=Array.IndexOf(Modes,S(p,"where"))<2;
  // With a rule for both hops, the first hop avoids the same countries. That ends with the rule.
  if(both){r["only"]="";r["exclude"]=S(made,"exclude");}else if(wasBoth)r["exclude"]="";
  if(Modes[route]!="Countries")made["countries"]="";
  made["where"]=Modes[route];return made;
 }
 static Map WithEntry(Map p,string id){
  var made=Parse(Json.Serialize(p));var r=Val(made,"relay") as Map;
  if(id=="")r.Remove("id");else r["id"]=id;
  return made;
 }
 static void CheckEntry(string id,string country,Map p){
  var r=Val(p,"relay") as Map;
  if(id!="" && !EntryAllowed(country,S(r,"only"),S(r,"exclude")))throw new Exception("Entry server "+id+" is in a country these settings do not allow.");
  CheckHome(id,country,S(p,"where"),Home());
 }
 // "Both hops outside my country" cannot use an entry server at home. The helper finds the country in the same way.
 static void CheckHome(string id,string country,string where,string home){
  if(id!="" && country!="" && where==Modes[0] && country==home)throw new Exception("Entry server "+id+" is in "+CountryName(home)+", "+(Os.Win?"your country in Windows":"your country")+". Choose another entry server or another route.");
 }
 static string Home(){
  string geo=(Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\International\Geo","Name",null) as string??"").ToUpperInvariant();
  return AllCountries.ContainsKey(geo)?geo:System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName.ToUpperInvariant();
 }
 // Country names from codes. The rest is counted when there are more than three.
 static string Lands(string codes,string word="and"){
  var all=codes.Split(',').Where(c=>c!="").Select(c=>CountryName(c.ToUpperInvariant())).ToArray();
  return all.Length>3?string.Join(", ",all.Take(3))+" "+word+" "+(all.Length-3)+" more":all.Length<2?string.Join("",all):string.Join(", ",all.Take(all.Length-1))+" "+word+" "+all.Last();
 }
 static int RouteOf(Map p){return Math.Max(0,Array.IndexOf(Modes,S(p,"where")));}
 // The route in one line, with its countries where it is about those.
 static string RouteLine(Map p){
  string where=S(p,"where");
  return where=="Countries" && S(p,"countries")!=""?"Exits in "+Lands(S(p,"countries")):where=="Exclude" && S(p,"exclude")!=""?"Avoids "+Lands(S(p,"exclude"))+" on both hops":RouteNames[RouteOf(p)];
 }
 // What else is set. With "mine" it leaves out what the card for My settings has a control for, and otherwise what RouteLine says.
 static List<Trait> Traits(Map p,bool mine){
  var r=Val(p,"relay") as Map;var all=new List<Trait>();int route=RouteOf(p);
  Action<string,string> add=(s,full)=>all.Add(new Trait{Short=s,Full=full});
  Action<string,string> lands=(verb,codes)=>{if(codes!="")add(verb+(codes.Contains(",")?" "+codes.Split(',').Length+" countries":" "+Lands(codes)),verb+" "+Lands(codes));};
  if(mine || route!=4)lands("Exits in",S(p,"countries"));
  if(mine || route!=1)lands("Avoids",S(p,"exclude"));
  if(route>1){lands("Enters in",S(r,"only"));lands("Never enters in",S(r,"exclude"));}
  if(!mine && S(r,"id")!="")add("Enters at "+S(r,"id"),"Enters at "+S(r,"id"));
  if(!mine && Yes(p,"separate"))add("Different countries",SplitTitle);
  if(!mine && Yes(p,"owned"))add("Mullvad-owned",OwnedTitle);
  var hosts=HostList(S(p,"hosts"));if(hosts.Length>0)add(hosts.Length==1?"Not "+hosts[0]:"Avoids "+hosts.Length+" companies","No exits at "+Listed(hosts));
  if(Yes(p,"strict"))add("Strict mode","Strict mode: disconnects if a hop ends up in the wrong country");
  if(Yes(p,"test"))add("Tests exits first","Tests the best five exits before connecting");
  var dns=Val(p,"dns") as Map;if(dns!=null)add("DNS: "+NameOf(S(dns,"provider")).Split(':','(')[0].Trim(),"DNS: "+NameOf(S(dns,"provider")));
  return all;
 }
 // What Connect will do, for when there is no route to show.
 static string NextText(Map p){
  string where=S(p,"where"),line="Connect picks the fastest exit";
  line+=where=="Countries" && S(p,"countries")!=""?" in "+Lands(S(p,"countries"),"or"):where=="Local"?" in your country":where=="International"?" outside your country"
   :where=="Exclude" && S(p,"exclude")!=""?", with neither server in "+Lands(S(p,"exclude"),"or"):", with both servers outside your country";
  return line+"."+(Yes(p,"test")?" It tests the best five first, which takes a few minutes.":"");
 }

 // ---- The card on Overview
 StackPanel routeFields,routeWhole;Button applyNow;DockPanel routeFold;TextBlock foldName,foldLine;bool routeOpen,routeProblem;
 void OpenRoute(){routeOpen=true;FoldRoute();routeWhole.UpdateLayout();routeWhole.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));}
 // Never while a change waits for Apply now, or when no exit fits.
 void FoldRoute(){
  bool fold=routeShown && !routeOpen && !picked && !routeProblem;
  routeFold.Visibility=fold?Visibility.Visible:Visibility.Collapsed;routeWhole.Visibility=fold?Visibility.Collapsed:Visibility.Visible;
 }
 void ConnectionCard(StackPanel card){
  Text(Add(card,new DockPanel{MinHeight=34}),"Connection",17,White,true).VerticalAlignment=VerticalAlignment.Center;Gap(card,6);
  // One line while connected, so what matters then fits on the page. It opens for a change, and stays open until the page is left.
  routeOpen=false;routeFold=Add(card,new DockPanel{Margin=new Thickness(0,2,0,0),Visibility=Visibility.Collapsed});
  var change=Soft(Btn(Line(routeFold),"Change",OpenRoute),"Change the connection settings");change.Margin=new Thickness(12,0,0,0);DockPanel.SetDock((UIElement)change.Parent,Dock.Right);
  var words=Add(routeFold,new StackPanel{Background=Brushes.Transparent,ToolTip="For your next connection."});foldName=Text(words,"",15,White,true);foldLine=Text(words,"",13,Muted);foldLine.Margin=new Thickness(0,3,0,0);
  card.Tag=new Action(OpenRoute);
  routeWhole=Add(card,new StackPanel());
  selected=ProfileChoice(routeWhole);
  // Nothing to choose between until a profile is saved.
  selected.Visibility=Names().Length==0?Visibility.Collapsed:Visibility.Visible;
  routeFields=Add(routeWhole,new StackPanel());
  selected.SelectionChanged+=(o,e)=>Safe(()=>{FillRoute();UpdateOverview();});
  filterRow=Add(card,new DockPanel{Margin=new Thickness(0,9,0,0)});
  var see=Soft(Btn(Line(filterRow),"See rules",()=>{if(Open(5))Reveal("Blocked entry servers");}),"See the entry server rules");see.Margin=new Thickness(12,0,0,0);DockPanel.SetDock((UIElement)see.Parent,Dock.Right);
  filterNote=Text(filterRow,"",13,Muted);filterNote.VerticalAlignment=VerticalAlignment.Center;
  networkStatus=Text(card,"",13,Muted);networkStatus.Margin=new Thickness(0,9,0,0);
  FillRoute();
 }
 void FillRoute(){
  routeFields.Children.Clear();
  string name=LastProfile();bool mine=name=="" || IsMine(name);var now=mine?MineNow():Profile(name);
  foldName.Text=Shown(name);foldLine.Text=RouteLine(now);routeProblem=RouteGap(now)!="";
  if(mine){
   Label(routeFields,"Route");
   int was=Math.Max(0,Array.IndexOf(Modes,S(now,"where")));
   var route=Named(Choice(routeFields,RouteNames,was),"Route");
   var entry=EntryField(routeFields,S(Val(now,"relay") as Map,"id"),true);
   var split=Check(routeFields,SplitTitle,Yes(now,"separate"));split.Margin=new Thickness(0,14,0,2);
   split.ToolTip="The entry server and the exit are never in the same country. Works with every route.";
   var owned=Check(routeFields,OwnedTitle,Yes(now,"owned"));owned.Margin=new Thickness(0,8,0,2);owned.ToolTip=OwnedAbout;
   Action<Func<Map>> keep=make=>{
    try{var made=make();CheckEntry(entry.Id(),entry.Country(),made);SaveMine(made);}
    catch(Exception e){Note(e.Message,true);}
    // After the list has closed. Also puts back a choice that could not be saved.
    window.Dispatcher.BeginInvoke(new Action(()=>{
     if(page!=0)return;
     // The fields are made again. The keyboard stays where it was.
     int at=routeFields.Children.Cast<UIElement>().ToList().FindIndex(x=>x.IsKeyboardFocusWithin);
     FillRoute();UpdateOverview();
     if(at>=0 && at<routeFields.Children.Count)routeFields.Children[at].Focus();
    }));
   };
   route.SelectionChanged+=(o,e)=>{
    int to=route.SelectedIndex;if(to<0)return;
    if(NeedsCountries(now,to)){window.Dispatcher.BeginInvoke(new Action(()=>Safe(()=>{if(Open(1))EditProfile(Mine,to);})));return;}
    keep(()=>WithRoute(now,to));
   };
   RoutedEventHandler apart=(o,e)=>keep(()=>{var made=Parse(Json.Serialize(now));made["separate"]=split.IsChecked==true;return made;});split.Checked+=apart;split.Unchecked+=apart;
   RoutedEventHandler theirs=(o,e)=>keep(()=>{var made=Parse(Json.Serialize(now));if(owned.IsChecked==true)made["owned"]=true;else made.Remove("owned");return made;});owned.Checked+=theirs;owned.Unchecked+=theirs;
   entry.Box.SelectionChanged+=(o,e)=>{if(entry.Box.SelectedIndex>=0)keep(()=>WithEntry(now,entry.Id()));};
  }
  if(!mine){var line=Text(routeFields,RouteLine(now),14);line.Margin=new Thickness(0,12,0,0);line.TextWrapping=TextWrapping.NoWrap;line.TextTrimming=TextTrimming.CharacterEllipsis;line.ToolTip=line.Text;}
  Tags(routeFields,Traits(now,mine),true);
  Warn(Warning(routeFields),RouteGap(now));
  var row=Add(routeFields,new WrapPanel{Margin=new Thickness(0,10,0,-6)});
  applyNow=HopButton(Btn(row,"Apply now",()=>Connect(LastProfile(),false,false),true),"Apply now");applyNow.Margin=new Thickness(0,0,8,6);
  applyNow.ToolTip="Reconnects with these settings. The connection drops for a few seconds.";
  Soft(Btn(row,mine?"More options":"Edit profile",()=>{if(Open(1))EditProfile(mine?Mine:name);}),mine?"More connection options":"Edit profile "+name).Margin=new Thickness(0,0,8,6);
  if(!mine){var take=Soft(Btn(row,"Use as My settings",()=>UseAsMine(name)),"Use "+name+" as My settings");take.Margin=new Thickness(0,0,0,6);take.ToolTip="Copies this profile's options to My settings, where you can change them without changing the profile.";}
  if(mine)Soft(Btn(row,"Save as profile",()=>{if(Open(1))EditProfile("",-1,MineNow());}),"Save as profile").Margin=new Thickness(0,0,0,6);
 }

 // The profile stays as it is.
 void UseAsMine(string name){
  var made=Profile(name);string now=Json.Serialize(MineNow());
  if(Own()!="" && now!=Json.Serialize(Fresh()) && now!=Json.Serialize(made) && !Ask("Replace My settings with "+name+"? The options you have in My settings now are lost.","Replace"))return;
  SaveMine(made);Remember(Mine);picked=true;selected.SelectedIndex=0;FillRoute();UpdateOverview();Note("My settings now has the options of "+name+".");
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
  try{SaveNow();}catch(Exception e){Note(e.Message,true);tray.ShowBalloonTip(5000,"Hopscura",e.Message,System.Windows.Forms.ToolTipIcon.Warning);}
 }
}
