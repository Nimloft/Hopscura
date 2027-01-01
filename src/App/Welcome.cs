using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The welcome guide: helper, route, DNS and kill switch, then one button that sets them up and tests them.
partial class Desktop {
 const int WelcomePage=11;
 int step;string wantRoute="simple",wantDns="";bool wantKill,wantNotes=true;
 sealed class Task1 {public string Name,State="",Text="";public Action Go;}
 List<Task1> tasks;
 static readonly string[] Steps={"Get ready","Choose a route","Choose your DNS","If the VPN drops","Set up and test"};
 // Only for someone who has never used Hopscura on this PC.
 bool FirstRun(){return !preview && Value("Welcomed")=="" && (!Os.Win || !ready) && All().Length==0 && Value("LastProfile")=="" && Favourites().Count==0;}
 void Leave(){Save("Welcomed",1);tasks=null;Open(0);}
 void Option(Panel p,string title,string about,bool chosen,Action pick){
  var line=new DockPanel();
  var mark=Icon(line,chosen?"\U000F0144":"\U000F0A68",chosen?Accent:Muted,16);mark.Width=30;mark.Margin=new Thickness(2,0,0,0);
  var words=Add(line,new StackPanel());Text(words,title,15,White,true);Text(words,about,13,Muted).Margin=new Thickness(0,3,0,0);
  var b=Btn(p,"",pick);b.Content=line;b.Background=B(chosen?"#3F2922":"#19191B");b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new Thickness(14,12,16,13);b.Margin=new Thickness(0,8,0,0);
  Named(b,title+(chosen?", chosen":""));
 }
 // On in the guide, unless it was turned off before. Nothing is saved until the guide sets things up, or the switch is pressed.
 void NotesChoice(Panel p){
  Gap(p,8);Setting(p,"Tell me when the VPN drops","A notification on your desktop, also for failed checks and DNS problems. You can change it under "+PathOf(6)+".",wantNotes,on=>{wantNotes=on;Save("Notifications",on?1:0);});
 }
 void WelcomeView(){
  if(step==0)wantNotes=Value("Notifications")!="0";
  var box=Box(content);
  Text(box,"Step "+(Os.Win || step<3?step+1:step)+" of "+(Os.Win?Steps.Length:Steps.Length-1),13,Accent,true);
  Text(box,Steps[step],23,White,true).Margin=new Thickness(0,3,0,0);
  Action again=()=>Open(WelcomePage);bool go=true;
  if(step==0){
   Hint(box,"Hopscura works alongside the official Obscura app."+(Os.Win?" It needs a background helper, which Windows asks you to approve once.":""));
   ShowAll(box,new[]{
    HasObscura()?Found("ok","Obscura is installed","Make sure you are signed in there."):Found("look","Obscura is not installed","Install the official Obscura VPN app and sign in, then come back.","Get Obscura",()=>{Browse("https://obscura.net/");}),
    ready || preview?Found("ok","The helper is ready",(Os.Win?"It connects, checks and changes DNS for you.":"It connects, checks and changes DNS for you. Changing DNS asks for your password.")):Found("look","The helper is not set up",!Os.Win?"The file hopscura-engine belongs beside this app.":installing?"Waiting for Windows…":"Windows will ask for administrator approval.",Os.Win?"Set up helper":null,Install)});
   go=(ready || preview) && HasObscura();
  }else if(step==1){
   Hint(box,"Traffic goes through two servers: an entry server from Obscura, then an exit server from Mullvad. Sites see the exit. "+(Os.Win?"Your country comes from Windows settings.":"Your country comes from your time zone."));
   Option(box,AnyExit,"The exit is abroad. Obscura picks the entry server nearest you.",wantRoute=="simple",()=>{wantRoute="simple";again();});
   Option(box,"Both hops outside my country","No server in your own country is used. Usually a little slower.",wantRoute=="both",()=>{wantRoute="both";again();});
   Option(box,"Two different countries, both abroad","No single country sees both hops. Usually the slowest.",wantRoute=="apart",()=>{wantRoute="apart";again();});
  }else if(step==2){
   Hint(box,"DNS looks up the address of every site. It stays inside the VPN with all of these. You can change it later, or use your own Control D or NextDNS.");
   Option(box,"Obscura DNS","Mullvad's own servers, inside the VPN. No filtering unless you turn it on.",wantDns=="",()=>{wantDns="";again();});
   Option(box,"Block ads and trackers","Control D Free. Also blocks malware. No account needed.",wantDns=="controld-p2",()=>{wantDns="controld-p2";again();});
   Option(box,"Block dangerous sites","Quad9. Blocks malware and phishing, and nothing else.",wantDns=="quad9",()=>{wantDns="quad9";again();});
  }else if(step==3){
   Hint(box,"VPN connections can drop for a moment, for example when you change Wi-Fi.");
   Option(box,"Keep using the internet","Programs use your normal connection until the VPN is back.",!wantKill,()=>{wantKill=false;again();});
   Option(box,"Block the internet until the VPN is back","The kill switch. Choose Disconnect in Hopscura, or turn it off, to use the internet without the VPN.",wantKill,()=>{wantKill=true;again();});
   NotesChoice(box);
  }else{
   Hint(box,"This connects the VPN, which interrupts your internet for a few seconds.");
   if(tasks==null)ShowAll(box,new[]{
     Found("info",wantRoute=="simple"?AnyExit:wantRoute=="both"?"Both hops outside my country":"Two different countries, both abroad","Saved in My settings. Change it any time under Profiles."),
     Found("info",wantDns==""?"Obscura DNS":NameOf(wantDns),"Inside the VPN."),
     Os.Win?Found("info",wantKill?"Kill switch on":"Kill switch off","Change it any time under "+PathOf(5)+"."):Found("info","Kill switch on","Obscura has its own, and it is always on while connected.")});
   // Without the step before this one, it is asked here.
   if(tasks==null && !Os.Win)NotesChoice(box);
   if(tasks!=null){
    foreach(var t in tasks)Show(box,Found(t.State=="ok"?"ok":t.State=="bad"?"look":"info",t.Name,t.State=="ok"?"Done":t.State=="bad"?t.Text:t.State=="run"?"Working…":"Waiting"),(row,title,act)=>Btn(row,title,act));
    if(tasks.All(t=>t.State=="ok")){Gap(box,16);var all=Privacy(PrivacyReport());Text(box,Verdict(all),20,all.Any(f=>f.Level=="look")?Amber:Good,true);ShowAll(box,all);}
   }
  }
  var foot=Add(content,new DockPanel{LastChildFill=false});var right=Line(foot);DockPanel.SetDock(right,Dock.Right);
  bool working=tasks!=null && tasks.Any(t=>t.State=="run" || t.State=="") && !tasks.Any(t=>t.State=="bad"),done=tasks!=null && tasks.All(t=>t.State=="ok");
  if(!done && !working)Btn(Line(foot),"Skip the guide",Leave);
  if(step>0 && !done && !working)Btn(right,"Back",()=>{step-=Os.Win || step!=4?1:2;tasks=null;again();});
  var next=step<Steps.Length-1?Btn(right,"Continue",()=>{step+=Os.Win || step!=2?1:2;tasks=null;again();},true):done?Btn(right,"Open Hopscura",Leave,true):Btn(right,tasks==null?"Connect and test":working?"Working…":"Try again",Begin,true);
  next.Margin=new Thickness(0);next.IsEnabled=go && !working;
 }
 // What the choices turn into.
 static Map WelcomeProfile(string route){
  if(route=="simple")return Fresh();
  return new Map{{"where","Abroad"},{"countries",""},{"exclude",""},{"relay",new Map{{"only",""},{"exclude",""}}},{"privacy",true},{"test",false},{"strict",false},{"separate",route=="apart"}};
 }
 void Begin(){
  if(preview)return;
  if(!ready)throw new Exception(HelperFirst);
  var chosen=WelcomeProfile(wantRoute);
  if(Own()!="" && Json.Serialize(MineNow())!=Json.Serialize(chosen) && !Ask("Replace the route in My settings?","Replace"))return;
  SaveMine(chosen);Remember(Mine);Save("Notifications",wantNotes?1:0);string profile=Mine;
  tasks=new List<Task1>{new Task1{Name="Connect",Go=()=>Connect(profile,false,false)}};
  if(S(Dns,"provider","obscura")!=(wantDns==""?"obscura":wantDns))tasks.Add(new Task1{Name="Set DNS",Go=()=>Send(new Map{{"action","dns"},{"mode","set"},{"provider",wantDns==""?"obscura":wantDns}})});
  if(Os.Win && wantKill!=Yes(SavedKill(),"on"))tasks.Add(new Task1{Name=wantKill?"Turn on the kill switch":"Turn off the kill switch",Go=()=>Send(new Map{{"action","killswitch"},{"mode",wantKill?"on":"off"},{"lan",KeepLan}})});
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
   t.State=ok?"ok":"bad";t.Text=stage=="cancelled"?"Cancelled.":S(st,"text",(Os.Win?"Windows did not start it. Try again.":"It did not start. Try again."));
   if(stage=="leak" && ok)KeepPrivacy(st);
  }
  if(page==WelcomePage)Open(WelcomePage);
 }
}
