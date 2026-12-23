using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Windows;
using Forms=System.Windows.Forms;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The tray icon: connection status at a glance, and the everyday actions without opening the window.
partial class Desktop {
 const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
 Forms.NotifyIcon tray;
 bool balloonAnswers;                                  // The balloon on screen is a question from a program rule.
 readonly Dictionary<string,Icon> trayIcons=new Dictionary<string,Icon>();
 string trayLook="";
 static string Exe {get{return Assembly.GetExecutingAssembly().Location;}}
 static string StartCommand {get{return "\""+Exe+"\" --tray";}}
 static bool StartsWithWindows(){using(var key=Registry.CurrentUser.OpenSubKey(RunKey))return key!=null && key.GetValue("Hopscura") is string;}
 static void StartWithWindows(bool on){
  using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){if(on)key.SetValue("Hopscura",StartCommand);else key.DeleteValue("Hopscura",false);}
 }
 static Icon Dot(Color? color){
  using(var source=System.Drawing.Icon.ExtractAssociatedIcon(Exe))using(var image=source.ToBitmap()){
   if(color.HasValue)using(var g=Graphics.FromImage(image))using(var fill=new SolidBrush(color.Value))using(var ring=new SolidBrush(Color.FromArgb(17,17,18))){
    g.SmoothingMode=SmoothingMode.AntiAlias;
    g.FillEllipse(ring,15,15,17,17);g.FillEllipse(fill,18,18,12,12);
   }
   return System.Drawing.Icon.FromHandle(image.GetHicon());
  }
 }
 void BuildTray(){
  trayIcons["off"]=Dot(null);trayIcons["on"]=Dot(Color.FromArgb(105,214,151));trayIcons["warn"]=Dot(Color.FromArgb(255,186,92));
  Forms.ToolStripManager.Renderer=new MenuLook();
  tray=new Forms.NotifyIcon{Text="Hopscura",Icon=trayIcons["off"],ContextMenuStrip=new Forms.ContextMenuStrip{Font=new Font("Segoe UI",9.75f)},Visible=true};
  tray.BalloonTipClicked+=(o,e)=>{if(balloonAnswers && Offer!=null)Answer(true);else Restore();balloonAnswers=false;};
  tray.BalloonTipClosed+=(o,e)=>balloonAnswers=false;
  tray.MouseClick+=(o,e)=>{if(e.Button==Forms.MouseButtons.Left)Restore();};
  tray.ContextMenuStrip.Items.Add("Hopscura");          // Replaced on opening. An empty menu would never open.
  tray.ContextMenuStrip.Opening+=(o,e)=>{e.Cancel=false;FillTray(tray.ContextMenuStrip.Items);};
 }
 string TrayStatus(){
  if(!ready)return "Setup needed";
  if(busy)return StageText();
  if(Held)return "Kill switch is blocking the internet";
  if(S(state,"state")!="connected")return S(state,"state")=="disconnected"?"Disconnected":Yes(state,"missing")?"Obscura not found":ServiceOff(state)?"Obscura is not running":"Waiting for status";
  return (S(state,"health")=="slow"?(S(state,"reason")=="loss"?"LOSS · ":"SLOW · "):"Connected · ")+S(state,"city")+(Latency(state)==""?"":" · "+Latency(state));
 }
 void UpdateTray(){
  if(tray==null)return;
  string text="Hopscura: "+TrayStatus(),icon=Held?"warn":S(state,"state")!="connected"?"off":S(state,"health")=="slow"?"warn":"on";
  if(text.Length>63)text=text.Substring(0,62)+"…";      // Windows' limit.
  if(trayLook==icon+text)return;
  trayLook=icon+text;tray.Text=text;tray.Icon=trayIcons[icon];
 }
 void FillTray(Forms.ToolStripItemCollection menu){
  menu.Clear();
  menu.Add(new Forms.ToolStripMenuItem(TrayStatus().Replace("&","&&")){Enabled=false});
  menu.Add(new Forms.ToolStripSeparator());
  if(Held)menu.Add("Turn off kill switch",null,(o,e)=>FromTray(KillOff));
  if(Offer!=null)menu.Add(OfferText(Offer).Replace("&","&&"),null,(o,e)=>FromTray(()=>Answer(true)));
  bool on=S(state,"state")=="connected",idle=ready && !busy && !installing;
  if(!ready)menu.Add("Set up Hopscura",null,(o,e)=>Restore());
  else if(busy)menu.Add("Cancel",null,(o,e)=>FromTray(CancelJob)).Enabled=!disconnecting;
  else if(on || VpnActive){
   menu.Add("Disconnect",null,(o,e)=>FromTray(()=>Send(new Map{{"action","disconnect"}})));
   menu.Add("Find a new exit",null,(o,e)=>FromTray(NewExit)).Enabled=on;
   menu.Add("Find a new entry",null,(o,e)=>FromTray(NewEntry)).Enabled=on && !busy && S(policy,"relay")=="";
   menu.Add("Another server in "+S(state,"city","the same city").Replace("&","&&"),null,(o,e)=>FromTray(SwitchCity)).Enabled=on;
  }else menu.Add("Connect ("+Shown(LastProfile())+")",null,(o,e)=>FromTray(()=>Connect(LastProfile(),false,false))).Enabled=idle && CanConnect;
  Submenu(menu,"Profiles",idle,new[]{Own()}.Concat(Names()).Select(n=>new KeyValuePair<string,Action>(n=="" || IsMine(n)?MineTitle:n,()=>{Remember(n);Connect(n,false,false);})),LastProfile()=="" || IsMine(LastProfile())?MineTitle:LastProfile());
  Submenu(menu,"Favourites",idle,Favourites().Select(f=>new KeyValuePair<string,Action>(S(f,"city")+"  ·  "+S(f,"server"),()=>ConnectExit(f))),null);
  string dnsNow=S(Dns,"health");
  if(on && dnsNow!="" && (S(Dns,"provider")!="obscura" || dnsNow=="paused"))menu.Add(dnsNow=="paused"?"Resume DNS filter":"Pause DNS filter for 5 minutes",null,(o,e)=>FromTray(()=>Send(new Map{{"action","dns"},{"mode",dnsNow=="paused"?"resume":"pause"},{"minutes",5}}))).Enabled=idle;
  menu.Add(new Forms.ToolStripSeparator());
  menu.Add("Show Hopscura",null,(o,e)=>Restore());
  if(OfficialOpen)menu.Add("Close the Obscura app",null,(o,e)=>FromTray(CloseOfficial)).ToolTipText="Keeps the VPN connected";
  menu.Add("Mini window",null,(o,e)=>FromTray(()=>ShowMini(true)));
  menu.Add("Exit",null,(o,e)=>Quit());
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
  catch(Exception e){Note(e.Message,true);if(!window.IsVisible)tray.ShowBalloonTip(5000,"Hopscura",e.Message,Forms.ToolTipIcon.Warning);}
 }
 void Quit(){
  if(editor!=null){Restore();bool leave=false;Safe(()=>leave=MayLeave());if(!leave)return;}
  exiting=true;Application.Current.Shutdown();
 }
}
