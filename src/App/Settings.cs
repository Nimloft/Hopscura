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

// Settings → App. The other tabs are in Obscura.cs and Tools.cs.
partial class Desktop {
 TextBlock versionText;
 const int ObscuraPage=12,BackupPage=13;
 void Settings(){
  var both=Pair(content);var left=Add(both,new StackPanel());var right=Add(both,new StackPanel());
  var app=Box(left);
  Text(app,"Starting up",17,White,true);Gap(app,5);
  Setting(app,(Os.Win?"Start with Windows":"Start when you sign in"),(Os.Win?"Opens in the tray when you sign in.":"Opens in the tray."),!preview && StartsWithWindows(),StartWithWindows);
  Setting(app,"Connect when Hopscura starts","Uses the last profile, unless the VPN is on or a rule is in charge.",Value("ConnectOnStart")=="1",on=>Save("ConnectOnStart",on?1:0));
  Setting(app,"Close to tray","Closing the window keeps Hopscura running. Quit from the tray menu.",Value("CloseToTray")=="1",on=>Save("CloseToTray",on?1:0));
  app=Box(left);Text(app,"Notifications and timeline",17,White,true);Gap(app,5);
  Setting(app,"Show notifications","For drops, failed checks, strict mode and DNS problems. Kill switch warnings and the end of a pause always appear.",Value("Notifications")=="1",on=>Save("Notifications",on?1:0));
  Setting(app,"Keep a timeline","What happened to your connection. Only on this PC, without network, program or profile names.",Value("Timeline")!="0",on=>Save("Timeline",on?1:0));
  ShortcutCard(left);
  LookCard(right);
  app=Box(right);Text(app,"Updates",17,White,true);Gap(app,5);
  Setting(app,"Check for updates","Asks GitHub once a day.",Value("CheckUpdates")!="0",on=>{
   Save("CheckUpdates",on?1:0);nextUpdateCheck=0;if(!on)Find<Button>("Update").Visibility=Visibility.Collapsed;});
  // The version and what the last check said on the left, in line with the rest. The buttons end where the switches do.
  var ask=Item(app);var does=Line(ask);DockPanel.SetDock(does,Dock.Right);does.VerticalAlignment=VerticalAlignment.Center;
  WordOnly(Btn(does,"nimloft.com",()=>Browse("https://nimloft.com/")),true).Margin=new Thickness(0,0,6,0);
  updateNow=Named(Btn(does,"Check now",CheckNow1),"Check for updates now");updateNow.Margin=new Thickness(0);
  var has=Add(ask,new StackPanel{VerticalAlignment=VerticalAlignment.Center});versionText=Text(has,"Hopscura "+OwnVersion,15,White);updateText=Text(has,"",13,Muted);updateText.Margin=new Thickness(0,2,12,0);ShowUpdateSays();
  WarningCard(right);
 }
 Button updateNow;TextBlock updateText;
 void ShowUpdateSays(){updateText.Text=updateSays==""?"The version you have.":updateSays;updateNow.IsEnabled=!checkingUpdate;}
 void Setting(Panel p,string name,string about,bool value,Action<bool> save,string more=""){
  var box=Check(p,name,value);
  box.Margin=new Thickness(0,9,0,0);
  if(more!="")Explain(box,p,more);                       // Behind an "i"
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
 // One limit for the app and every key. The monitor reads it on its next pass.
 void WarningCard(Panel to){
  var box=Box(to);
  Title(box,box,"Slow connection warning","Hopscura checks your connection every 20 seconds. It warns you when the last five checks are typically slower than the limit, or when three of them fail. Stream Deck keys use the same limit, and show SLOW or LOSS.");Gap(box,10);
  slowLevel=Named(Choice(box,SlowLimit.Names,SlowLimit.Level(Value("SlowPercent"),Value("SlowExtraMs"))),"Slow connection warning");
  limitExample=Text(box,"",13,Muted);limitExample.Margin=new Thickness(0,10,0,0);
  slowLevel.SelectionChanged+=(o,e)=>Safe(()=>{var l=SlowLimit.Levels[slowLevel.SelectedIndex];Save("SlowPercent",l[0]);Save("SlowExtraMs",l[1]);ShowLimit();});ShowLimit();
 }
 void ShowLimit(){
  var l=SlowLimit.Levels[slowLevel.SelectedIndex];bool live=Val(state,"baseline")!=null;long from=live?Num(state,"baseline"):30;
  limitExample.Text=(live?"Your normal latency is ":"For example, if your normal latency is ")+from+(live?" ms, so":" ms,")+" you get a warning above "+Math.Round(from*(1+l[0]/100.0)+l[1])+" ms.";
 }
}
