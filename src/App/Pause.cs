using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Pausing the VPN: off for a while, and then on again by itself. The helper keeps the time and how to get back (Resume in src/Engine/Automation.cs).
partial class Desktop {
 const string StayOffTitle="Stay disconnected",PauseAbout="Programs use your normal connection until then, also with the kill switch on. Hopscura connects again by itself while it is open, also in the tray.";
 static readonly int[] PauseTimes={5,15,30,60};
 const int AddTime=15,MostPause=1440;const string OwnTitle="Another length…",AddTitle="Add 15 minutes",PauseSays="Enter 1 minute to 24 hours, such as 45, 2h or 1:30.",PauseHint="Up to 24 hours. A number alone is minutes.",PauseExample="45, 2h or 1:30";
 static string PauseTime(int minutes){
  int h=minutes/60,m=minutes%60;string hours=h==0?"":h==1?"1 hour":h+" hours",rest=m==0?"":m==1?"1 minute":m+" minutes";return hours+(hours!="" && rest!=""?" ":"")+rest;
 }
 // "45", "45 min", "2h", "1.5 hours", "1h 30m" or "1:30". A number alone is minutes.
 static int PauseLength(string text){
  text=Regex.Replace(text.Trim().ToLowerInvariant(),@"\s+","").Replace(',','.');
  var clock=Regex.Match(text,@"\A([0-9]{1,2}):([0-5][0-9])\z");var words=Regex.Match(text,@"\A(?:([0-9]{1,2}(?:\.[0-9]{1,2})?)(?:h|hr|hrs|hour|hours))?(?:([0-9]{1,4})(?:m|min|mins|minute|minutes)?)?\z");double minutes=0;
  if(clock.Success)minutes=60*int.Parse(clock.Groups[1].Value)+int.Parse(clock.Groups[2].Value);
  else if(text!="" && words.Success)minutes=(words.Groups[1].Success?60*double.Parse(words.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture):0)+(words.Groups[2].Success?int.Parse(words.Groups[2].Value):0);
  int whole=(int)Math.Round(minutes);if(whole<1 || whole>MostPause)throw new Exception(PauseSays);return whole;
 }
 // When the pause ends, in milliseconds. 0 without one. What Obscura does itself meanwhile comes first.
 long PausedTill {get{return S(state,"state")=="disconnected" || ServiceOff(state)?Num(state,"pausedUntil"):0;}}
 bool Paused {get{return PausedTill>0;}}
 // Pausing for the sign-in page of a Wi-Fi network ends by itself (Look in src/Engine/Automation.cs).
 bool SigningIn {get{return Paused && Yes(Parse(Value("VpnPause")),"signin");}}
 string PauseEnds(){return PausedTill<=Now?"Reconnects in a moment":(SigningIn?"Reconnects once you have signed in, or at ":"Reconnects at ")+DateTimeOffset.FromUnixTimeMilliseconds(PausedTill).LocalDateTime.ToString("HH:mm");}
 // The same in large on Overview, where how long it takes matters most.
 string PauseLeft(){
  long left=PausedTill-Now;if(left<=0 || SigningIn)return PauseEnds();
  return "Comes back in "+PauseTime((int)Math.Ceiling(left/60000.0))+", at "+DateTimeOffset.FromUnixTimeMilliseconds(PausedTill).LocalDateTime.ToString("HH:mm");
 }
 void PauseVpn(int minutes){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  Send(new Map{{"action","disconnect"},{"minutes",minutes}});
 }
 void PauseOwn(){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  string typed=AskText("Pause for how long?",PauseHint,"","Pause",t=>PauseLength(t),PauseExample);if(typed!=null)PauseVpn(PauseLength(typed));
 }
 // Only the time moves. What to go back to stays.
 void PauseLonger(){
  var x=Parse(Value("VpnPause"));long until=Num(x,"until"),to=until+AddTime*60000;
  if(!Paused || until<=Now)throw new Exception("The pause is over.");
  if(to>Now+MostPause*60000L)throw new Exception("A pause can last up to 24 hours.");
  x["until"]=to;Save("VpnPause",x);state["pausedUntil"]=to;pauseLong=0;Note(PauseEnds()+".");if(Seen)UpdatePage();UpdateMini();UpdateTray();
 }
 void Tip(string title,string text){
  balloonAnswers=false;tray.ShowBalloonTip(8000,title,text,Forms.ToolTipIcon.Info);
 }
 // A minute before the end, once. Programs are about to lose their connections, and there is still time for more.
 long pauseLong;
 void PauseSoon(){
  long till=PausedTill;
  if(till-Now>60000){pauseLong=till;return;}
  if(till==0 || till<=Now || pauseLong!=till){if(till==0)pauseLong=0;return;}
  pauseLong=0;Tip("The VPN comes back in a minute","Your pause is ending. Click for options, such as 15 more minutes.");
 }
 // What happened by itself, such as on a trusted network. Not what is from before this start.
 long toldAt=-1;
 void TellDone(){
  long at=Num(state,"toldAt");if(at==toldAt)return;bool fresh=toldAt>=0?at>toldAt:Now-at<20000;toldAt=at;
  if(!fresh || at==0 || S(state,"told")!="trusted" || Value("Notifications")!="1")return;
  Tip("The VPN is off","You trust this network. Click to open Hopscura.");
 }

 // ---- Wi-Fi that wants you to sign in on a web page
 const string SignTitle="Sign in to this Wi-Fi";const int SignTime=10;
 // The system's own test page. A network that wants you to sign in shows its page instead.
 static readonly string SignPage=Os.Win?"http://www.msftconnecttest.com/redirect":"http://nmcheck.gnome.org/";
 string signHidden="",signTold="";bool signOpens;
 string SignIn {get{string s=S(state,"signIn");return Held && s=="" || signHidden!="" && signHidden==S(state,"network")?"":s;}}
 string SignText(){return SignIn=="yes"?"This Wi-Fi wants you to sign in on a web page first.":"Obscura cannot get through. This Wi-Fi may want you to sign in on a web page first.";}
 // Without the VPN the page opens straight away. Otherwise a pause comes first, because Obscura is in the way.
 void SignInNow(){
  if(S(state,"state")=="disconnected"){Browse(SignPage);Note("Sign in on the page that opens. Then connect.");return;}
  Send(new Map{{"action","disconnect"},{"minutes",SignTime},{"signin",true}});signOpens=true;
 }
 // After that pause has begun, or when it could not.
 void SignOpen(Map st){
  if(!signOpens)return;string stage=S(st,"stage");if(stage!="disconnected" && stage!="error" && stage!="cancelled")return;
  signOpens=false;if(stage=="disconnected")Browse(SignPage);
 }
 void SignTell(){
  string network=S(state,"network");if(SignIn==""){if(S(state,"state")=="connected")signTold="";return;}
  if(busy || signTold==network || Value("Notifications")!="1")return;
  signTold=network;Tip(SignTitle,SignText()+" Click for options.");
 }
 Border signCard;TextBlock signText;
 void SignCard(){
  var box=Box(content,"#241A0E");signCard=(Border)box.Parent;var row=Add(box,new DockPanel());var buttons=Line(row);DockPanel.SetDock(buttons,Dock.Right);
  Btn(buttons,"Sign in",SignInNow,true).ToolTip="Pauses the VPN if it is in the way, and opens the page in your browser. Hopscura connects again once you have signed in, or after 10 minutes.";
  Btn(buttons,"Not now",()=>{signHidden=S(state,"network");UpdateOverview();}).Margin=new Thickness(0);
  signText=Text(row,"",15,White,true);signCard.Padding=new Thickness(24,10,12,12);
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
 // The profile that Connect will use, or nothing when it goes back to an exit.
 string NextProfile(){var job=PauseJob();if(S(job,"action")=="connectExit")return null;string name=job==null?"":Called(S(job,"profile"));return name!="" && All().Contains(name)?name:LastProfile();}
 // Connect, from everywhere. During a pause it goes back to what was in use, unless another profile was chosen since.
 void ConnectNow(){
  var job=PauseJob();
  if(job!=null && S(job,"action")=="connectExit"){job.Remove("why");Send(job);return;}
  Connect(NextProfile(),false,false);
 }
 Button pauseGo;StackPanel pauseBars;TextBlock pauseText;
 void PauseButton(Grid p){
  pauseGo=Deck(p,()=>PauseMenu(pauseGo),new CornerRadius(14),PanelHeight);pauseGo.Padding=new Thickness(6,0,6,3);
  var face=new StackPanel{Orientation=Orientation.Horizontal,IsHitTestVisible=false};pauseBars=Add(face,new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,1,11,0)});
  foreach(int left in new[]{0,5})Add(pauseBars,new Border{Width=3,Height=15,Background=B(White),Margin=new Thickness(left,0,0,0)});
  pauseText=Word(face,"Pause",18,White,true);pauseGo.Content=face;
 }
 // Connected, or paused already.
 bool MayPause {get{return !busy && !Held && ready && (S(state,"state")=="connected" || Paused);}}
 string PauseWord {get{return Paused?"Pause options":"Pause";}}
 void NamePause(Button b){string says=Paused?"Options for the pause":"Pause the VPN";if(AutomationProperties.GetName(b)!=says){Named(b,says);b.ToolTip=says;}}
 void UpdatePause(){
  bool shown=MayPause;pauseGo.Visibility=shown?Visibility.Visible:Visibility.Collapsed;
  // Without it, the large button has all of the room.
  Grid.SetColumn(toggle,shown?2:0);Grid.SetColumnSpan(toggle,shown?1:3);
  // During a pause two bars would say that it is not paused yet.
  pauseText.Text=PauseWord;pauseBars.Visibility=Paused?Visibility.Collapsed:Visibility.Visible;
  NamePause(pauseGo);
 }
 void PauseMenu(Button from){
  if(Paused)Pop(from,new[]{"The VPN is paused. "+PauseEnds()+"."},new[]{new Act(AddTitle,PauseLonger)}.Concat(SigningIn?new[]{new Act("Open the sign-in page",()=>Browse(SignPage))}:new Act[0]).Concat(new[]{new Act(StayOffTitle,StayOff,"Ends the pause without connecting.")}).ToArray());
  else Pop(from,new[]{"Pause the VPN",PauseAbout},PauseTimes.Select(n=>new Act("For "+PauseTime(n),()=>PauseVpn(n))).Concat(new[]{new Act(OwnTitle,PauseOwn)}).ToArray());
 }
 // Nothing connects again once Hopscura has gone.
 bool MayQuit(){return !Paused || Ask("Quit during the pause? Hopscura connects the VPN again only while it is open, also in the tray. You stay disconnected until you open it.","Quit");}
}
