using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Pausing the VPN: off for a while, and then on again by itself. The helper keeps the time and how to get back (Resume in src/Engine/Automation.cs).
partial class Desktop {
 const string StayOffTitle="Stay disconnected",PauseAbout="Programs use your normal connection until then, also with the kill switch on. Hopscura connects again by itself while it is open, also in the tray.";
 static readonly int[] PauseTimes={5,15,30,60};
 static string PauseTime(int minutes){return minutes==60?"1 hour":minutes+" minutes";}
 // When the pause ends, in milliseconds. 0 without one. What Obscura does itself meanwhile comes first.
 long PausedTill {get{return S(state,"state")=="disconnected" || ServiceOff(state)?Num(state,"pausedUntil"):0;}}
 bool Paused {get{return PausedTill>0;}}
 string PauseEnds(){return PausedTill<=Now?"Reconnects in a moment":"Reconnects at "+DateTimeOffset.FromUnixTimeMilliseconds(PausedTill).LocalDateTime.ToString("HH:mm");}
 void PauseVpn(int minutes){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  Send(new Map{{"action","disconnect"},{"minutes",minutes}});
 }
 void StayOff(){
  using(var key=Registry.CurrentUser.OpenSubKey(HK,true))if(key!=null)key.DeleteValue("VpnPause",false);
  state.Remove("pausedUntil");Note("The VPN stays off until you connect.");if(Seen)UpdatePage();UpdateMini();UpdateTray();
 }
 Map PauseJob(){return Paused && !picked?Val(Parse(Value("VpnPause")),"job") as Map:null;}
 // What Connect will use: during a pause, the profile to go back to.
 Map NextRules(){string name=Called(S(PauseJob(),"profile"));return name!="" && All().Contains(name)?RulesOf(name):ChosenRules();}
 // The city of the exit to go back to, when it was one the person chose.
 string NextExit(){var job=PauseJob();if(S(job,"action")!="connectExit")return "";var x=ExitServers().FirstOrDefault(e=>e.Id==S(job,"exit"));return x==null?"Your earlier exit":x.City;}
 // Connect, from everywhere. During a pause it goes back to what was in use, unless another profile was chosen since.
 void ConnectNow(){
  var job=PauseJob();
  if(job!=null && S(job,"action")=="connectExit"){job.Remove("why");Send(job);return;}
  string name=job==null?"":Called(S(job,"profile"));
  Connect(name!="" && All().Contains(name)?name:LastProfile(),false,false);
 }
 Button pauseGo;
 void PauseButton(Panel p){
  pauseGo=Btn(p,"",PauseMenu);Rounded(pauseGo,46);pauseGo.Width=46;pauseGo.MinWidth=46;pauseGo.Padding=new Thickness(0);pauseGo.Margin=new Thickness(0,0,8,0);
  var bars=new StackPanel{Orientation=Orientation.Horizontal,IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
  foreach(int left in new[]{0,5})Add(bars,new Border{Width=4,Height=15,CornerRadius=new CornerRadius(1),Background=B(White),Margin=new Thickness(left,0,0,0)});
  pauseGo.Content=bars;
 }
 void UpdatePause(bool on){
  bool shown=!busy && !Held && ready && (on || Paused);pauseGo.Visibility=shown?Visibility.Visible:Visibility.Collapsed;
  string says=Paused?"Options for the pause":"Pause the VPN";if(AutomationProperties.GetName(pauseGo)!=says){Named(pauseGo,says);pauseGo.ToolTip=says;}
 }
 void PauseMenu(){
  if(Paused)Pop(pauseGo,new[]{"The VPN is paused. "+PauseEnds()+"."},new Act(StayOffTitle,StayOff,"Ends the pause without connecting."));
  else Pop(pauseGo,new[]{"Pause the VPN",PauseAbout},PauseTimes.Select(n=>new Act("For "+PauseTime(n),()=>PauseVpn(n))).ToArray());
 }
 // Nothing connects again once Hopscura has gone.
 bool MayQuit(){return !Paused || Ask("Quit during the pause? Hopscura connects the VPN again only while it is open, also in the tray. You stay disconnected until you open it.","Quit");}
}
