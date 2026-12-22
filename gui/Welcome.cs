using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The welcome guide: helper, route, DNS and kill switch, then one button that sets them up and tests them.
partial class Desktop {
 const int WelcomePage=11;
 const string FirstProfile="Everyday";
 int step;string wantRoute="simple",wantDns="";bool wantKill;
 sealed class Task1 {public string Name,State="",Text="";public Action Go;}
 List<Task1> tasks;
 static readonly string[] Steps={"Get ready","Choose a route","Choose your DNS","If the VPN drops","Set up and test"};
 static bool HasObscura(){
#if PREVIEW
  return true;
#else
  using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Obscura VPN Service"))return key!=null;
#endif
 }
 // Only for someone who has never used Hopscura on this PC.
 bool FirstRun(){return !preview && Value("Welcomed")=="" && !ready && Names().Length==0 && Value("LastProfile")=="" && Favourites().Count==0;}
 void Leave(){Save("Welcomed",1);tasks=null;Open(0);}
 void Option(Panel p,string title,string about,bool chosen,Action pick){
  var line=new DockPanel();
  var mark=Icon(line,chosen?"\uE73E":"\uEA3A",chosen?Accent:Muted,16);mark.Width=30;mark.Margin=new Thickness(2,0,0,0);
  var words=Add(line,new StackPanel());Text(words,title,15,White,true);Text(words,about,13,Muted).Margin=new Thickness(0,3,0,0);
  var b=Btn(p,"",pick);b.Content=line;b.Background=B(chosen?"#3F2922":"#19191B");b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new Thickness(14,12,16,13);b.Margin=new Thickness(0,8,0,0);
  Named(b,title+(chosen?", chosen":""));
 }
 void WelcomeView(){
  var box=Box(content);
  Text(box,"Step "+(step+1)+" of "+Steps.Length,13,Accent,true);
  Text(box,Steps[step],23,White,true).Margin=new Thickness(0,3,0,0);
  Action again=()=>Open(WelcomePage);bool go=true;
  if(step==0){
   Hint(box,"Hopscura works alongside the official Obscura app. It needs a background helper, which Windows asks you to approve once.");
   ShowAll(box,new[]{
    HasObscura()?Found("ok","Obscura is installed","Make sure you are signed in there."):Found("look","Obscura is not installed","Install the official Obscura VPN app and sign in, then come back.","Get Obscura",()=>{using(System.Diagnostics.Process.Start("https://obscura.net/")){}}),
    ready || preview?Found("ok","The helper is ready","It connects, checks and changes DNS for you."):Found("look","The helper is not set up",installing?"Waiting for Windows…":"Windows will ask for administrator approval.","Set up helper",Install)});
   go=(ready || preview) && HasObscura();
  }else if(step==1){
   Hint(box,"Traffic takes two hops: an Obscura relay, then a Mullvad exit. Sites see the exit. Your country comes from Windows settings.");
   Option(box,"Fastest outside my country","The exit is abroad. Obscura picks the relay nearest you.",wantRoute=="simple",()=>{wantRoute="simple";again();});
   Option(box,"Both hops outside my country","No server in your own country is used. Usually a little slower.",wantRoute=="both",()=>{wantRoute="both";again();});
   Option(box,"Two different countries, both abroad","No single country sees both hops. Usually the slowest.",wantRoute=="apart",()=>{wantRoute="apart";again();});
  }else if(step==2){
   Hint(box,"DNS looks up the address of every site. It stays inside the VPN with all of these. You can change it later, or use your own Control D or NextDNS.");
   Option(box,"Obscura DNS","Mullvad's own servers, inside the VPN. No filtering unless you turn it on.",wantDns=="",()=>{wantDns="";again();});
   Option(box,"Block ads and trackers","Control D Free with the Hagezi Normal list. No account needed.",wantDns=="controld-hagezi-normal",()=>{wantDns="controld-hagezi-normal";again();});
   Option(box,"Block dangerous sites","Quad9. Blocks malware and phishing, and nothing else.",wantDns=="quad9",()=>{wantDns="quad9";again();});
  }else if(step==3){
   Hint(box,"VPN connections can drop for a moment, for example when you change Wi-Fi.");
   Option(box,"Keep using the internet","Programs use your normal connection until the VPN is back.",!wantKill,()=>{wantKill=false;again();});
   Option(box,"Block the internet until the VPN is back","The kill switch. Choose Disconnect in Hopscura, or turn it off, to use the internet without the VPN.",wantKill,()=>{wantKill=true;again();});
  }else{
   Hint(box,"This connects the VPN, which interrupts your internet for a few seconds.");
   if(tasks==null)ShowAll(box,new[]{
     Found("info",wantRoute=="simple"?AnyExit:wantRoute=="both"?"Both hops outside my country":"Two different countries, both abroad",wantRoute=="simple"?"Nothing is saved for this route.":"Saved as the profile "+FirstProfile+"."),
     Found("info",wantDns==""?"Obscura DNS":Choices.First(c=>c.Id==wantDns).Name,"Inside the VPN."),
     Found("info",wantKill?"Kill switch on":"Kill switch off","Change it any time under Firewall.")});
   else{
    foreach(var t in tasks)Show(box,Found(t.State=="ok"?"ok":t.State=="bad"?"look":"info",t.Name,t.State=="ok"?"Done":t.State=="bad"?t.Text:t.State=="run"?"Working…":"Waiting"),(row,title,act)=>Btn(row,title,act));
    if(tasks.All(t=>t.State=="ok")){Gap(box,16);var all=Privacy(PrivacyReport());Text(box,Verdict(all),20,all.Any(f=>f.Level=="look")?Amber:Good,true);ShowAll(box,all);}
   }
  }
  var foot=Add(content,new DockPanel{LastChildFill=false});var right=Line(foot);DockPanel.SetDock(right,Dock.Right);
  bool working=tasks!=null && tasks.Any(t=>t.State=="run" || t.State=="") && !tasks.Any(t=>t.State=="bad"),done=tasks!=null && tasks.All(t=>t.State=="ok");
  if(!done && !working)Btn(Line(foot),"Skip the guide",Leave);
  if(step>0 && !done && !working)Btn(right,"Back",()=>{step--;tasks=null;again();});
  var next=step<Steps.Length-1?Btn(right,"Continue",()=>{step++;tasks=null;again();},true):done?Btn(right,"Open Hopscura",Leave,true):Btn(right,tasks==null?"Connect and test":working?"Working…":"Try again",Begin,true);
  next.Margin=new Thickness(0);next.IsEnabled=go && !working;
 }
 // What the choices turn into. "simple" needs no profile.
 static Map WelcomeProfile(string route){
  return new Map{{"where","Abroad"},{"countries",""},{"exclude",""},{"relay",new Map{{"only",""},{"exclude",""}}},{"privacy",true},{"test",false},{"strict",false},{"separate",route=="apart"}};
 }
 void Begin(){
  if(preview)return;
  if(!ready)throw new Exception("Set up the background helper first.");
  string profile=wantRoute=="simple"?"":FirstProfile;
  if(profile!=""){
   var old=Names().FirstOrDefault(n=>n.Equals(profile,StringComparison.OrdinalIgnoreCase));
   string text=Json.Serialize(WelcomeProfile(wantRoute));
   if(old!=null && Json.Serialize(Profile(old))!=text && !Ask("Replace the profile "+old+"?","Replace"))return;
   Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,old??profile,text);
  }
  Remember(profile);
  tasks=new List<Task1>{new Task1{Name="Connect",Go=()=>Connect(profile,false,false)}};
  if(S(Dns,"provider","obscura")!=(wantDns==""?"obscura":wantDns))tasks.Add(new Task1{Name="Set DNS",Go=()=>Send(new Map{{"action","dns"},{"mode","set"},{"provider",wantDns==""?"obscura":wantDns}})});
  if(wantKill!=Yes(SavedKill(),"on"))tasks.Add(new Task1{Name=wantKill?"Turn on the kill switch":"Turn off the kill switch",Go=()=>Send(new Map{{"action","killswitch"},{"mode",wantKill?"on":"off"},{"lan",true}})});
  tasks.Add(new Task1{Name="Check privacy",Go=()=>Send(new Map{{"action","privacy"}})});
  Open(WelcomePage);
 }
 // One job at a time. The helper takes a request only when the last one has ended.
 void RunTasks(){
  if(tasks==null)return;
  var t=tasks.FirstOrDefault(x=>x.State!="ok");
  if(t==null || t.State=="bad" || busy || waiting || Now-requested<4000)return;
  if(t.State==""){
   t.State="run";
   try{t.Go();}catch(Exception e){t.State="bad";t.Text=e.Message;}
  }else{
   var st=Read("status.json");string stage=S(st,"stage");
   bool ok=Num(st,"time")>=requested && new[]{"connected","dns","killswitch","leak"}.Contains(stage) && !(stage=="dns" && !Yes(st,"ok"));
   t.State=ok?"ok":"bad";t.Text=stage=="cancelled"?"Cancelled.":S(st,"text","Windows did not start it. Try again.");
   if(stage=="leak" && ok)KeepPrivacy(st);
  }
  if(page==WelcomePage)Open(WelcomePage);
 }
}
