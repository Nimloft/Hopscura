using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The weekly summary, exits by time of day, and the moving parts of the Overview.
partial class Desktop {
 static double Real(Map m,string k){double n;return double.TryParse(Convert.ToString(Val(m,k),CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out n)?n:0;}
 static string Span(double seconds){int min=(int)(seconds/60);return min<60?min+" min":min/60+" h "+(min%60>0?min%60+" min":"");}
 // Seven days ending today. Days without data are kept, so the bars line up.
 static List<Map> LastDays(List<Map> days,DateTime today){
  return Enumerable.Range(0,7).Select(i=>today.AddDays(i-6).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)).Select(d=>days.FirstOrDefault(x=>S(x,"d")==d)??new Map{{"d",d}}).ToList();
 }
 static KeyValuePair<string,double>[] TopExits(List<Map> days){
  return days.SelectMany(d=>Val(d,"exits") as Map??new Map()).GroupBy(e=>e.Key).Select(g=>new KeyValuePair<string,double>(g.Key,g.Sum(e=>Real(new Map{{"v",e.Value}},"v")))).Where(e=>e.Value>=60).OrderByDescending(e=>e.Value).Take(3).ToArray();
 }
 void WeekCard(Panel p){
  var days=LastDays(Rows(Value("Days")),DateTime.Today);
  double up=days.Sum(d=>Real(d,"up")),off=days.Sum(d=>Real(d,"off")),n=days.Sum(d=>Real(d,"n")),fail=days.Sum(d=>Real(d,"fail"));
  if(up+off<60)return;
  var box=Box(p);
  Text(box,"Last 7 days",17,White,true);
  Hint(box,"Counted "+("while this app was open")+", and kept only on this PC.");Gap(box,10);
  var facts=Columns(box,4);
  Metric(facts,"\U000F10E0","Time on the VPN").Text=Span(up)+" ("+Math.Floor(100*up/(up+off))+"%)";
  Metric(facts,"\U000F0EC4","Average latency").Text=n==0?"—":Math.Round(days.Sum(d=>Real(d,"ms"))/n)+" ms";
  Metric(facts,"\U000F04E8","Drops").Text=days.Sum(d=>Real(d,"drops")).ToString("0");
  Metric(facts,"\U000F01C0","Failed checks").Text=n+fail==0?"—":(100*fail/(n+fail)).ToString("0.#")+"%";
  foreach(var m in facts.Children.OfType<StackPanel>())((TextBlock)m.Children[m.Children.Count-1]).FontSize=16;
  Gap(box,16);
  var bars=Columns(box,7);bars.Gap=8;double most=Math.Max(3600,days.Max(d=>Real(d,"up")+Real(d,"off")));
  foreach(var d in days){
   double on=Real(d,"up"),without=Real(d,"off");var when=DateTime.ParseExact(S(d,"d"),"yyyy-MM-dd",CultureInfo.InvariantCulture);
   var col=Add(bars,new StackPanel{Background=Brushes.Transparent,ToolTip=when.ToString("dddd d MMMM")+"\nOn the VPN: "+Span(on)+"\nNot on the VPN: "+Span(without)});
   var stack=Add(col,new Grid{Height=64});
   var both=Add(stack,new StackPanel{VerticalAlignment=VerticalAlignment.Bottom});
   if(without>0)Add(both,new Border{Height=Math.Max(2,60*without/most),Background=B("#4B484C"),CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,0,2)});
   if(on>0)Add(both,new Border{Height=Math.Max(2,60*on/most),Background=B(Accent),CornerRadius=new CornerRadius(2)});
   Text(col,when==DateTime.Today?"Today":when.ToString("ddd"),12,Muted).HorizontalAlignment=HorizontalAlignment.Center;
   ((FrameworkElement)col.Children[1]).Margin=new Thickness(0,5,0,0);
  }
  var key=Line(box);key.Margin=new Thickness(0,8,0,0);
  foreach(var k in new[]{Accent+"|On the VPN","#4B484C|Not on the VPN"}){Add(key,new Border{Width=10,Height=10,CornerRadius=new CornerRadius(2),Background=B(k.Split('|')[0]),Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center});Text(key,k.Split('|')[1],12,Muted).Margin=new Thickness(0,0,18,0);}
  var top=TopExits(days);
  if(top.Length>0){Label(box,"Most used exits");foreach(var e in top){var line=Add(box,new DockPanel{Margin=new Thickness(0,2,0,2)});var time=Text(line,Span(e.Value),13,White);DockPanel.SetDock(time,Dock.Right);Text(line,ExitName(e.Key,top.Select(x=>x.Key)),13,White).ToolTip=e.Key;}}
 }

 static readonly string[] Parts={"00–04","04–08","08–12","12–16","16–20","20–24"};
 // Rows of exits with six four-hour averages. The engine uses the same 15 readings before it trusts a block.
 static List<KeyValuePair<string,Map[]>> ByHour(List<Map> hours){
  return hours.Where(h=>Real(h,"n")>=15 && Real(h,"b")>=0 && Real(h,"b")<=5).GroupBy(h=>S(h,"x")).OrderByDescending(g=>g.Sum(h=>Real(h,"n"))).Take(8)
   .Select(g=>new KeyValuePair<string,Map[]>(g.Key,Enumerable.Range(0,6).Select(b=>g.FirstOrDefault(h=>Real(h,"b")==b)).ToArray())).ToList();
 }
 static bool SlowPart(Map[] parts,int b){
  var rest=parts.Where((p,i)=>p!=null && i!=b).ToArray();if(parts[b]==null || rest.Length==0)return false;
  return Real(parts[b],"ms")>1.3*rest.Sum(p=>Real(p,"n")*Real(p,"ms"))/rest.Sum(p=>Real(p,"n"))+10;
 }
 void HourCard(){
  var fold=Group(content,"Exits by time of day",()=>Value("HourRanking")!="0"?"Used when choosing an exit":"Not used when choosing an exit");var box=fold.Body;
  Setting(box,"Use this when choosing an exit","Prefers exits that do well at the current time. Amber marks a time when an exit is clearly slower than usual.",Value("HourRanking")!="0",on=>Save("HourRanking",on?1:0));
  Gap(box,8);
  hourRows=Add(box,new StackPanel());hourLook=null;
 }
 void FillHours(){
  string look=Value("ExitHours");if(look==hourLook)return;
  hourLook=look;var box=hourRows;box.Children.Clear();var rows=ByHour(Rows(look));
  if(rows.Count==0){Hint(box,"Appears after about five minutes on an exit. It takes a few days to be useful.");return;}
  Action<string,string,string[],Func<int,string>,bool> row=(name,server,cells,color,heading)=>{
   var g=Add(box,new Grid{Margin=new Thickness(0,6,0,6)});
   for(int i=0;i<7;i++){
    g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==0?2:1,GridUnitType.Star)});
    var t=Text(g,i==0?name:cells[i-1],heading?12:13,i==0?(heading?Muted:White):color(i-1),heading);Grid.SetColumn(t,i);if(i==0)t.ToolTip=server;
   }
   Add(box,new Border{Height=1,Background=B("#333335")});
  };
  row("Exit",null,Parts,i=>Muted,true);
  foreach(var item in rows){var p=item.Value;row(ExitName(item.Key,rows.Select(x=>x.Key)),item.Key,p.Select(x=>x==null?"—":Math.Round(Real(x,"ms"))+" ms").ToArray(),i=>p[i]==null?Muted:SlowPart(p,i)?Amber:White,false);}
 }

 // ---- Route map
 RouteMap map;
 HareRun hareRun;
 Border mapCard,mapSpot;Grid hops,hopArrow;ColumnDefinition hopMiddle;
 // Between the two servers when there is room for it, in place of the arrow. Otherwise in a card at the bottom.
 void PlaceMap(){
  if(hopMiddle==null)return;
  double wide=hops.Bounds.Width;bool shown=map!=null && map.Drawn,between=shown && wide>=680;
  hopMiddle.Width=new GridLength(between?Math.Min(400,wide-480):104);
  hopArrow.Visibility=between?Visibility.Collapsed:Visibility.Visible;mapSpot.Visibility=between?Visibility.Visible:Visibility.Collapsed;
  if(map==null)return;
  var to=between?mapSpot:mapCard;
  if(map.Parent!=to){((Border)map.Parent).Child=null;map.Height=between?112:172;to.Child=map;}
  mapCard.Visibility=shown && !between && routeCard.Visibility==Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
 }
 Dictionary<string,RouteMap.Place> cities;
 Dictionary<string,string> relayCity=new Dictionary<string,string>();
#if !PREVIEW
 DateTime citiesFrom;
#endif
 void LoadPlaces(){
#if PREVIEW
  cities=RouteMap.Cities(SampleCities);relayCity["BRU-001"]="be-bru";
#else
  try{
   string file=Path.Combine(dir,"catalog","mullvad.json");var time=File.GetLastWriteTimeUtc(file);
   if(cities!=null && time==citiesFrom)return;
   cities=RouteMap.Cities(File.ReadAllText(file));citiesFrom=time;relayCity.Clear();
   foreach(var r in Rows(File.ReadAllText(Path.Combine(dir,"catalog","relays.json"))))relayCity[S(r,"id")]=S(r,"country_code")+"-"+S(r,"city_code");
  }catch(IOException){}catch(UnauthorizedAccessException){}
#endif
  if(cities==null)cities=new Dictionary<string,RouteMap.Place>();
 }
 static string HomeCode(){
#if PREVIEW
  return "GB";
#else
  return ((string)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\International\Geo","Name","")??"").ToUpperInvariant();
#endif
 }
 RouteMap.Place PlaceOf(string key){RouteMap.Place p;return key!=null && cities.TryGetValue(key,out p)?p:null;}
 bool Hopping {get{return (busy && !Quiet && !disconnecting && !cancelling) || S(state,"state")=="connecting";}}
 void UpdateMap(){
  if(map==null)return;
  LoadPlaces();
  bool on=S(state,"state")=="connected",hop=Hopping;
  string server=hop && S(Stage(),"server")!=""?S(Stage(),"server"):S(state,"server");
  var m=Regex.Match(server,@"^([a-z]{2}-[a-z]{3})-");string first;
  relayCity.TryGetValue(on && !hop?S(state,"relay"):"",out first);
  map.Show(RouteMap.Country(cities,HomeCode()),PlaceOf(first),m.Success?PlaceOf(m.Groups[1].Value):null);
  PlaceMap();
 }

 // ---- The hare. Runs at the same eight frames a second as the keys, and only while there is something to see.
 bool bunny=true;
 int beat;
 DispatcherTimer hareTimer;
 void ReadBunny(){bunny=Value("Bunny")!="0" && SystemParameters.ClientAreaAnimation;}
 void UpdateHare(){
  bool go=bunny && Hopping && page==0 && window.IsVisible && window.WindowState!=WindowState.Minimized;
  if(hareTimer==null){hareTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(125)};hareTimer.Tick+=(o,e)=>{beat=(beat+1)%(Hare.Beats*Hare.HopBeats);ShowBeat(beat);};}
  if(go!=hareTimer.IsEnabled){hareTimer.IsEnabled=go;if(!go)ShowBeat(-1);else beat=0;}
 }
 void ShowBeat(int b){if(hareRun!=null)hareRun.Beat=b;if(map!=null)map.Beat=b;}
}
