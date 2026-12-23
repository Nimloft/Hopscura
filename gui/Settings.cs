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

// The Settings page.
partial class Desktop {
 void Settings(){
  LookCard();
  var app=Box(content);
  Text(app,"App",17,White,true);Gap(app,5);
  Setting(app,"Start with Windows","Opens in the tray when you sign in.",!preview && StartsWithWindows(),StartWithWindows);
  Setting(app,"Connect when Hopscura starts","Uses the profile you last connected with. Does nothing if the VPN is already on or a rule is in charge.",Value("ConnectOnStart")=="1",on=>Save("ConnectOnStart",on?1:0));
  Setting(app,"Close to tray","Closing the window keeps Hopscura running next to the clock. Choose Exit in the tray menu to quit.",Value("CloseToTray")=="1",on=>Save("CloseToTray",on?1:0));
  Setting(app,"Show the route map","Your country, the relay and the exit on the Overview page. Drawn on this PC. Nothing is looked up.",Value("RouteMap")!="0",on=>Save("RouteMap",on?1:0));
  Setting(app,"Bunny runs while connecting","In the banner and on the route map. Stays still if animation is turned off in Windows. Stream Deck has its own setting.",Value("Bunny")!="0",on=>{Save("Bunny",on?1:0);ReadBunny();});
  Setting(app,"Ask before a new entry server","Finding one disconnects you for a few seconds. Only asks while the kill switch is off.",Value("EntryWarning")!="0",on=>Save("EntryWarning",on?1:0));
  Setting(app,"Check for updates","Asks GitHub once a day and tells you if there is a newer version. Also applies to the Stream Deck plugin.",Value("CheckUpdates")!="0",on=>{
   Save("CheckUpdates",on?1:0);nextUpdateCheck=0;if(!on)Find<Button>("Update").Visibility=Visibility.Collapsed;});
  Setting(app,"Show notifications","Tells you when checks start failing, strict mode disconnects you or your DNS provider stops answering.",Value("Notifications")=="1",on=>Save("Notifications",on?1:0));
  Btn(Line(app),"Open the welcome guide",()=>{step=0;tasks=null;Open(WelcomePage);}).Margin=new Thickness(0,12,0,0);
  ObscuraCard();
  WarningCard();
  ToolCards();
 }
 void Setting(Panel p,string name,string about,bool value,Action<bool> save){
  var box=Check(p,name,value);
  box.Margin=new Thickness(0,9,0,0);
  Text(p,about,13,Muted).Margin=new Thickness(0,2,60,4);
  bool reverting=false;
  // Not Click: assistive tools flip the switch without one.
  RoutedEventHandler changed=(o,e)=>{if(!reverting)Safe(()=>{
   bool on=box.IsChecked==true;
   try{save(on);}catch{reverting=true;box.IsChecked=!on;reverting=false;throw;}
   Note(name+(on?" is on.":" is off."));
  });};
  box.Checked+=changed;box.Unchecked+=changed;
 }
 // One limit for the app and every key: baseline + percent + extra ms. The monitor reads it on its next pass.
 static int Limit(string name,int low,int high,int fallback){int n;return int.TryParse(Value(name),out n) && n>=low && n<=high?n:fallback;}
 void WarningCard(){
  var box=Box(content);
  Text(box,"Slow connection warning",17,White,true);
  Hint(box,"Hopscura checks your connection every 20 seconds. SLOW appears when the last five checks are typically above this limit. LOSS appears when three of the last five fail. Stream Deck keys use the same limit.");
  var row=Add(box,new DockPanel());
  var save=Btn(Line(row),"Save limit",SaveLimit);save.VerticalAlignment=VerticalAlignment.Bottom;save.Margin=new Thickness(0);
  DockPanel.SetDock((UIElement)save.Parent,Dock.Right);
  var fields=Columns(row,2);fields.Margin=new Thickness(0,0,12,0);
  slowPercent=Input(Add(fields,new StackPanel()),"Above your normal latency, %",Limit("SlowPercent",0,300,50).ToString());
  slowExtra=Input(Add(fields,new StackPanel()),"Plus, ms",Limit("SlowExtraMs",5,500,20).ToString());
  slowPercent.MaxLength=slowExtra.MaxLength=3;
  limitExample=Text(box,"",13,Muted);limitExample.Margin=new Thickness(0,10,0,0);
  slowPercent.TextChanged+=(o,e)=>ShowLimit();slowExtra.TextChanged+=(o,e)=>ShowLimit();ShowLimit();
 }
 bool ReadLimit(out int percent,out int extra){
  extra=0;
  return int.TryParse(slowPercent.Text.Trim(),out percent) && int.TryParse(slowExtra.Text.Trim(),out extra) && percent>=0 && percent<=300 && extra>=5 && extra<=500;
 }
 void ShowLimit(){
  int percent,extra;
  if(!ReadLimit(out percent,out extra)){limitExample.Text="Use 0 to 300 % and 5 to 500 ms.";limitExample.Foreground=B(Amber);return;}
  bool live=Val(state,"baseline")!=null;long from=live?Num(state,"baseline"):30;
  limitExample.Text=(live?"Your normal latency is ":"For example, if your normal latency is ")+from+" ms, SLOW appears above "+Math.Round(from*(1+percent/100.0)+extra)+" ms.";
  limitExample.Foreground=B(Muted);
 }
 void SaveLimit(){
  int percent,extra;
  if(!ReadLimit(out percent,out extra))throw new Exception("Use 0 to 300 % and 5 to 500 ms.");
  Save("SlowPercent",percent);Save("SlowExtraMs",extra);Note("Saved the warning limit.");
 }
}
