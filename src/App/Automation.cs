using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Program rules, schedules, shortcuts, trusted networks and the kill switch. The monitor carries the rules out
// (src/Engine/Automation.cs) and checks them again, so they also work while only Stream Deck is running.
partial class Desktop {
 const int AutoPage=8;
 static readonly string AppPattern=Os.Win?@"\A[^\\/:*?""<>|]{1,100}\.exe\z":@"\A[^\\/:*?""<>|]{1,100}\z",NamePattern=Hopscura.Engine.ProfilePattern,TimePattern=@"\A([01][0-9]|2[0-3]):[0-5][0-9]\z";
 static List<Map> AppRules(string raw){return Rows(raw).Where(r=>Regex.IsMatch(S(r,"app"),AppPattern) && Regex.IsMatch(S(r,"profile"),NamePattern)).Take(20).Select(r=>new Map{{"app",S(r,"app")},{"profile",S(r,"profile")},{"auto",Yes(r,"auto")},{"on",!Equals(Val(r,"on"),false)}}).ToList();}
 static bool ScheduleDns(string id){return id!="network" && Known(id);}
 static List<Map> SchedulesIn(string raw){
  return Rows(raw).Where(r=>Regex.IsMatch(S(r,"id"),@"\A[a-z0-9]{1,16}\z") && Regex.IsMatch(S(r,"time"),TimePattern) && Regex.IsMatch(S(r,"days"),@"\A[01]{7}\z")
   && (S(r,"kind")=="connect"?S(r,"profile")=="" || Regex.IsMatch(S(r,"profile"),NamePattern):S(r,"kind")=="dns"?ScheduleDns(S(r,"provider")):S(r,"kind")=="disconnect" || (S(r,"kind")=="pause" && Num(r,"minutes")>=1 && Num(r,"minutes")<=MostPause)))
   .Take(20).Select(r=>{var x=new Map{{"id",S(r,"id")},{"time",S(r,"time")},{"days",S(r,"days")},{"kind",S(r,"kind")},{"on",!Equals(Val(r,"on"),false)}};
    if(S(r,"kind")=="dns")x["provider"]=S(r,"provider");else if(S(r,"kind")=="connect")x["profile"]=S(r,"profile");else if(S(r,"kind")=="pause")x["minutes"]=(int)Num(r,"minutes");return x;}).ToList();
 }
 static readonly string[] ScheduleKinds={"connect","dns","disconnect","pause"};
 static readonly string[] DayNames={"Mon","Tue","Wed","Thu","Fri","Sat","Sun"};
 static string DaysText(string days){
  return days=="1111111"?"Every day":days=="1111100"?"Weekdays":days=="0000011"?"Weekends":string.Join(", ",DayNames.Where((d,i)=>days[i]=='1'));
 }
 // The schedule that runs first, such as "Connects tomorrow 08:30 with Work". The time comes before what can be cut short.
 static string NextRun(List<Map> list,DateTime now){DateTime when;return NextRun(list,now,out when);}
 // For the bar at the bottom: a schedule or a regular change of exit, whichever comes first.
 static string NextUp(List<Map> list,long rotate,DateTime now){
  DateTime when;string run=NextRun(list,now,out when);if(rotate<=0)return run;
  var at=DateTimeOffset.FromUnixTimeMilliseconds(rotate).LocalDateTime;return at>=when?run:at<=now?"Changes exit when quiet":"Changes exit"+After(at,now);
 }
 // It can be up to a day away.
 static string After(DateTime at,DateTime now){return (at.Date>now.Date?" tomorrow":"")+" after "+at.ToString("HH:mm");}
 static string NextRun(List<Map> list,DateTime now,out DateTime when){
  Map first=null;when=DateTime.MaxValue;
  foreach(var s in list.Where(x=>Yes(x,"on")))for(int d=0;d<8;d++){
   var at=now.Date.AddDays(d)+TimeSpan.Parse(S(s,"time"));
   if(at<=now || S(s,"days")[((int)at.DayOfWeek+6)%7]!='1')continue;
   if(at<when){when=at;first=s;}break;
  }
  if(first==null)return "";
  int days=(when.Date-now.Date).Days;
  string kind=S(first,"kind");
  string at1=(days==0?" at ":days==1?" tomorrow ":" "+Dated(when,"ddd")+" ")+S(first,"time");
  return kind=="disconnect"?"Disconnects"+at1:kind=="pause"?"Pauses"+at1+" for "+PauseTime((int)Num(first,"minutes")):kind=="dns"?"DNS changes"+at1+" to "+NameOf(S(first,"provider")).Split(':')[0]:"Connects"+at1+(S(first,"profile")==""?"":" with "+S(first,"profile"));
 }
 static string CleanTime(string text){
  var m=Regex.Match(text.Trim(),@"\A(\d{1,2})[:.](\d{2})\z");
  string time=m.Success?m.Groups[1].Value.PadLeft(2,'0')+":"+m.Groups[2].Value:"";
  if(!Regex.IsMatch(time,TimePattern))throw new Exception("Enter a time from 00:00 to 23:59, such as 08:30.");
  return time;
 }

 void AutomationView(){
  Hint(content,"These run while this app is open, also in the tray.");((TextBlock)content.Children[0]).Margin=new Thickness(0,0,0,10);
  ProgramCard();ScheduleCard();var pair=Pair(content,12);pair.Margin=new Thickness(0,0,0,-14);RotationCard(pair);SlowCard(pair);
 }
 // The entry removed last from one of the lists can be put back, until its page is left or that list changes again.
 sealed class Dropped {public string Key,Says;public string[] Keys,Before,After;public int At;}
 Dropped dropped;Button undoDrop;
 // "also": another list that the entry was in. Both come back together.
 void Drop(string key,string says,int at,Action remove,params string[] also){
  var keys=new[]{key}.Concat(also).ToArray();var was=keys.Select(Value).ToArray();remove();
  dropped=new Dropped{Key=key,Keys=keys,Before=was,After=keys.Select(Value).ToArray(),Says=says,At=at};Open(page);if(undoDrop!=null)undoDrop.Focus();
 }
 // Call it before each entry with its place, and once after the last with -1.
 void UndoDrop(Panel p,string key,int at){
  if(dropped==null || dropped.Key!=key || undoDrop!=null || (at>=0 && at!=dropped.At))return;
  var line=Item(p);var right=Line(line);DockPanel.SetDock(right,Dock.Right);
  undoDrop=Soft(Btn(right,"Undo",()=>{var d=dropped;dropped=null;if(d!=null && d.Keys.Select(Value).SequenceEqual(d.After))for(int i=0;i<d.Keys.Length;i++)if(d.Before[i]!=d.After[i])Save(d.Keys[i],Json.Deserialize<object>(d.Before[i]));Open(page);}),"Undo. "+dropped.Says);undoDrop.Margin=new Thickness(0);
  Text(line,dropped.Says,14,Muted).VerticalAlignment=VerticalAlignment.Center;
 }
 // One saved line: what it does on the left, buttons on the right.
 static StackPanel Entry(Panel p,string title,string detail){
  var line=Item(p);var right=Line(line);DockPanel.SetDock(right,Dock.Right);
  var words=Add(line,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
  Text(words,title,15,White,true);Text(words,detail,13,Muted).Margin=new Thickness(0,2,12,0);right.Margin=new Thickness(0,0,-9,0);return right;
 }
 void ProgramCard(){
  var box=Box(content);
  var head=Add(box,new DockPanel());var corner=Line(head);DockPanel.SetDock(corner,Dock.Right);
  Title(head,box,"Profile for a program","Only while the VPN is connected. If several are open, the first in the list wins.");
  Hint(box,"Switches profile when a program opens, and back when it closes. Each switch drops the connection for a few seconds.");
  Action close;var form=Form(box,"Add program",out close,corner);
  var rules=AppRules(Value("AppProfiles"));
  Action<List<Map>> store=list=>{Save("AppProfiles",list);Open(AutoPage);};
  Action<Map> edit=null;
  foreach(var item in rules){
   var r=item;UndoDrop(box,"AppProfiles",rules.IndexOf(r));var buttons=Entry(box,S(r,"app")+"  →  "+S(r,"profile"),!Yes(r,"on")?"Off":Yes(r,"auto")?"Switches by itself once the connection is quiet.":"Asks you first.");
   if(rules.IndexOf(r)>0){
    var up=Named(Btn(buttons,"",()=>{int i=rules.IndexOf(r);rules.RemoveAt(i);rules.Insert(i-1,r);store(rules);}),"Move "+S(r,"app")+" up");
    up.Content=Glyph("\U000F0554");up.ToolTip="Move up. The first in the list wins.";WordOnly(up);
   }
   Named(WordOnly(Btn(buttons,"Edit",()=>edit(r))),"Edit "+S(r,"app"));
   Named(WordOnly(Btn(buttons,Yes(r,"on")?"Turn off":"Turn on",()=>{r["on"]=!Yes(r,"on");store(rules);})),(Yes(r,"on")?"Turn off ":"Turn on ")+S(r,"app"));
   var remove=Btn(buttons,"Remove",()=>{int at=rules.IndexOf(r);Drop("AppProfiles","Removed "+S(r,"app"),at,()=>{rules.Remove(r);Save("AppProfiles",rules);});});WordOnly(remove);Named(remove,"Remove "+S(r,"app"));
  }
  UndoDrop(box,"AppProfiles",-1);
  var fields=Columns(form,2);
  var a=Add(fields,new StackPanel());var b=Add(fields,new StackPanel());
  Label(a,"Program");
  var row=Add(a,new DockPanel());
  TextBox name=null;
  var browse=Btn(Line(row),"Browse…",()=>{var d=new OpenFileDialog{Filter=Os.Win?"Programs|*.exe":"Programs|*"};if(d.ShowDialog(window)==true)name.Text=Path.GetFileName(d.FileName);});browse.Margin=new Thickness(8,0,0,0);
  DockPanel.SetDock((UIElement)browse.Parent,Dock.Right);
  name=Named(Add(row,new TextBox{MaxLength=104}),"Program file name");name.ToolTip="The file name, "+(Os.Win?"such as game.exe":"such as firefox");
  Label(b,"Profile");
  var profile=Named(Choice(b,Names(),0),"Profile for this program");
  var auto=Check(form,"Switch without asking, once the connection is quiet",false);auto.Margin=new Thickness(0,12,0,12);
  Map editing=null;
  var last=Line(form);var add=Btn(last,"Save program",()=>{
   string app=name.Text.Trim();if(Os.Win && app!="" && !app.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))app+=".exe";
   if(!Regex.IsMatch(app,AppPattern))throw new Exception("Enter the program's file name, "+(Os.Win?"such as game.exe":"such as firefox")+".");
   if(editing==null && rules.Count>=20)throw new Exception("You can keep 20 programs. Remove one first.");
   var made=new Map{{"app",app},{"profile",profile.SelectedItem.ToString()},{"auto",auto.IsChecked==true},{"on",editing==null || Yes(editing,"on")}};
   // An edited one keeps its place, because the first in the list wins.
   int at=editing==null?-1:rules.IndexOf(editing);if(at>=0)rules[at]=made;else rules.Add(made);
   rules.RemoveAll(r=>r!=made && S(r,"app").Equals(app,StringComparison.OrdinalIgnoreCase));store(rules);
  });
  Btn(last,"Cancel",()=>{editing=null;name.Text="";auto.IsChecked=false;add.Content="Save program";close();});
  edit=r=>{
   editing=r;name.Text=S(r,"app");profile.SelectedIndex=Array.FindIndex(Names(),n=>Same(n,S(r,"profile")));auto.IsChecked=Yes(r,"auto");add.Content="Save changes";
   ((Action)form.Tag)();form.UpdateLayout();name.Focus();Reveal(form);
  };
  if(Names().Length==0){add.IsEnabled=false;profile.Items.Add("No profiles saved");profile.SelectedIndex=0;profile.IsEnabled=false;}
 }
 void ScheduleCard(){
  var box=Box(content);
  var head=Add(box,new DockPanel());var corner=Line(head);DockPanel.SetDock(corner,Dock.Right);
  Title(head,box,"Schedule","If the PC is asleep, a time missed by more than 10 minutes is skipped.");
  Hint(box,"Connects, disconnects, pauses the VPN or changes DNS at a set time."+(Os.Win?"":" Changing DNS asks for your password.")+" Connecting drops the current connection for a few seconds.");
  Action close;var form=Form(box,"Add to schedule",out close,corner);
  var list=SchedulesIn(Value("Schedules"));
  Action store=()=>{Save("Schedules",list);Open(AutoPage);};
  var shown=list.OrderBy(x=>S(x,"time")).ToList();Action<Map> edit=null;
  foreach(var item in shown){
   var s=item;UndoDrop(box,"Schedules",shown.IndexOf(s));string what=S(s,"kind")=="disconnect"?"Disconnect":S(s,"kind")=="pause"?"Pause for "+PauseTime((int)Num(s,"minutes")):S(s,"kind")=="dns"?"DNS: "+NameOf(S(s,"provider")):"Connect: "+(S(s,"profile")==""?AnyExit:S(s,"profile"));
   var buttons=Entry(box,S(s,"time")+"   "+what,DaysText(S(s,"days"))+(Yes(s,"on")?"":"  ·  Off"));
   Named(WordOnly(Btn(buttons,"Edit",()=>edit(s))),"Edit "+S(s,"time"));
   Named(WordOnly(Btn(buttons,Yes(s,"on")?"Turn off":"Turn on",()=>{s["on"]=!Yes(s,"on");store();})),(Yes(s,"on")?"Turn off ":"Turn on ")+S(s,"time"));
   var remove=Btn(buttons,"Remove",()=>Drop("Schedules","Removed "+S(s,"time")+"   "+what,shown.IndexOf(s),()=>{list.Remove(s);Save("Schedules",list);}));WordOnly(remove);Named(remove,"Remove "+S(s,"time"));
  }
  UndoDrop(box,"Schedules",-1);
  var fields=Columns(form,3);
  var time=Input(Add(fields,new StackPanel()),"Time","08:30");time.MaxLength=5;
  var a=Add(fields,new StackPanel());Label(a,"Do this");var kind=Named(Choice(a,new[]{"Connect with a profile","Change DNS","Disconnect","Pause the VPN"}),"Scheduled action");
  var b=Add(fields,new StackPanel());Label(b,"Use");var use=(TextBlock)b.Children[0];
  var profile=Named(Choice(b,new[]{AnyExit}.Concat(Names())),"Scheduled profile");var choose=Add(b,new StackPanel());DnsPick provider=null;
  Action<string> offer=id=>{choose.Children.Clear();provider=new DnsPick(choose,choose,id,"Scheduled DNS provider",false);};offer("obscura");
  var length=Named(Add(b,new TextBox{Text=PauseTime(30),MaxLength=20,ToolTip=PauseSays}),"Length of the pause");
  Action swap=()=>{use.Text=kind.SelectedIndex==3?"How long":"Use";b.Visibility=kind.SelectedIndex==2?Visibility.Collapsed:Visibility.Visible;length.Visibility=kind.SelectedIndex==3?Visibility.Visible:Visibility.Collapsed;profile.Visibility=kind.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;choose.Visibility=kind.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;};
  kind.SelectionChanged+=(o,e)=>swap();swap();
  Label(form,"Days");
  var days=Line(form);var picks=DayNames.Select(d=>{var c=Check(days,d,true);c.Style=(Style)window.FindResource("Pill");return c;}).ToArray();
  Map editing=null;
  var last=Line(form);var add=Btn(last,"Save schedule",()=>{
   string on=string.Concat(picks.Select(d=>d.IsChecked==true?"1":"0"));
   if(!on.Contains("1"))throw new Exception("Choose at least one day.");
   if(editing==null && list.Count>=20)throw new Exception("You can keep 20 schedules. Remove one first.");
   var s=new Map{{"id",editing==null?Guid.NewGuid().ToString("N").Substring(0,8):S(editing,"id")},{"time",CleanTime(time.Text)},{"days",on},{"kind",ScheduleKinds[kind.SelectedIndex]},{"on",editing==null || Yes(editing,"on")}};
   if(kind.SelectedIndex==1){
    string id=provider.Id;
    MustBeSetUp(id);
    s["provider"]=id;
   }else if(kind.SelectedIndex==3)s["minutes"]=PauseLength(length.Text);
   else if(kind.SelectedIndex==2){}
   else if(profile.SelectedIndex<0)throw new Exception("Choose a profile.");
   else s["profile"]=profile.SelectedIndex==0?"":profile.SelectedItem.ToString();
   int at=editing==null?-1:list.IndexOf(editing);if(at>=0)list[at]=s;else list.Add(s);store();
  });
  Action<string,string,int,int,string,string> fill=(when,which,what,who,dns,lasts)=>{length.Text=lasts;time.Text=when;for(int i=0;i<7;i++)picks[i].IsChecked=which[i]=='1';kind.SelectedIndex=what;profile.SelectedIndex=who;offer(dns);swap();};
  Btn(last,"Cancel",()=>{editing=null;fill("08:30","1111111",0,0,"obscura",PauseTime(30));add.Content="Save schedule";close();});
  edit=s=>{
   bool dns=S(s,"kind")=="dns",pause=S(s,"kind")=="pause";editing=s;add.Content="Save changes";
   fill(S(s,"time"),S(s,"days"),Array.IndexOf(ScheduleKinds,S(s,"kind")),S(s,"profile")==""?0:1+Array.FindIndex(Names(),n=>Same(n,S(s,"profile"))),dns?S(s,"provider"):"obscura",PauseTime(pause?(int)Num(s,"minutes"):30));
   ((Action)form.Tag)();form.UpdateLayout();time.Focus();Reveal(form);
  };
  ((FrameworkElement)add.Parent).Margin=new Thickness(0,16,0,0);
 }

 // ---- Another exit every few hours
 const string SlowTitle="Move away from a slow exit";
 static readonly int[] Hours={0,1,2,4,8,12,24};
 TextBlock rotateNext;
 void RotationCard(Panel to){
  var box=Box(to);Title(box,box,"Change exit regularly","It stays within the same profile, or in the same city if you chose a city or server yourself. It waits for a quiet minute, so calls, games and downloads are not interrupted. After half an hour, a gap of a few seconds is enough. It does not move while a program with its own profile is open.");
  Hint(box,"Changes your exit, so sites cannot follow one address for long. Each change drops the connection for a few seconds.");
  int now;int.TryParse(Value("RotateHours"),out now);
  Label(box,"Change exit");
  var every=Named(Choice(box,Hours.Select(h=>h==0?"Never":h==1?"Every hour":"Every "+h+" hours"),Math.Max(0,Array.IndexOf(Hours,now))),"Change exit");
  every.SelectionChanged+=(o,e)=>Safe(()=>{int h=Hours[every.SelectedIndex];Save("RotateHours",h);state.Remove("rotateAt");UpdateRotation();Note(h==0?"Hopscura keeps your exit.":"Saved. Hopscura changes exit "+every.SelectedItem.ToString().ToLowerInvariant()+".");});
  rotateNext=Text(box,"",13,Muted);UpdateRotation();
 }
 void SlowCard(Panel to){
  var box=Box(to);Text(box,"Slow exit",17,White,true).Margin=new Thickness(0,0,0,6);
  Setting(box,SlowTitle,"Changes exit when the connection stays slow or loses data for a minute, which drops it for a few seconds.",Value("SlowSwitch")=="1",on=>Save("SlowSwitch",on?1:0),
   "The new exit is within the same profile. If you chose a city or server yourself, it is in the same city. Hopscura waits for a quiet moment unless data is being lost, and moves at most every 10 minutes.");
 }
 void UpdateRotation(){
  if(rotateNext==null)return;
  long at=Num(state,"rotateAt");bool on=Value("RotateHours")!="" && Value("RotateHours")!="0";
  rotateNext.Text=!on || at==0?"":at<Now?"Due now. Waiting for the connection to be quiet.":"Next change"+After(DateTimeOffset.FromUnixTimeMilliseconds(at).LocalDateTime,DateTime.Now)+", once the connection is quiet.";
  rotateNext.Margin=new Thickness(0,rotateNext.Text==""?0:9,0,0);rotateNext.Visibility=rotateNext.Text==""?Visibility.Collapsed:Visibility.Visible;
 }

 // ---- Keyboard shortcuts, for the whole PC while the app runs
 static readonly string[] ShortcutIds={"connect","fresh","dns","city","entry","pause"},ShortcutNames={"Connect or disconnect",ChangeExit,"Pause or resume the DNS filter","Other server in the same city",ChangeEntry,"Pause the VPN for 15 minutes, or end the pause"};
 [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);
 // "Ctrl+Alt+H" to what Windows wants. Null when it would get in the way of normal typing or copying.
 static string KeyText(ModifierKeys mods,Key key){
  string last=key>=Key.D0 && key<=Key.D9?key.ToString().Substring(1):key.ToString();
  return ((mods&ModifierKeys.Control)!=0?"Ctrl+":"")+((mods&ModifierKeys.Alt)!=0?"Alt+":"")+((mods&ModifierKeys.Shift)!=0?"Shift+":"")+((mods&ModifierKeys.Meta)!=0?"Win+":"")+last;
 }
 static Map Shortcuts(string raw){
  var saved=Parse(raw);var clean=new Map();
  foreach(var id in ShortcutIds){string k=S(saved,id);if(k!="" && Keys(k)!=null && !clean.Values.Contains(k))clean[id]=k;}
  return clean;
 }
 // Returns the shortcuts another program already uses.
 void ShortcutCard(Panel to){
  if(!Os.Win)return;
  var box=Group(to,"Keyboard shortcuts",()=>{int set=Shortcuts(Value("Hotkeys")).Count;return set==0?"None set":set+" set";}).Body;
  Hint(box,"They work in every program while Hopscura is open or in the tray. Click a field and press the keys. Backspace clears it.");
  var saved=Shortcuts(Value("Hotkeys"));var row=Columns(box,2);
  for(int i=0;i<ShortcutIds.Length;i++){
   string id=ShortcutIds[i];
   var cell=Add(row,new StackPanel());Label(cell,ShortcutNames[i]);var place=Add(cell,new Grid());
   var field=Named(Add(place,new TextBox{Text=S(saved,id)}),ShortcutNames[i]);field.IsReadOnly=true;
   var none=Text(place,"Not set",14,Muted);none.Margin=new Thickness(12,0,0,0);none.VerticalAlignment=VerticalAlignment.Center;none.IsHitTestVisible=false;
   Action empty=()=>none.Visibility=field.Text==""?Visibility.Visible:Visibility.Collapsed;field.TextChanged+=(o,e)=>empty();empty();
   field.ToolTip="Use two of Ctrl, Alt, Shift and Win with a letter or digit, or one with F1 to F11.";
   field.PreviewKeyDown+=(o,e)=>Safe(()=>{
    var key=e.Key;
    if(key==Key.Tab || key==Key.Escape)return;
    e.Handled=true;
    if(new[]{Key.LeftCtrl,Key.RightCtrl,Key.LeftAlt,Key.RightAlt,Key.LeftShift,Key.RightShift,Key.LWin,Key.RWin}.Contains(key))return;
    string text=key==Key.Back || key==Key.Delete?"":KeyText(Keyboard.Modifiers,key);
    if(text!="" && Keys(text)==null)throw new Exception(text+" is not suitable. "+field.ToolTip);
    var now=Shortcuts(Value("Hotkeys"));
    if(text!="" && now.Any(x=>x.Key!=id && x.Value.Equals(text)))throw new Exception(text+" is already used for another shortcut here.");
    string old=S(now,id);
    if(text=="")now.Remove(id);else now[id]=text;
    Save("Hotkeys",now);
    if(ApplyShortcuts().Contains(text)){
     if(old=="")now.Remove(id);else now[id]=old;
     Save("Hotkeys",now);ApplyShortcuts();throw new Exception(text+" is already used by another program.");
    }
    field.Text=text;Note(text==""?"Shortcut removed.":"Saved "+text+".");
   });
  }
 }

 // ---- Networks: connect by itself where the user has not said the network is trusted
 static List<string> Trusted(){try{return (Json.Deserialize<List<string>>(Value("TrustedNetworks"))??new List<string>()).Where(n=>!string.IsNullOrEmpty(n)).ToList();}catch{return new List<string>();}}
 Button trust,linkHere;ComboBox linkPick;string linkFor;
 const string GuardTitle="When you join a network";
 void GuardCard(){
  var box=Box(content);
  Text(box,GuardTitle,17,White,true);
  Setting(box,"Connect automatically on networks I have not trusted","Once each time you join, with the profile you chose last or linked to it. Networks are recognised by name, and someone can copy a name you trust.",Value("NetworkGuard")=="1",on=>{
   if(on && Trusted().Count==0 && !Ask("Turn this on? No network is trusted yet, so Hopscura will also connect on "+S(state,"network","this one")+".","Turn on"))throw new Exception("Trust a network first, then turn this on.");
   Save("NetworkGuard",on?1:0);});
  TrustedSwitch(box);
 }
 const string TrustOffTitle="Disconnect on networks I trust";
 void TrustedSwitch(Panel box){
  Setting(box,TrustOffTitle,"Turns the VPN off once each time you join one, unless a profile is linked to it. If you connect there yourself, it stays on.",Value("TrustedOff")=="1",on=>{
   if(on && !Ask("Turn this on? On networks you trust, programs then use your normal connection, also with the kill switch on. Networks are recognised by name, and someone can copy a name you trust.","Turn on"))throw new Exception("Nothing was changed.");
   // Where you are now does not count as joining.
   using(var key=Registry.CurrentUser.OpenSubKey(HK,true))if(key!=null)key.DeleteValue("NetworkSeen",false);
   Save("TrustedOff",on?1:0);});
 }
 void Trust(string network,bool on){
  if(network=="")throw new Exception("Wait for a network.");
  var all=Trusted();
  if(on && !all.Contains(network)){if(all.Count>=50)throw new Exception("You can keep 50 trusted networks. Remove one first.");all.Add(network);}
  if(!on)all.Remove(network);
  Save("TrustedNetworks",all);Open(2);Note(network+(on?" is trusted.":" is no longer trusted."));
 }
 // One line for each network, whether it is linked to a profile, trusted or both.
 void NetworkCard(){
  var box=Box(content);Text(box,"Your networks",17,White,true);
  var linked=Rows(Value("Networks"));var trusted=Trusted();
  var all=linked.Select(x=>S(x,"network")).Concat(trusted).Distinct().ToList();
  if(all.Count==0 && dropped==null)Hint(box,"None yet. Link a profile to this network above, or trust it.");
  foreach(var name in all){
   var n=name;UndoDrop(box,"Networks",all.IndexOf(n));var link=linked.FirstOrDefault(x=>S(x,"network")==n);bool safe=trusted.Contains(n),here=n==S(state,"network");
   var buttons=Entry(box,n+(link==null?"":"  →  "+S(link,"profile")),(here?"This network. ":"")+(safe?"Trusted. ":"")+(link==null?safe && Value("TrustedOff")=="1"?"The VPN turns off when this PC joins.":"Hopscura leaves the VPN as it is.":"The profile applies when this PC joins."));
   // Without a profile, no longer trusting it is the same as removing it.
   if(link!=null)Named(WordOnly(Btn(buttons,safe?"Stop trusting":"Trust",()=>Trust(n,!safe))),(safe?"Stop trusting ":"Trust ")+n);
   var remove=Btn(buttons,"Remove",()=>Drop("Networks","Removed "+n+(here && link!=null?". Undo can reconnect the VPN.":""),all.IndexOf(n),()=>{
    if(link!=null){linked.Remove(link);Save("Networks",linked);}
    if(safe){trusted.Remove(n);Save("TrustedNetworks",trusted);}
   },"TrustedNetworks"));WordOnly(remove);Named(remove,"Remove "+n);
  }
  UndoDrop(box,"Networks",-1);
 }
 // A trusted network says so beside its name. There is no need for the VPN there, so linking a profile is not the main thing to do.
 void UpdateGuard(){
  if(trust==null)return;
  string network=S(state,"network");bool safe=network!="" && Trusted().Contains(network);
  trust.IsEnabled=network!="";trust.Visibility=safe?Visibility.Collapsed:Visibility.Visible;trustedLabel.Visibility=safe?Visibility.Visible:Visibility.Collapsed;
  if(safe){linkHere.ClearValue(Button.BackgroundProperty);linkHere.ClearValue(Button.ForegroundProperty);}else{linkHere.Background=B("#FF6A33");linkHere.Foreground=B("#171310");}
  // The profile that is linked already, or none until somebody chooses one.
  if(!linkPick.IsEnabled){linkHere.IsEnabled=false;return;}
  string linked=S(Rows(Value("Networks")).FirstOrDefault(x=>S(x,"network")==network),"profile");
  if(linkFor!=network){linkFor=network;linkPick.SelectedItem=Names().FirstOrDefault(n=>Same(n,linked));}
  linkHere.IsEnabled=network!="" && linkPick.SelectedItem!=null && !Same(linkPick.SelectedItem.ToString(),linked);
 }

 // ---- Kill switch
 // Obscura's own "connecting" counts: it is trying to get back.
 // Obscura's service has stopped, for example because it hung while Windows started. Connecting starts it.
 static bool ServiceOff(Map now){return S(now,"service")=="stopped";}
 bool CanConnect {get{return S(state,"state")=="disconnected" || ServiceOff(state);}}
 bool VpnActive {get{return S(state,"state")=="connected" || S(state,"state")=="connecting";}}
 bool Held {get{return S(state,"killSwitch")=="blocking";}}
#if PREVIEW
 static Map SavedKill(){return Parse("{\"on\":true,\"lan\":true}");}
#else
 static Map SavedKill(){return Parse((string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+HK,"KillSwitch","")??"");}
#endif
 TextBlock killAbout,killStatus,killHint;
 CheckBox killLan,killBox;bool killSetting,killAsking;bool? lanWanted;
 bool? killWanted;                                        // What was asked for, until Windows has done it.
 Border killCard;
 string KillText(){
  switch(S(state,"killSwitch")){case "on":return "On";case "blocking":return "Blocking";case "ready":return "Ready";case "off":return "Off";}
  return Yes(SavedKill(),"on")?"On":"Off";
 }
 // What was chosen about printers and other devices. While the kill switch is off, a new choice waits here until it is turned on.
 const string LanChoice="KillLan";
 static bool KeepLan {get{var saved=SavedKill();string waits=Value(LanChoice);return waits!="" && !Yes(saved,"on")?waits!="0":!Equals(Val(saved,"lan"),false);}}
 void KillOn(bool lan){
  if(!Os.Win)return;
  MustBeFree();
  if(!Ask("Turn on the kill switch?\n\nIf the VPN drops, this PC has no internet until it reconnects, you choose Disconnect in Hopscura, or you turn the kill switch off. Restarting Windows also removes the block.","Turn on"))return;
  Send(new Map{{"action","killswitch"},{"mode","on"},{"lan",lan}});
 }
 // From the switch on either page.
 void FlipKill(bool want,bool lan){
  bool was=installing;long last=requested;killWanted=want;killAsking=true;
  Safe(()=>{if(want)KillOn(lan);else KillOff();});
  killAsking=false;if(requested==last && installing==was)killWanted=null;      // A no, or it could not be asked for.
 }
 void KillCard(){
  killOwn=false;if(!Os.Win){OwnKillCard();return;}
  var box=Box(content);
  killBox=Check(box,"Kill switch",false);killBox.FontSize=17;killBox.FontWeight=FontWeights.SemiBold;killBox.Margin=new Thickness(0);
  Explain(killBox,box,"When the VPN connects, Hopscura closes connections that were opened before it, so programs reconnect inside. The kill switch also stops the ones Windows cannot close, such as calls and IPv6.");
  RoutedEventHandler flip=(o,e)=>{if(killSetting)return;FlipKill(killBox.IsChecked==true,killLan.IsChecked==true);UpdateKill();};
  killBox.Checked+=flip;killBox.Unchecked+=flip;
  killAbout=Text(box,"",14,Muted);killAbout.Margin=new Thickness(0,6,60,0);
  Hint(box,"Virtual machines, WSL and devices sharing this PC's connection are not covered.");
  box=LocalCard();
  killLan=Check(box,"Keep printers and other devices on my network working",KeepLan);
  // Windows changes all its filters at once, so nothing is open in between.
  RoutedEventHandler share=(o,e)=>{
   if(killSetting)return;
   bool want=killLan.IsChecked==true;
   if(!Yes(SavedKill(),"on")){Save(LanChoice,want?1:0);UpdateKill();return;}
   Safe(()=>{Send(new Map{{"action","killswitch"},{"mode","on"},{"lan",want}});lanWanted=want;});UpdateKill();
  };
  killLan.Checked+=share;killLan.Unchecked+=share;
  killHint=Text(box,"",13,Muted);killHint.Margin=new Thickness(0,2,60,4);
  ObscuraRow(box,ObscuraRows.Last());
  UpdateKill();
 }
 // Everything about the local network is in one place.
 StackPanel LocalCard(){obscuraBoxes.Clear();var box=Box(content);Text(box,"Local network",17,White,true).Margin=new Thickness(0,0,0,6);return box;}
 static string KillHint(bool on){return on?"Turn this off to let the kill switch block them too.":"With the kill switch off, they always work. Your choice counts once it is on.";}
 // Every second, so a request that is done is not remembered while another page is open.
 void ForgetKill(){if(!killAsking && !installing && !(busy && lastAction=="killswitch")){killWanted=null;lanWanted=null;}if(Value(LanChoice)!="" && Yes(SavedKill(),"on"))Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,LanChoice,"");}
 void UpdateKill(){
  SyncObscura();
  if(!Os.Win){UpdateOwnKill();return;}
  if(killBox==null)return;
  bool on=Yes(SavedKill(),"on");string now=S(state,"killSwitch");
  ForgetKill();
  killSetting=true;killBox.IsChecked=killWanted??on;killLan.IsChecked=lanWanted??KeepLan;killSetting=false;
  killAbout.Foreground=B(now=="blocking" || S(state,"killError")!=""?Amber:Muted);
  killAbout.Text=S(state,"killError")!=""?"Windows did not accept the kill switch, so traffic is not protected. "+S(state,"killError")
   :now=="blocking"?"Blocking now. The VPN is down. Only Obscura can use the internet until it reconnects.":now=="ready"?"Ready. Starts with the next connection. Nothing is blocked now."
   :on?"If the VPN drops, only Obscura can use the internet.":"If the VPN drops, programs keep using your normal connection.";
  killBox.IsEnabled=on || (ready && !busy);killLan.IsEnabled=!on || (ready && !busy);killHint.Text=KillHint(on);
 }
 // Must work when nothing else does: with the helper busy or missing, it asks Windows for approval and runs the tool directly.
 void KillOff(){
  if(preview)return;
  if(!Os.Win){if(Ask("Disconnect the VPN? Programs then use your normal connection.","Disconnect"))Send(new Map{{"action","disconnect"}});return;}
  if(ready && !busy && !installing && !Running() && Now-requested>=2000){Send(new Map{{"action","killswitch"},{"mode","off"}});return;}
  Elevate(new[]{"-KillSwitch","off"},
   ok=>Note(ok?"Kill switch is off.":"The kill switch could not be turned off. Restart Windows to remove the block.",!ok));
 }

 // ---- Questions from the program rules
 string offerShown="",answered="";   // The monitor needs a few seconds to drop an answered question.
 Map Offer {get{var o=Val(state,"offer") as Map;return S(o,"id")=="" || S(o,"id")==answered?null:o;}}
 static string OfferText(Map o){string p=Shown(Called(S(o,"profile")));if(S(o,"profile")=="" && S(o,"city")!="")p="your exit in "+S(o,"city");return Yes(o,"opened")?S(o,"app")+" is open. Switch to "+p+"?":S(o,"app")+" has closed. Switch back to "+p+"?";}
 void Answer(bool yes){
  var o=Offer;if(o==null)return;
  Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,"AppAnswer",S(o,"id")+(yes?" yes":" no"));
  answered=S(o,"id");Note(yes?"Switching…":"Kept your current connection.");
  if(page==0)UpdateOverview();
 }
 void ShowOffer(){
  var o=Offer;if(o==null || Held || S(o,"id")==offerShown)return;
  offerShown=S(o,"id");balloonAnswers=true;
  tray.ShowBalloonTip(10000,"Hopscura",OfferText(o)+" This drops the connection for a few seconds. Click to switch.",System.Windows.Forms.ToolTipIcon.None);
 }
}
