using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The timeline: when and why the connection changed. The helper writes one line per event (Event in src/Engine/Engine.cs).
partial class Desktop {
 const int ActivityPage=10;
 DateTime activityFrom;int activityKind;
 // How many more with each press of Show more. All of them at once made the page slow to open.
 const int ActivityStep=40;
 static readonly string[] ActivityKinds={"Everything","Problems only","Connections","Drops and slow connections","DNS","Kill switch","Obscura settings"};
 // The events of each kind. The first two go by something else.
 static readonly string[] ActivityEvents={"","","connected entry disconnected cancelled drop back on off moved strict","drop back slow loss","dns","killswitch blocking","obscura"};
 static bool OfKind(Map e,int kind){var words=Tell(e);return words!=null && (kind==0 || (kind==1?words[0]=="look":ActivityEvents[kind].Split(' ').Contains(S(e,"k"))));}
 string EventFile {get{return F("events.ndjson");}}
 // Newest first. Lines that cannot be read are skipped.
 static List<Map> ReadEvents(IEnumerable<string> lines){return lines.Reverse().Take(500).Select(Parse).Where(e=>Num(e,"t")>0 && S(e,"k")!="").ToList();}
 List<Map> Events(){
#if PREVIEW
  if(preview){
   long day=new DateTimeOffset(DateTime.Today.AddHours(18.4)).ToUnixTimeMilliseconds();int i=0;
   return ReadEvents(new[]{
    "{\"k\":\"rotate\"}|1500","{\"k\":\"connected\",\"why\":\"guard\",\"server\":\"be-bru-wg-101\",\"city\":\"Brussels\"}|1460","{\"k\":\"disconnected\",\"why\":\"deck\"}|1390",
    "{\"k\":\"connected\",\"why\":\"schedule\",\"about\":\"08:30\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\"}|594","{\"k\":\"dns\",\"why\":\"app\",\"text\":\"DNS set to Control D Free: Hagezi Normal\"}|512",
    "{\"k\":\"entry\",\"why\":\"app\",\"server\":\"BRU-001\",\"city\":\"Brussels\"}|300","{\"k\":\"drop\",\"server\":\"nl-ams-wg-006\"}|260","{\"k\":\"blocking\"}|260","{\"k\":\"back\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\"}|259",
    "{\"k\":\"slow\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\",\"ms\":82}|95","{\"k\":\"connected\",\"why\":\"rotate\",\"about\":\"4\",\"server\":\"nl-ams-wg-101\",\"city\":\"Amsterdam\"}|61",
    "{\"k\":\"connected\",\"why\":\"program\",\"server\":\"be-bru-wg-103\",\"city\":\"Brussels\"}|12"}
    .Select(x=>x.Split('|')).Select(x=>x[0].Replace("}",",\"t\":"+(day-long.Parse(x[1])*60000+i++)+"}")));
  }
#endif
  try{using(var s=new FileStream(EventFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var r=new StreamReader(s))return ReadEvents(r.ReadToEnd().Split('\n'));}
  catch(IOException){return new List<Map>();}
 }
 static string Why(Map e){
  string about=S(e,"about");
  switch(S(e,"why")){
   case "app":return "From the app";
   case "deck":return "From Stream Deck";
   // No names: the timeline does not keep which network or program it was.
   case "network":return "This PC joined a linked network";
   case "guard":return "This PC was on a network you do not trust";
   case "trusted":return "This PC joined a network you trust";
   case "program":return "A program with its own profile opened";
   case "programend":return "A program with its own profile closed";
   case "schedule":return "Scheduled for "+about;
   case "rotate":return "Changes exit every "+(about=="1"?"hour":about+" hours");
   case "start":return "Hopscura started";
   case "pause":return "A pause ended";
   case "slow":return "The connection stayed slow";
   case "auto":return "Automatic";
  }
  return "";
 }
 // Level (ok, look, info), title and detail. Null for a kind this version does not know.
 static string[] Tell(Map e){
  string server=S(e,"server"),city=S(e,"city",server),text=S(e,"text"),note=S(e,"note");
  Func<string,string,string> and=(a,b)=>a==""?b:b==""?a:a+"  ·  "+b;
  switch(S(e,"k")){
   case "connected":return new[]{note==""?"ok":"look","Connected to "+city,and(and(Why(e),server),note)};
   case "entry":return new[]{note==""?"ok":"look","Changed entry to "+city,and(and(Why(e),server),note)};
   case "disconnected":return new[]{"info",Num(e,"minutes")>0?"Paused for "+PauseTime((int)Num(e,"minutes")):"Disconnected",Why(e)};
   case "cancelled":return new[]{"info","Cancelled",and(Why(e),Yes(e,"kept")?"Your previous connection was kept":Yes(e,"moved")?"Obscura chose another exit":"")};
   case "error":return new[]{"look","Could not finish",and(Why(e),text)};
   case "dns":return new[]{"info",text==""?"DNS changed":text,Why(e)};
   case "killswitch":return new[]{"info",text==""?"Kill switch changed":text,Why(e)};
   case "obscura":return new[]{"info",text==""?"Obscura setting changed":text,Why(e)};
   case "drop":return new[]{"look","The VPN dropped",and(server,"Obscura started reconnecting")};
   case "back":return new[]{"ok","Back on the VPN through "+city,server};
   case "on":return new[]{"ok","Connected to "+city,and("Outside Hopscura, such as in the Obscura app",server)};
   case "off":return new[]{"look","Disconnected","Outside Hopscura, such as in the Obscura app"};
   case "moved":return new[]{"info","Moved to "+city,and("Outside Hopscura, such as in the Obscura app",server)};
   case "strict":return new[]{"look","Disconnected by strict mode",text};
   case "blocking":return new[]{"look","The kill switch blocked the internet","It waits until the VPN is back"};
   case "slow":return new[]{"look","The connection became slow",and(server,Val(e,"ms")==null?"":"Typically "+Ms(e,"ms"))};
   case "loss":return new[]{"look","The connection was losing data",and(server,S(e,"failed")==""?"":S(e,"failed")+" of the last "+S(e,"of")+" checks failed")};
  }
  return null;
 }
 static string DayName(DateTime d){return d.Date==DateTime.Today?"Today":d.Date==DateTime.Today.AddDays(-1)?"Yesterday":d.ToString("dddd d MMMM");}
 // Latency on top, then what happened, then the longer view.
 void ActivityView(){
  LoadPlaces();weekLook=hourLook=reachLook=null;historyEmpty=RouteData().Count==0;
  LatencyCard();TimelineCard();
  weekHost=Add(content,new StackPanel());if(!historyEmpty)RouteCards();
  var clear=Line(content);
  if(File.Exists(EventFile) || preview)Btn(clear,"Clear timeline",()=>{if(Ask("Clear the timeline? It cannot be undone.","Clear",true)){File.Delete(EventFile);Open(ActivityPage);}});
  if(!historyEmpty)Btn(clear,"Clear route data",ClearRoutes);
  UpdateHistory();
 }
 // The first few, so what is under them is not far away.
 const int FirstEvents=8;StackPanel eventList;int eventsShown;
 void TimelineCard(){
  var box=Box(content);var head=Add(box,new DockPanel());var right=Line(head);DockPanel.SetDock(right,Dock.Right);
  var kinds=Named(Choice(right,ActivityKinds,activityKind),"Show");kinds.MinWidth=165;
  kinds.SelectionChanged+=(o,e)=>{activityKind=kinds.SelectedIndex;eventsShown=FirstEvents;FillEvents();Reveal((Border)box.Parent);};
  Text(head,"Timeline",17,White,true).VerticalAlignment=VerticalAlignment.Center;
  eventList=Add(box,new StackPanel());eventsShown=FirstEvents;FillEvents();
 }
 // In place, so the rest of the page stays where it is.
 void FillEvents(){
  try{activityFrom=File.GetLastWriteTimeUtc(EventFile);}catch(IOException){}
  eventList.Children.Clear();var all=Events().Where(e=>OfKind(e,activityKind)).ToList();
  if(all.Count==0){
   Hint(eventList,Value("Timeline")=="0"?"The timeline is off. Turn it on under "+PathOf(6)+".":activityKind==1?"No problems. Drops, warnings and failed connections appear here.":activityKind>1?"Nothing of this kind. Choose Everything to see the rest.":"Nothing yet. Connections, drops, DNS changes and what caused them appear here.");return;
  }
  var list=Add(eventList,new StackPanel());DateTime day=DateTime.MinValue;int shown=0;
  Action<int> upTo=most=>{
   foreach(var item in all.Skip(shown).Take(most-shown)){
    var e=new{When=DateTimeOffset.FromUnixTimeMilliseconds(Num(item,"t")).LocalDateTime,Words=Tell(item)};
    if(e.When.Date!=day){day=e.When.Date;Text(list,DayName(day),13,Muted,true).Margin=new Thickness(0,shown==0 && list.Children.Count==0?8:14,0,4);}
    var row=Add(list,new DockPanel{Margin=new Thickness(0,4,0,4)});
    var time=Mono(row,e.When.ToString("HH:mm"));time.Width=52;time.VerticalAlignment=VerticalAlignment.Center;
    Add(row,new Ellipse{Width=9,Height=9,Fill=B(e.Words[0]=="ok"?Good:e.Words[0]=="look"?Amber:"#8A847C"),Margin=new Thickness(2,1,14,0),VerticalAlignment=VerticalAlignment.Center});
    // All of it is in the tip where the window is too narrow for it.
    var what=Small(Text(row,e.Words[1],14,White,true));DockPanel.SetDock(what,Dock.Left);
    var more1=Small(Text(row,e.Words[2],13,Muted));more1.Margin=new Thickness(14,1,0,0);
    row.Background=Brushes.Transparent;row.ToolTip=e.Words[1]+(e.Words[2]==""?"":"\n"+e.Words[2]);
   }
   shown=eventsShown=Math.Max(shown,most);
  };
  upTo(eventsShown);
  if(all.Count>shown){
   var line=Line(eventList);line.HorizontalAlignment=HorizontalAlignment.Center;line.Margin=new Thickness(0,10,0,0);
   Btn(line,"Show more",()=>{upTo(shown+ActivityStep);if(shown>=all.Count)line.Visibility=Visibility.Collapsed;}).Margin=new Thickness(0);
  }
 }
 void UpdateActivity(){
  DateTime now;try{now=File.GetLastWriteTimeUtc(EventFile);}catch(IOException){return;}
  if(now!=activityFrom)FillEvents();
 }
}
