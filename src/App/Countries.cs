using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Country names, and the field that picks them. Profiles still store two-letter codes.
partial class Desktop {
 static SortedDictionary<string,string> allCountries;
 static SortedDictionary<string,string> AllCountries {get{
  if(allCountries!=null)return allCountries;
  var found=new SortedDictionary<string,string>();
  foreach(var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures)){
   try{var r=new RegionInfo(culture.Name);if(Regex.IsMatch(r.TwoLetterISORegionName,"^[A-Z]{2}$") && r.EnglishName.Length>2)found[r.TwoLetterISORegionName]=r.EnglishName;}catch(ArgumentException){}
  }
  return allCountries=found;
 }}
 static string CountryName(string code){string name;return AllCountries.TryGetValue(code,out name)?name:code;}
 static string CountryNames(string codes,string none){
  var list=codes.Split(',').Where(c=>c!="").Select(CountryName).OrderBy(n=>n).ToArray();
  return list.Length==0?none:string.Join(", ",list);
 }
 // Countries that have servers, from the lists the helper saved last. Every country until it has run once.
 List<string> Served(params string[] lists){
  var codes=new HashSet<string>();
  foreach(var list in lists){
   try{
    var raw=File.ReadAllText(Path.Combine(dir,"catalog",list+".json"));
    var rows=list=="exits"?Val(Parse(raw),"exits") as System.Collections.IEnumerable:Json.Deserialize<List<Map>>(raw);
    foreach(var row in rows){var code=S((Map)row,"country_code").ToUpperInvariant();if(Regex.IsMatch(code,"^[A-Z]{2}$"))codes.Add(code);}
   }catch{return AllCountries.Keys.ToList();}
  }
  return codes.Count==0?AllCountries.Keys.ToList():codes.ToList();
 }

 // First-hop servers, for choosing one by name. Obscura has no command for this, so the helper blocks the others.
 sealed class EntryServer {public string Id,Code,Text;}
 const string EntryPattern=@"\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z";
 // Fastest first where Obscura has measured a server lately, then the others by name.
 static Dictionary<string,long> EntryTimes(string raw){
  var all=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
  foreach(var x in Rows(raw))if(Regex.IsMatch(S(x,"id"),EntryPattern) && Val(x,"ms")!=null)all[S(x,"id")]=Num(x,"ms");
  return all;
 }
 static List<EntryServer> EntryServers(string raw,Dictionary<string,long> times=null){
  Func<string,long> ms=id=>{long n;return times!=null && times.TryGetValue(id,out n)?n:long.MaxValue;};
  return Rows(raw).Where(r=>Regex.IsMatch(S(r,"id"),EntryPattern) && Regex.IsMatch(S(r,"country_code"),@"\A[A-Za-z]{2}\z"))
   .Select(r=>{var code=S(r,"country_code").ToUpperInvariant();return new EntryServer{Id=S(r,"id"),Code=code,Text=CountryName(code)+", "+S(r,"city_name")+"  ·  "+S(r,"id")+(ms(S(r,"id"))==long.MaxValue?"":"  ·  "+ms(S(r,"id"))+" ms")};})
   .OrderBy(x=>ms(x.Id)).ThenBy(x=>x.Text).ToList();
 }
 static bool EntryAllowed(string country,string only,string exclude){
  return country=="" || ((only=="" || only.Split(',').Contains(country)) && !exclude.Split(',').Contains(country));
 }
 sealed class EntryPick {public Func<string> Id,Country;public ComboBox Box;}
 EntryPick EntryField(Panel p,string saved,bool brief=false,string more=""){
  string raw="";
#if PREVIEW
  raw="[{\"id\":\"BRU-001\",\"city_name\":\"Brussels\",\"country_code\":\"be\"},{\"id\":\"PAR-002\",\"city_name\":\"Paris\",\"country_code\":\"fr\"}]";
#else
  try{raw=File.ReadAllText(Path.Combine(dir,"catalog","relays.json"));}catch(IOException){}catch(UnauthorizedAccessException){}
#endif
  var list=EntryServers(raw,EntryTimes(Value("EntryTimings")));
  // Kept when the list cannot be read or no longer has it, so saving the profile does not quietly drop the choice.
  if(saved!="" && !list.Any(x=>x.Id.Equals(saved,StringComparison.OrdinalIgnoreCase)))list.Insert(0,new EntryServer{Id=saved,Code="",Text=saved+" (not in the last server list)"});
  bool timed=list.Any(x=>x.Text.EndsWith(" ms"));if(more=="")Label(p,"Entry server");else Label(p,"Entry server",(timed?"Times are what Obscura measured when it last connected. ":"")+more);
  var pick=Choice(p,new[]{"Fastest, chosen by Obscura"}.Concat(list.Select(x=>x.Text)),1+list.FindIndex(x=>x.Id.Equals(saved,StringComparison.OrdinalIgnoreCase)));
  Named(pick,"Entry server");
  string about=list.Count==0?"The list appears here after your first connection.":"With one server chosen, Hopscura blocks the others. If it goes down, you cannot connect until you choose another."+(timed && brief?" Times are what Obscura measured when it last connected.":"");if(brief)pick.ToolTip=about;else Hint(p,about);
  Func<EntryServer> now=()=>pick.SelectedIndex<1?null:list[pick.SelectedIndex-1];
  return new EntryPick{Box=pick,Id=()=>now()==null?"":now().Id,Country=()=>now()==null?"":now().Code};
 }

 // A search box with a list under it. What is chosen shows as chips. For countries it holds codes, for hosting companies their names.
 sealed class PickField {
  public StackPanel Root;
  public List<string> Chosen;
  public TextBox Search;
  public Func<bool> Commit;
  public Action Changed;
  public string One;
  // For comparing with the saved profile. Never fails, unlike Codes.
  public string Raw {get{return string.Join(",",Chosen)+"|"+Search.Text.Trim();}}
  public string Codes(){
   if(!Commit())throw new Exception("Choose a "+One+" from the list for \""+Search.Text.Trim()+"\".");
   return string.Join(",",Chosen);
  }
 }
 PickField Countries(Panel p,string label,string codes,params string[] lists){
  return Picker(p,label,"country","countries","No other country with servers matches.",Regex.Split(codes.ToUpperInvariant(),@"[\s,;]+").Where(c=>c!="").Distinct().ToList(),Served(lists),
   word=>{if(word.Equals("UK",StringComparison.OrdinalIgnoreCase))word="GB";return AllCountries.Keys.FirstOrDefault(c=>c.Equals(word,StringComparison.OrdinalIgnoreCase) || CountryName(c).Equals(word,StringComparison.OrdinalIgnoreCase));},CountryName);
 }
 PickField Picker(Panel p,string label,string one,string many,string none,List<string> chosen,List<string> served,Func<string,string> parse,Func<string,string> title,string about=null){
  var field=new PickField{Root=Add(p,new StackPanel()),One=one,Chosen=chosen};
  if(about==null)Label(field.Root,label);else Label(field.Root,label,about);
  var box=Add(field.Root,new Border{Background=B("#141415"),BorderBrush=B("#424245"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Padding=new Thickness(5,3,5,3),MinHeight=40,Cursor=Cursors.IBeam});
  var wrap=new WrapPanel();box.Child=wrap;
  var entry=new Grid{MinWidth=150,Margin=new Thickness(4,2,0,2)};
  var hint=Text(entry,"",13,"#8E8A8C");hint.IsHitTestVisible=false;hint.Margin=new Thickness(3,0,0,0);
  var search=field.Search=Add(entry,new TextBox{Style=null,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Foreground=B(White),CaretBrush=B(Accent),MinHeight=27,VerticalContentAlignment=VerticalAlignment.Center,MaxLength=180});
  AutomationProperties.SetName(search,label);
  wrap.Children.Add(entry);
  var rows=new StackPanel();
  var popup=Add(field.Root,new Popup{PlacementTarget=box,Placement=PlacementMode.Bottom,AllowsTransparency=true,StaysOpen=true,Focusable=false});
  popup.Child=new Border{CornerRadius=new CornerRadius(8),BorderBrush=B("#484344"),BorderThickness=new Thickness(1),Background=B("#242426"),Padding=new Thickness(4),
   Child=new ScrollViewer{MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false,Content=rows}};
  popup.Child.MouseLeftButtonDown+=(o,e)=>e.Handled=true;      // Between the rows. The page behind would take the keyboard.
  int at=-1;long chosenAt=0,goneAt=0;       // No row is marked until something is typed, so Enter in an empty field picks nothing.
  var matches=new List<string>();
  Action<string> choose=null;
  Action mark=()=>{for(int i=0;i<matches.Count;i++){var row=(Border)rows.Children[i];row.Background=B(i==at?"#503025":"#242426");if(i==at)row.BringIntoView();}};
  Action close=()=>popup.IsOpen=false;
  // The keyboard and typing bring a field that is half out of sight into view. The list goes along with that.
  bool settling=false;Action show=()=>{settling=true;popup.IsOpen=true;popup.Dispatcher.BeginInvoke(new Action(()=>settling=false),DispatcherPriority.ApplicationIdle);};
  Action list=()=>{
   string find=search.Text.Trim();
   matches=served.Where(c=>!field.Chosen.Contains(c) && (c.Equals(find,StringComparison.OrdinalIgnoreCase) || title(c).IndexOf(find,StringComparison.OrdinalIgnoreCase)>=0))
    .OrderBy(c=>find=="" || c.Equals(find,StringComparison.OrdinalIgnoreCase)?0:title(c).StartsWith(find,StringComparison.OrdinalIgnoreCase)?1:2).ThenBy(title).ToList();
   rows.Children.Clear();at=find=="" || matches.Count==0?-1:0;
   foreach(var code in matches){
    var pick=code;
    var line=new DockPanel();if(title(code)!=code){Mono(line,code,Muted,12);DockPanel.SetDock(line.Children[0],Dock.Right);}Text(line,title(code));
    var row=Add(rows,new Border{Padding=new Thickness(10,7,10,7),CornerRadius=new CornerRadius(5),Cursor=Cursors.Hand,Child=line});
    // Only when the mouse moves. A row that appears under a mouse at rest is not a choice.
    row.MouseMove+=(o,e)=>{int n=rows.Children.IndexOf((Border)o);if(n==at || n<0)return;at=n;foreach(Border r in rows.Children)r.Background=B(r==o?"#503025":"#242426");};
    // Handled on the way down, so the search box keeps the keyboard.
    row.PreviewMouseLeftButtonDown+=(o,e)=>{e.Handled=true;choose(pick);};
   }
   if(matches.Count==0)Text(Add(rows,new StackPanel{Margin=new Thickness(10,7,10,7)}),none,13,Muted);
   mark();
   ((Border)popup.Child).Width=box.ActualWidth;
  };
  Action draw=null;draw=()=>{
   while(wrap.Children.Count>1)wrap.Children.RemoveAt(0);
   foreach(var code in field.Chosen){
    var gone=code;
    var chip=new Button{Content=title(code)+"   ×",Padding=new Thickness(9,3,9,4),MinHeight=0,Margin=new Thickness(2),FontSize=13,ToolTip="Remove "+title(code)};
    AutomationProperties.SetName(chip,"Remove "+title(code));
    chip.Click+=(o,e)=>{goneAt=Now;field.Chosen.Remove(gone);draw();search.Focus();if(popup.IsOpen)list();};
    wrap.Children.Insert(wrap.Children.Count-1,chip);
   }
   hint.Text=search.Text!=""?"":field.Chosen.Count==0?"Search "+many:"Add another";
   if(field.Changed!=null)field.Changed();
  };
  // The list closes. It used to start again from A, so the second press of a double-click also added the first country, such as Albania.
  choose=code=>{chosenAt=Now;if(!field.Chosen.Contains(code))field.Chosen.Add(code);close();search.Text="";draw();};
  // Accepts names, codes and pasted lists such as "NL, BE".
  field.Commit=()=>{
   var left=new List<string>();
   foreach(var part in search.Text.Split(',',';').Select(t=>t.Trim()).Where(t=>t!="")){
    var code=parse(part);
    if(code==null){
     var near=served.Where(c=>title(c).StartsWith(part,StringComparison.OrdinalIgnoreCase)).ToList();
     if(near.Count==1)code=near[0];
    }
    if(code==null)left.Add(part);else if(!field.Chosen.Contains(code))field.Chosen.Add(code);
   }
   search.Text=string.Join(", ",left);draw();
   return left.Count==0;
  };
  search.GotKeyboardFocus+=(o,e)=>{box.BorderBrush=B("#FF7D4F");list();show();};
  search.LostKeyboardFocus+=(o,e)=>{box.BorderBrush=B("#424245");close();field.Commit();};
  search.PreviewMouseLeftButtonDown+=(o,e)=>{if(search.IsKeyboardFocused && !popup.IsOpen){list();show();}};
  search.TextChanged+=(o,e)=>{
   if(search.Text.EndsWith(",") && field.Commit())return;
   hint.Text=search.Text!=""?"":field.Chosen.Count==0?"Search "+many:"Add another";
   if(search.Text!=""?search.IsKeyboardFocused:popup.IsOpen){list();show();}
  };
  search.PreviewKeyDown+=(o,e)=>{
   if(e.Key==Key.Down || e.Key==Key.Up){
    if(!popup.IsOpen){list();show();}else if(matches.Count>0){at=e.Key==Key.Down?(at+1)%matches.Count:at<1?matches.Count-1:at-1;mark();}
    e.Handled=true;
   }else if(e.Key==Key.Enter){
    if(search.Text.Contains(",") || !popup.IsOpen)field.Commit();else if(at>=0 && at<matches.Count)choose(matches[at]);
    e.Handled=true;
   }else if(e.Key==Key.Escape && popup.IsOpen){close();e.Handled=true;}
   else if(e.Key==Key.Back && search.Text=="" && field.Chosen.Count>0){field.Chosen.RemoveAt(field.Chosen.Count-1);draw();list();e.Handled=true;}
  };
  box.MouseLeftButtonDown+=(o,e)=>{search.Focus();if(!popup.IsOpen){list();show();}e.Handled=true;};
  // A popup does not follow its field when the page or window moves.
  // Scrolling the list itself reaches the page's handler as well, and must not close it.
  ScrollChangedEventHandler scrolled=(o,e)=>{
   if(e.VerticalChange==0 || e.OriginalSource!=o)return;
   if(!settling){close();return;}
   popup.VerticalOffset+=1;popup.VerticalOffset-=1;       // Makes it look up where its field is now.
  };
  EventHandler moved=(o,e)=>close();
  var page=Find<ScrollViewer>("Scroll");
  // Empty parts of the window do not take the keyboard, so a click there would leave the list open and the field lit.
  MouseButtonEventHandler elsewhere=(o,e)=>{
   // The rest of a double-click on a country belongs to nothing that is now under it.
   if((!popup.IsOpen && Now-chosenAt<500) || (Now-goneAt<500 && e.ClickCount>1)){e.Handled=true;return;}
   if(!popup.IsOpen && !search.IsKeyboardFocused)return;
   for(var x=e.OriginalSource as DependencyObject;x!=null;x=x is Visual?VisualTreeHelper.GetParent(x):LogicalTreeHelper.GetParent(x))if(x==box || x==popup.Child)return;
   close();page.Focus();
  };
  field.Root.Loaded+=(o,e)=>{page.ScrollChanged+=scrolled;window.LocationChanged+=moved;window.PreviewMouseDown+=elsewhere;};
  field.Root.Unloaded+=(o,e)=>{page.ScrollChanged-=scrolled;window.LocationChanged-=moved;window.PreviewMouseDown-=elsewhere;close();};
  draw();
  return field;
 }
}
