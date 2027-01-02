using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Obscura's own settings, and its official app: whether it is open, and closing it without dropping the VPN.
partial class Desktop {
 // Setting id in the helper, name and what it does. The names match the official app.
 static readonly string[][] ObscuraRows={
  new[]{"quantum","Post-quantum tunnel","An extra key exchange that protects traffic recorded today from future computers. Connecting takes slightly longer."},
  new[]{"padding","Packet padding","Makes packets the same size, so their sizes reveal less. Uses slightly more data."},
  new[]{"tcp","TCP/TLS tunnel","For networks that block the usual connection, such as some hotels and offices. Can be slower."},
  new[]{"smallMtu","Small MTU compatibility","Try this if you are connected but some sites never finish loading. Can be slightly slower."},
  new[]{"autoConnect","Connect when Obscura starts","Also when the computer starts, before you sign in."},      // Linux only. On Windows the official app has it.
  new[]{"lan",(Os.Win?"Reach local networks behind your router":"Reach local networks outside the VPN"),(Os.Win?"Devices on your own network already work. This adds others, such as a second router, a guest network or an office range. That traffic":"Printers, routers and other devices near you. That traffic")+" goes outside the VPN, so leave it off on public Wi-Fi. Applies at once."}
 };
 readonly Dictionary<string,CheckBox> obscuraBoxes=new Dictionary<string,CheckBox>();
 const string ExtrasTitle="Connection problems and extras";Fold obscuraExtras;
 ComboBox keyChange;TextBlock keyText;
 TextBlock obscuraNote,accountText,officialText;Button obscuraReconnect,obscuraRotate,officialButton;
 long obscuraHeld;bool obscuraSync,closingOfficial;
 // Changes this connection does not use yet. Switching one back takes it out again.
 readonly HashSet<string> obscuraWaiting=new HashSet<string>();
 Map ObscuraNow {get{return Val(state,"obscura") as Map??new Map();}}

 void ObscuraCard(){
  var box=Box(content);
  Text(box,"Obscura settings",17,White,true);
  Hint(box,(Os.Win?"The same settings as in the official app.":"Obscura's own settings.")+" Changes apply from the next connection.");
  obscuraBoxes.Clear();
  ObscuraRow(box,ObscuraRows[0]);
  obscuraNote=Text(box,"",13,Amber);obscuraNote.Margin=new Thickness(0,8,0,0);
  var line=Line(box);line.Margin=new Thickness(0,12,0,0);
  obscuraReconnect=Btn(line,"Reconnect to apply",Reconnect,true);              // Only there while something waits for it.
  obscuraReconnect.ToolTip="Drops the VPN for a few seconds and connects to the same place again.";

  var extras=ObscuraRows.Skip(1).Where(r=>r[0]!="lan" && (!Os.Win || r[0]!="autoConnect")).ToArray();
  obscuraExtras=Group(content,ExtrasTitle,()=>{var now=ObscuraNow;var on=extras.Where(r=>Yes(now,r[0])).Select(r=>r[1]).ToArray();return now.Count==0?"":on.Length==0?"All off":"On: "+string.Join(", ",on);});
  foreach(var row in extras)ObscuraRow(obscuraExtras.Body,row);

  var keys=Box(content);
  Text(keys,"WireGuard key",17,White,true);
  Hint(keys,"Sites never see this key, but the exit server does. A new key makes your connections harder to link. It is used from the next connection and takes no extra device slot.");
  Label(keys,"How often");
  var pick=Add(keys,new DockPanel());line=Line(pick);DockPanel.SetDock(line,Dock.Right);
  obscuraRotate=Btn(line,"Change it now",()=>Send(new Map{{"action","obscura"},{"name","rotateKey"}}));
  obscuraRotate.ToolTip="Replaces the key this PC uses with the exit. Used from the next connection.";obscuraRotate.Margin=new Thickness(0);
  keyChange=Named(Choice(pick,KeyNames,Math.Max(0,Array.IndexOf(KeyTimes,Value("KeyChange").Trim('"')))),"Change the WireGuard key");
  keyChange.SelectionChanged+=(o,e)=>Safe(()=>{Save("KeyChange",KeyTimes[keyChange.SelectedIndex]);Note(keyChange.SelectedIndex==0?"Obscura changes the key by itself.":"Saved. The key changes "+char.ToLowerInvariant(KeyNames[keyChange.SelectedIndex][0])+KeyNames[keyChange.SelectedIndex].Substring(1)+".");});
  keyText=Text(keys,"",13,Muted);keyText.Margin=new Thickness(0,9,0,0);

  var own=Box(content);
  var head=Add(own,new DockPanel());
  officialButton=Btn(Line(head),"",()=>{if(OfficialOpen)CloseOfficial();else OpenOfficial();});officialButton.Margin=new Thickness(0);
  DockPanel.SetDock((UIElement)officialButton.Parent,Dock.Right);
  Text(head,(Os.Win?"Official Obscura app":"Your Obscura account"),17,White,true);
  officialText=Text(own,"",13,Muted);officialText.Margin=new Thickness(0,6,0,0);
  accountText=Text(own,"",13,Muted);accountText.Margin=new Thickness(0,6,0,0);
  UpdateObscura();
 }
 void ObscuraRow(Panel box,string[] row){
  string id=row[0];
  var check=Check(box,row[1],false);check.Margin=new Thickness(0,9,0,0);obscuraBoxes[id]=check;
  Text(box,row[2],13,Muted).Margin=new Thickness(0,2,60,4);
  RoutedEventHandler changed=(o,e)=>{if(!obscuraSync)Safe(()=>{
   bool on=check.IsChecked==true;
   try{Send(new Map{{"action","obscura"},{"name",id},{"on",on}});}
   catch{obscuraSync=true;check.IsChecked=!on;obscuraSync=false;throw;}
   obscuraHeld=Now+20000;
  });};
  check.Checked+=changed;check.Unchecked+=changed;
 }
 static readonly string[] KeyTimes={"","daily","connect"},KeyNames={"Every 30 days, by Obscura","Once a day","Every time Hopscura connects"};
 void Reconnect(){Send(new Map{{"action","obscura"},{"name","reconnect"}});lastAction="reconnect";Note("Reconnecting…");}
 // The switches, here and under the local network, as the monitor read them.
 void SyncObscura(){
  var now=ObscuraNow;bool idle=(ready && !busy && !installing) || preview;obscuraSync=true;
  foreach(var b in obscuraBoxes){
   bool known=now.ContainsKey(b.Key);
   if(known && Now>obscuraHeld)b.Value.IsChecked=Yes(now,b.Key);
   b.Value.IsEnabled=known && idle;
  }
  obscuraSync=false;
 }
 void UpdateObscura(){
  var now=ObscuraNow;bool idle=(ready && !busy && !installing) || preview,on=S(state,"state")=="connected";
  if(!on)obscuraWaiting.Clear();bool changed=obscuraWaiting.Count>0;                                  // The next connection uses the change.
  SyncObscura();obscuraExtras.Update();
  obscuraNote.Text=now.Count==0?"Waiting for the background monitor…":changed?"This connection does not use your changes yet.":"";
  obscuraNote.Foreground=B(now.Count==0?Muted:Amber);
  obscuraNote.Visibility=obscuraNote.Text==""?Visibility.Collapsed:Visibility.Visible;
  obscuraReconnect.IsEnabled=on && idle;obscuraRotate.IsEnabled=idle && now.Count>0;
  ((FrameworkElement)obscuraReconnect.Parent).Visibility=changed?Visibility.Visible:Visibility.Collapsed;
  keyText.Text=Num(now,"keyAt")>0?"Hopscura last changed it on "+Day(now,"keyAt").ToString("d MMM, HH:mm")+".":"";
  keyText.Visibility=keyText.Text==""?Visibility.Collapsed:Visibility.Visible;
  bool open=OfficialOpen;
  officialButton.IsVisible=Os.Win;officialButton.Content=closingOfficial?"Closing…":open?"Close the app":"Open the app";officialButton.IsEnabled=!closingOfficial;
  officialText.Text=open?"It is open, in a window or next to the clock. Hopscura does not need it. Closing it here keeps the VPN connected."
   :(Os.Win?"It is closed, and Hopscura does not need it. Open it to sign in, manage your subscription or update Obscura.":"To sign in or see your account, run obscura --help in a terminal.");
  string plan=Subscription(now,DateTime.Now);
  accountText.Text=plan;accountText.Visibility=plan==""?Visibility.Collapsed:Visibility.Visible;
  accountText.Foreground=B(EndsSoon(now,DateTime.Now)!=""?Amber:Muted);
 }
 // A finished settings task: the status text is already on screen.
 void ObscuraDone(Map st){
  string mode=S(st,"mode");
  if(S(st,"stage")=="error"){obscuraHeld=0;return;}
  if(S(st,"stage")=="connected"){obscuraWaiting.Clear();return;}
  if(S(st,"stage")!="obscura")return;
  obscuraHeld=Now+6000;                                          // Until the monitor has read it back.
  if(mode!="autoConnect" && mode!="lan" && S(state,"state")=="connected")Flip(obscuraWaiting,mode);
 }

 static void Flip(HashSet<string> waiting,string mode){if(!waiting.Add(mode) && mode!="rotateKey")waiting.Remove(mode);}

 // ---- Subscription
 static DateTime Day(Map m,string k){return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(Num(m,k)).ToLocalTime();}
 static string Subscription(Map now,DateTime today){
  if(now.Count==0)return "";
  if(!Yes(now,"signedIn"))return "Obscura is not signed in.";
  if(Num(now,"renews")>0 && Day(now,"renews")>today)return "Subscription renews on "+Day(now,"renews").ToString("d MMMM yyyy")+".";
  if(Num(now,"until")<=0)return now.ContainsKey("active") && !Yes(now,"active")?"No active subscription.":"";
  return (Day(now,"until")<today?"Subscription ended on ":"Subscription ends on ")+Day(now,"until").ToString("d MMMM yyyy")+".";
 }
 // The official app warns about this. It cannot when it is closed.
 static string EndsSoon(Map now,DateTime today){
  if(Num(now,"until")<=0 || (Num(now,"renews")>0 && Day(now,"renews")>today))return "";
  var left=Day(now,"until")-today;
  return left.TotalDays>3 || left.TotalDays<-30?"":left.TotalSeconds<0?"Your Obscura subscription has ended.":"Your Obscura subscription ends on "+Day(now,"until").ToString("d MMMM")+".";
 }

 // ---- The official app
 static readonly string Official=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Obscura VPN\Obscura VPN.exe");
 // Only the installed app, in this Windows session. Never the service, which holds the VPN.
 static List<Process> OfficialApps(){
  var found=new List<Process>();int session;using(var me=Process.GetCurrentProcess())session=me.SessionId;
  foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Official))){
   bool mine=false;
   try{mine=p.SessionId==session && string.Equals(p.MainModule.FileName,Official,StringComparison.OrdinalIgnoreCase);}catch(Exception){}
   if(mine)found.Add(p);else p.Dispose();
  }
  return found;
 }
 bool OfficialOpen {get{
  if(preview)return true;
  if(!Os.Win)return false;
  var all=OfficialApps();foreach(var p in all)p.Dispose();return all.Count>0;
 }}
 void OpenOfficial(){
  if(preview)return;
  if(!Os.Win)throw new Exception("Open Obscura from your apps.");
  if(!File.Exists(Official))throw new Exception("The Obscura app was not found.");
  using(Process.Start(new ProcessStartInfo(Official){UseShellExecute=true})){}
 }
 delegate bool EachWindow(IntPtr window,IntPtr extra);
 [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each,IntPtr extra);
 [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window,out int process);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SendNotifyMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
 // What Windows sends when an installer needs an app closed. Obscura answers by removing its icon and leaving the VPN on.
 // Its own "Quit and Disconnect" drops the VPN, and closing its window only hides it.
 static void AskToClose(int process){
  EnumWindows((window,extra)=>{
   int owner;GetWindowThreadProcessId(window,out owner);
   if(owner==process){SendNotifyMessage(window,0x11,IntPtr.Zero,new IntPtr(1));SendNotifyMessage(window,0x16,new IntPtr(1),new IntPtr(1));}
   return true;
  },IntPtr.Zero);
 }
 void CloseOfficial(){
  if(preview || closingOfficial)return;
  var apps=OfficialApps();
  if(apps.Count==0){Note("The Obscura app is already closed.");return;}
  closingOfficial=true;long since=Now;bool forced=false;
  foreach(var p in apps)AskToClose(p.Id);
  Note("Closing the Obscura app. The VPN stays as it is.");
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
  timer.Tick+=(o,e)=>{
   var left=apps.Where(p=>!p.HasExited).ToList();
   if(left.Count>0 && Now-since<6000)return;
   if(left.Count>0 && !forced){forced=true;since=Now-3000;foreach(var p in left)try{p.Kill();}catch(Exception){}return;}
   timer.Stop();closingOfficial=false;foreach(var p in apps)p.Dispose();
   if(left.Count>0)Note("The Obscura app did not close.",true);
   else Note("Obscura app closed. "+(S(state,"state")=="connected"?"The VPN is still connected.":"Hopscura keeps working without it."));
   if(page==ObscuraPage)UpdateObscura();
  };
  timer.Start();
 }
}
