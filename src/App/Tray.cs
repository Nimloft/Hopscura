using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Forms=System.Windows.Forms;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The tray icon: connection status at a glance, and the everyday actions without opening the window.
partial class Desktop {
 string TrayStatus(){
  if(!ready)return SetupState;
  if(busy)return StageText();
  if(Held)return "Internet blocked";
  if(S(state,"state")!="connected")return Paused?"VPN is paused · "+PauseEnds():S(state,"state")=="disconnected"?"VPN is off":Yes(state,"missing")?"Obscura not found":ServiceOff(state)?"Obscura is not running":"Waiting for status";
  return (S(state,"health")=="slow"?(S(state,"reason")=="loss"?"LOSS · ":"SLOW · "):"VPN is on · ")+S(state,"city")+(Latency(state)==""?"":" · "+Latency(state));
 }
 void FillTray(Forms.ToolStripItemCollection menu){
  menu.Clear();
  menu.Add(new Forms.ToolStripMenuItem(TrayStatus().Replace("&","&&")){Enabled=false});
  menu.Add(new Forms.ToolStripSeparator());
  if(Held)menu.Add(Os.Win?KillOffTitle:"Disconnect",null,(o,e)=>FromTray(KillOff));
  if(SignIn!="" && ready && !busy)menu.Add(SignTitle+"…",null,(o,e)=>FromTray(SignInNow));
  if(Offer!=null && !Held)menu.Add(OfferText(Offer).Replace("&","&&"),null,(o,e)=>FromTray(()=>Answer(true)));
  bool on=S(state,"state")=="connected",idle=ready && !busy && !installing;
  if(!ready)menu.Add(SetupState,null,(o,e)=>Restore());
  else if(busy)menu.Add("Cancel",null,(o,e)=>FromTray(CancelJob)).Enabled=Stoppable;
  else if(on || VpnActive){
   menu.Add("Disconnect",null,(o,e)=>FromTray(()=>Send(new Map{{"action","disconnect"}})));
   if(on && !Held)Submenu(menu,"Pause the VPN",true,PauseTimes.Select(n=>new KeyValuePair<string,Action>("For "+PauseTime(n),()=>PauseVpn(n))).Concat(new[]{new KeyValuePair<string,Action>(OwnTitle,()=>{Restore();PauseOwn();})}),null);
   menu.Add(ChangeExit,null,(o,e)=>FromTray(NewExit)).Enabled=on;
   menu.Add(ChangeEntry,null,(o,e)=>FromTray(NewEntry)).Enabled=on && !busy && S(policy,"relay")=="";
   menu.Add(OtherServer().Replace("&","&&"),null,(o,e)=>FromTray(SwitchCity)).Enabled=on;
  }else{
   menu.Add(Paused?"Connect now":"Connect ("+Shown(LastProfile())+")",null,(o,e)=>FromTray(ConnectNow)).Enabled=idle && CanConnect;
   if(Paused)menu.Add(AddTitle,null,(o,e)=>FromTray(PauseLonger)).Enabled=idle;
   if(Paused)menu.Add(StayOffTitle,null,(o,e)=>FromTray(StayOff)).Enabled=idle;
  }
  Submenu(menu,"Profiles",idle,new[]{Own()}.Concat(Names()).Select(n=>new KeyValuePair<string,Action>(n=="" || IsMine(n)?MineTitle:n,()=>{Remember(n);Connect(n,false,false);})),LastProfile()=="" || IsMine(LastProfile())?MineTitle:LastProfile());
  Submenu(menu,"Favourites",idle,Favourites().Select(f=>new KeyValuePair<string,Action>(S(f,"name",S(f,"city"))+"  ·  "+(IsCity(f)?S(f,"name")==""?"any server":S(f,"city"):S(f,"server")),()=>ConnectExit(f))),null);
  string dnsNow=S(Dns,"health");
  if(on && dnsNow!="" && (S(Dns,"provider")!="obscura" || dnsNow=="paused"))menu.Add(dnsNow=="paused"?"Resume DNS filter":"Pause DNS filter for 5 minutes",null,(o,e)=>FromTray(()=>Send(new Map{{"action","dns"},{"mode",dnsNow=="paused"?"resume":"pause"},{"minutes",5}}))).Enabled=idle;
  menu.Add(new Forms.ToolStripSeparator());
  menu.Add("Show Hopscura",null,(o,e)=>Restore());
  if(OfficialOpen)menu.Add("Close the Obscura app",null,(o,e)=>FromTray(CloseOfficial)).ToolTipText="Keeps the VPN connected";
  menu.Add("Mini window",null,(o,e)=>FromTray(()=>ShowMini(true)));
  menu.Add("Quit Hopscura",null,(o,e)=>Quit());
 }
 void Submenu(Forms.ToolStripItemCollection menu,string title,bool enabled,IEnumerable<KeyValuePair<string,Action>> items,string current){
  var parent=new Forms.ToolStripMenuItem(title){Enabled=enabled};
  foreach(var item in items){
   var act=item.Value;
   var child=new Forms.ToolStripMenuItem(item.Key.Replace("&","&&")){Checked=item.Key==current};
   child.Click+=(o,e)=>FromTray(act);parent.DropDownItems.Add(child);
  }
  if(parent.DropDownItems.Count>0)menu.Add(parent);
 }
 // The window may be hidden, so say what went wrong next to the icon.
 void FromTray(Action a){
  try{a();if(page==0)UpdateOverview();}
  catch(Exception e){Note(e.Message,true);if(!window.IsVisible){balloonAnswers=false;tray.ShowBalloonTip(5000,"Hopscura",e.Message,Forms.ToolTipIcon.Warning);}}
 }
 void Quit(){
  if(editor!=null || Paused){Restore();bool leave=false;Safe(()=>leave=(editor==null || MayLeave()) && MayQuit());if(!leave)return;}
  exiting=true;Leave1();
 }
}
