using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Chrome;
using Avalonia.Platform;
using Avalonia.Styling;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

public sealed class App:Application {
 public override void Initialize(){Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);}
 public override void OnFrameworkInitializationCompleted(){new Desktop().Run(Desktop.Arguments.Contains("--tray"));base.OnFrameworkInitializationCompleted();}
}

namespace Hopscura {public sealed partial class MainWindow:PlainWindow {public MainWindow(){Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);}}}

// What each system does its own way: starting, the helper, the tray icon, shortcuts and messages.
partial class Desktop {
 readonly string dir=Places.Data;
 internal static string[] Arguments=new string[0];
 // Fluent System Icons, an open font that comes with the app.
 static FontFamily Signs {get{return new FontFamily("avares://FluentIcons.Resources.Avalonia/Assets#Seagull Fluent Icons");}}
 static Uri Brand {get{return new Uri("avares://Hopscura/brand.png");}}

 // ---- Starting
 // On Linux, an error that nobody catches makes the system report a crash. Before there is a window, it is about the session or the folder.
 [STAThread] static int Main(string[] args){
  try{return Start(args);}
  catch(Exception x) when(!Os.Win && shared==null){
   Console.Error.WriteLine(x.Message.Contains("XOpenDisplay")?"Hopscura needs a desktop, and this session has none that it can open. For the terminal version, run hopscura.":"Hopscura could not start. "+x.Message);return 1;
  }
 }
 static int Start(string[] args){
  Arguments=args;RegistryKey.Hold(Places.Data);
  // One at a time. A second one asks the first to show its window. The lock goes when the process ends.
  string ask=Path.Combine(Places.Data,"show");
  try{only=new FileStream(Path.Combine(Places.Data,"app.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
  catch(IOException){if(!args.Contains("--tray")){if(Os.Win)AllowSetForegroundWindow(-1);File.WriteAllText(ask,"");}return 0;}
  File.Delete(ask);Hopscura.Import.Once();
  var app=AppBuilder.Configure<App>().UsePlatformDetect().With(new FontManagerOptions{DefaultFamilyName="fonts:Hopscura#Barlow"})
   .ConfigureFonts(m=>m.AddFontCollection(new Avalonia.Media.Fonts.EmbeddedFontCollection(new Uri("fonts:Hopscura"),new Uri("avares://Hopscura/fonts"))));
  return app.StartWithClassicDesktopLifetime(args,ShutdownMode.OnExplicitShutdown);
 }
 [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
 static FileStream only;FileSystemWatcher asked;
 internal static IClassicDesktopStyleApplicationLifetime Life {get{return (IClassicDesktopStyleApplicationLifetime)Application.Current.ApplicationLifetime;}}
 void Leave1(){Life.Shutdown();}
 void Build(){
  foreach(var c in Shades)B("#"+c);TitleBar();                 // The window needs its colours before it is made.
  window=shared=PlainWindow.Main=new MainWindow();
  window.FontFamily=Letters;Pixel(Find<TextBlock>("TitleText"));
  window.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.K && e.KeyModifiers==(Os.Mac?KeyModifiers.Meta:KeyModifiers.Control)){e.Handled=true;Safe(Search);}else if(OnKey(e.Key,e.KeyModifiers,true))e.Handled=true;};
  window.KeyDown+=(o,e)=>{if(OnKey(e.Key,Os.Mac?e.KeyModifiers^(e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)?KeyModifiers.Meta|KeyModifiers.Control:0):e.KeyModifiers,false))e.Handled=true;};
  Find<Button>("Search").Click+=(o,e)=>Safe(Search);
  content=Find<StackPanel>("ContentArea");setup=Find<Button>("Setup");BuildBar();
  using(var stream=AssetLoader.Open(Brand))Find<Image>("Brand").Source=new Bitmap(stream);
  using(var stream=AssetLoader.Open(Brand))window.Icon=new WindowIcon(stream);
  var nav=Find<StackPanel>("Nav");
  for(int i=0;i<Groups.Length;i++){
   int target=Groups[i][0];
   var btn=Btn(nav,"",()=>Open(target));places[i]=btn;btn.ToolTip=PlaceHints[i]+(Os.Mac?" (⌘":" (Ctrl+")+(i+1)+")";btn.Style=(Style)window.FindResource("NavItem");
   btn.Content=PlaceNames[i];btn.FontSize=16;Named(btn,PlaceNames[i]);btn.Margin=new Thickness(0);
  }
  if(Os.Win)Frame();
  FitHead();Find<DockPanel>("Head").SizeChanged+=(o,e)=>FitHead();Find<Button>("Update").PropertyChanged+=(o,e)=>{if(e.Property==Visual.IsVisibleProperty || e.Property==ContentControl.ContentProperty)FitHead();};
  setup.Click+=(o,e)=>Safe(Install);
  Find<Button>("Update").Click+=(o,e)=>Safe(GetUpdate);
 }
 // On Windows the line with the places is also the title bar: it moves the window, and has the buttons that close it.
 void Frame(){
  window.ExtendClientAreaToDecorationsHint=true;window.ExtendClientAreaTitleBarHeightHint=64;WindowDrawnDecorations.SetTitleBarDecorations(window,TitleBarDecorations.None);
  var head=Find<DockPanel>("Head");head.Background=Brushes.Transparent;WindowDecorationProperties.SetElementRole(head,WindowDecorationsElementRole.TitleBar);
  foreach(var c in places.Cast<Control>().Concat(new Control[]{Find<Button>("Search"),Find<Button>("Update")}))WindowDecorationProperties.SetElementRole(c,WindowDecorationsElementRole.User);
  var strip=Find<StackPanel>("Captions");strip.IsVisible=true;TextBlock grow=null;
  foreach(var (sign,name,role) in new[]{("\uE921","Minimize",WindowDecorationsElementRole.MinimizeButton),("\uE922","Maximize",WindowDecorationsElementRole.MaximizeButton),("\uE8BB","Close",WindowDecorationsElementRole.CloseButton)}){
   var b=Named(new Button{Style=(Style)window.FindResource("Caption"),Height=64},name);b.Content=new TextBlock{Text=sign,FontSize=10,FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")};
   if(name=="Maximize")grow=(TextBlock)b.Content;WindowDecorationProperties.SetElementRole(b,role);Add(strip,b);
   // For a screen reader. Windows handles the mouse, so that it can offer its layouts for the window.
   b.Click+=(o,e)=>{if(name=="Close")window.Close();else if(name=="Minimize")window.WindowState=WindowState.Minimized;else window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;};
  }
  // A maximised window is a little larger than the screen.
  window.PropertyChanged+=(o,e)=>{
   if(e.Property==Avalonia.Controls.Window.OffScreenMarginProperty)((Control)Find<Grid>("Root").Parent).Margin=window.OffScreenMargin;
   if(e.Property==Avalonia.Controls.Window.WindowStateProperty)grow.Text=window.WindowState==WindowState.Maximized?"\uE923":"\uE922";
  };
 }
 static string OwnVersion {get{return Assembly.GetExecutingAssembly().GetName().Version.ToString(3);}}
 // All places stay in sight. In a small window the name goes first, and then the space between them.
 void FitHead(){
  var head=Find<DockPanel>("Head");double room=head.Bounds.Width;if(room<1)return;
  Func<Control,double> wide=c=>{c.Measure(Size.Infinity);return c.DesiredSize.Width;};
  var called=Find<TextBlock>("Called");var logo=Find<StackPanel>("Logo");var others=new Control[]{Find<StackPanel>("Captions"),Find<Button>("Search"),Find<Button>("Update")};
  foreach(var (name,gap,after) in new[]{(true,13,34),(false,13,18),(false,8,10),(false,5,6)}){
   called.IsVisible=name;logo.Margin=new Thickness(0,0,after,0);foreach(var b in places)b.Padding=new Thickness(gap,0,gap,0);
   if(wide(logo)+wide(Find<StackPanel>("Nav"))+others.Where(c=>c.IsVisible).Sum(wide)<=room)break;
  }
 }
 static void Browse(string address){
  if(Os.Win){using(Process.Start(new ProcessStartInfo(address){UseShellExecute=true})){}return;}
  using(Process.Start(new ProcessStartInfo(Os.Mac?"open":"xdg-open"){ArgumentList={address},UseShellExecute=false})){}
 }
 internal void Run(bool hidden){
  Build();
  // Such as a full disk. Say so and stay open.
  Dispatcher.UIThread.UnhandledException+=(o,e)=>{e.Handled=true;Note(e.Exception.Message,true);};
  ApplyLook();
  if(Application.Current.PlatformSettings!=null)Application.Current.PlatformSettings.ColorValuesChanged+=(o,e)=>window.Dispatcher.BeginInvoke(new Action(()=>Safe(ApplyLook)));
  PlaceWindow();
  ready=Current();
  BuildTray();ReadBunny();
  Find<Button>("Tray").Click+=(o,e)=>window.Hide();Find<Button>("Mini").Click+=(o,e)=>Safe(()=>ShowMini(true));
  var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  timer.Tick+=(o,e)=>{if(!Resting())Safe(Tick);};WatchFiles();
  window.IsVisibleChanged+=(o,e)=>{if(Seen)Safe(UpdatePage);else Leaving();};window.StateChanged+=(o,e)=>{if(Seen)Safe(UpdatePage);else Leaving();};
  Life.ShutdownRequested+=(o,e)=>exiting=true;
  window.Closing+=(o,e)=>{
   Safe(KeepPlace);
   if(exiting)return;
   if(Value("CloseToTray")=="1"){e.Cancel=true;window.Hide();return;}
   bool leave=false;Safe(()=>leave=MayLeave() && MayQuit());e.Cancel=!leave;exiting=leave;
  };
  window.Closed+=(o,e)=>Life.Shutdown();
  Life.Exit+=(o,e)=>{timer.Stop();if(watcher!=null)watcher.Dispose();DropShortcuts();tray.Visible=false;tray.Dispose();};
  asked=new FileSystemWatcher(dir,"show");asked.Created+=(o,e)=>window.Dispatcher.BeginInvoke(new Action(()=>Safe(()=>{File.Delete(e.FullPath);Restore();})));asked.EnableRaisingEvents=true;
  welcomeReady=ready;
  if(Value("ConnectOnStart")=="1")startUntil=Now+180000;
  Open(!hidden && FirstRun()?WelcomePage:0);Safe(Tick);timer.Start();
  if(!hidden)window.Show();
  Safe(()=>{var taken=ApplyShortcuts();if(taken.Count>0)Note(string.Join(" and ",taken)+(taken.Count>1?" are":" is")+" used by another program. Change it under "+PathOf(6)+".",true);});
 }
 [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
 static int Native(string c){var x=Shade(c);return x.R|x.G<<8|x.B<<16;}
 void TitleBar(){
  Application.Current.RequestedThemeVariant=light?ThemeVariant.Light:ThemeVariant.Dark;
  foreach(var b in Inks.Where(x=>x.Key[0]=='#'))Application.Current.Resources["c_"+b.Key.Substring(1)]=b.Value.Brush;
  if(!Os.Win || window==null)return;
  // Windows 11 can match the title bar to the window. Earlier versions refuse, which is fine.
  Action paint=()=>{var h=window.TryGetPlatformHandle();if(h==null)return;int back=Native("#000000"),text=Native("#CFC9C0");DwmSetWindowAttribute(h.Handle,35,ref back,4);DwmSetWindowAttribute(h.Handle,36,ref text,4);};
  if(window.IsVisible)paint();else window.Opened+=(o,e)=>paint();
 }

 // ---- The helper: the engine, with rights on Windows and as this user elsewhere
 static readonly string installed=Places.Installed,bundle=Places.Bundled;
 static string checkedFiles="";static bool checkedSame;
 bool Current(){
  if(Os.Mac)return false;
  if(!Os.Win)return File.Exists(bundle) && HasObscura();
  try{
   var a=new FileInfo(bundle);var b=new FileInfo(installed);if(!a.Exists || !b.Exists || !WindowsSetup.TasksExist() || WindowsUpgrade.OldIsBack())return false;
   var there=WindowsSetup.InstalledVersion();var me=Assembly.GetExecutingAssembly().GetName().Version;if(there!=null && there>new Version(me.Major,me.Minor,me.Build))return true;
   // The file is large, so it is only read again when one of them changed.
   string look=a.Length+"|"+a.LastWriteTimeUtc.Ticks+"|"+b.Length+"|"+b.LastWriteTimeUtc.Ticks;
   if(look!=checkedFiles){checkedSame=a.Length==b.Length && Files.Hash(a.FullName)==Files.Hash(b.FullName);checkedFiles=look;}
   return checkedSame;
  }catch(Exception){return false;}
 }
 // There is a helper, but from another version. Everything that was set up is still there.
 bool Outdated {get{return !ready && Os.Win && File.Exists(installed);}}
 string HelperFirst {get{return (Outdated?"Update":"Set up")+" the background helper first.";}}
 static Version HelperVersion(){return Os.Win?WindowsSetup.InstalledVersion():File.Exists(installed)?Assembly.GetExecutingAssembly().GetName().Version:null;}
 // It goes on by itself, so a change that is under way is finished when this window closes.
 static void StartHelper(bool monitor){
  if(Os.Win){
   using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),"/Run /TN \""+(monitor?Places.MonitorTask:Places.Task)+"\""){UseShellExecute=false,CreateNoWindow=true}))
    if(!monitor && p.WaitForExit(1500) && p.ExitCode!=0)throw new Exception("Unable to start the VPN task. Run setup again.");
   return;
  }
  var how=new ProcessStartInfo("/bin/sh"){UseShellExecute=false};
  foreach(var a in new[]{"-c","exec setsid -f \"$@\" </dev/null >/dev/null 2>&1","sh",bundle,monitor?"--monitor":"--job"})how.ArgumentList.Add(a);
  using(Process.Start(how)){}
 }
 void Install(){
  if(Os.Mac)throw new Exception("On a Mac only Obscura's own app can control its VPN, so there is no helper to set up.");
  if(!Os.Win)throw new Exception(HasObscura()?"hopscura-engine is missing. Unpack the whole download again.":"Install Obscura first. It is at obscura.net.");
  if(installing || busy)return;
  if(!File.Exists(bundle))throw new Exception("Keep "+Places.EngineFile+" beside Hopscura.exe.");
  Elevate(new[]{"--setup"},ok=>{ready=ok && Current();Note(ready?"Background helper ready.":(File.Exists(installed)?"The helper was not updated.":"Setup did not finish."),!ready);});
 }
 // One Windows prompt. Throws when the person declines it. "done" gets true when it succeeded.
 void Elevate(string[] arguments,Action<bool> done){
  if(!Os.Win)throw new Exception("Only on Windows.");
  if(installing)throw new Exception("Wait for the current task to finish.");
  var how=new ProcessStartInfo(bundle){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
  foreach(var a in arguments)how.ArgumentList.Add(a);
  Process process;try{process=Process.Start(how);}catch(Win32Exception){throw new Exception("Windows did not give permission, so nothing was changed.");}
  installing=true;setup.IsEnabled=false;
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
  timer.Tick+=(o,e)=>{if(!process.HasExited)return;timer.Stop();installing=false;setup.IsEnabled=true;lastMonitor=0;
   bool ok=process.ExitCode==0;process.Dispose();Safe(()=>done(ok));};
  timer.Start();
 }
 bool Running(){
  var r=runNow=Read("run.json");if(Now-Num(r,"time")>1200000)return false;
  if(Num(r,"done")>0)return Math.Abs(Now-Num(r,"done"))<1500;
  // The system can give the id of an ended run to another program.
  try{using(var p=Process.GetProcessById((int)Num(r,"pid")))return p.ProcessName.StartsWith(Places.EngineName,StringComparison.OrdinalIgnoreCase);}
  catch(ArgumentException){return false;}catch(Exception){return true;}
 }
 static bool HasObscura(){return Platform.Here.ObscuraInstalled();}
 void Uninstall(){
  if(busy || installing)throw new Exception("Wait for the current task to finish.");
  if(!Ask("Remove the background helper?\n\nThis turns off the kill switch, restores Obscura's own DNS, unblocks every entry server and turns off strict mode.","Remove",true))return;
  int answer=Choose("Also delete what Hopscura saved? This removes your profiles, favourites and history. It cannot be undone.",true,"Delete it","Keep it");
  if(answer<0)return;
  Elevate(new[]{"--remove"},ok=>{
   ready=Current();state=new Map();
   if(!ok){Note("Not fully removed. Nothing you saved was deleted. Try again.",true);return;}
   StartWithWindows(false);if(answer==0){Registry.CurrentUser.DeleteSubKeyTree(HK,false);if(Os.Win)WindowsRegistry.ForgetOld();}
   Open(0);Note("Removed. Delete this folder to finish.");
  });
  Note("Removing…");
 }

 // ---- On Linux the kill switch is Obscura's own: always on from connecting until you disconnect.
 void OwnKillCard(){
  var box=Box(content);
  Text(box,"Kill switch",17,White,true);
  Hint(box,Os.Mac?"Obscura's own app has the kill switch on a Mac.":"Obscura has its own on Linux. It is always on while the VPN is connected or trying to reconnect, so programs cannot use your normal connection. Disconnect to use the internet without the VPN.");
  killAbout=Text(box,"",14,Muted);killAbout.Margin=new Thickness(0,8,0,0);killOwn=true;if(!Os.Mac)ObscuraRow(LocalCard(),ObscuraRows.Last());UpdateKill();
 }
 bool killOwn;
 void UpdateOwnKill(){
  if(killAbout==null || !killOwn)return;
  string now=S(state,"killSwitch");killAbout.Foreground=B(now=="blocking"?Amber:now=="on"?Good:Muted);
  killAbout.Text=Os.Mac?"":now=="blocking"?"Blocking now. Obscura is trying to reconnect.":now=="on"?"On.":"Ready. Starts with the next connection.";
 }

 // ---- Shortcuts for the whole PC, on Windows
 static uint[] Keys(string text){
  if(!Os.Win)return null;
  uint mods=0,count=0;var parts=text.Split('+');
  foreach(var p in parts.Take(parts.Length-1)){
   uint m=p=="Alt"?1u:p=="Ctrl"?2u:p=="Shift"?4u:p=="Win"?8u:0u;
   if(m==0 || (mods&m)!=0)return null;
   mods|=m;count++;
  }
  string last=parts[parts.Length-1];
  bool function=Regex.IsMatch(last,@"\AF([1-9]|1[01])\z"),plain=Regex.IsMatch(last,@"\A[A-Z0-9]\z");
  if(!function && !plain || (mods&11)==0 || (plain && count<2) || text=="Alt+F4")return null;
  return new[]{mods,function?0x6Fu+uint.Parse(last.Substring(1)):(uint)last[0]};       // The numbers Windows has for keys
 }
 IntPtr keyWindow;
 // Returns the shortcuts another program already uses.
 List<string> ApplyShortcuts(){
  var taken=new List<string>();if(!Os.Win || preview)return taken;
  if(keyWindow==IntPtr.Zero){
   var h=window.TryGetPlatformHandle();if(h==null)return taken;
   keyWindow=h.Handle;Win32Properties.AddWndProcHookCallback(window,OnShortcut);
  }
  var saved=Shortcuts(Value("Hotkeys"));
  for(int i=0;i<ShortcutIds.Length;i++){
   UnregisterHotKey(keyWindow,i+1);
   string text=S(saved,ShortcutIds[i]);if(text=="")continue;
   var k=Keys(text);if(!RegisterHotKey(keyWindow,i+1,k[0]|0x4000,k[1]))taken.Add(text);     // 0x4000: holding it down counts once.
  }
  return taken;
 }
 void DropShortcuts(){if(keyWindow!=IntPtr.Zero)for(int i=0;i<ShortcutIds.Length;i++)UnregisterHotKey(keyWindow,i+1);}
 IntPtr OnShortcut(IntPtr hwnd,uint message,IntPtr id,IntPtr data,ref bool handled){
  if(message!=0x0312)return IntPtr.Zero;
  handled=true;int n=(int)id;
  FromTray(()=>{
   if(busy){if(n==1){CancelJob();return;}throw new Exception("A VPN task is already running.");}
   if(n==1){if(CanConnect)ConnectNow();else if(VpnActive)Send(new Map{{"action","disconnect"}});else throw new Exception("Waiting for the VPN status.");}
   else if(n==2){if(S(state,"state")!="connected")throw new Exception("Connect first.");NewExit();}
   else if(n==3)Send(new Map{{"action","dns"},{"mode",S(Dns,"health")=="paused"?"resume":"pause"},{"minutes",5}});
   else if(n==4)SwitchCity();
   else if(n==5)NewEntry();
   else if(n==6){if(Paused)ConnectNow();else PauseVpn(AddTime);}
  });
  return IntPtr.Zero;
 }

 // ---- The tray icon
 Forms.NotifyIcon tray;string trayLook="";bool balloonAnswers;
 readonly Dictionary<string,WindowIcon> trayIcons=new Dictionary<string,WindowIcon>();
 static WindowIcon Dot(string color){
  var made=new RenderTargetBitmap(new PixelSize(64,64));
  using(var stream=AssetLoader.Open(Brand))using(var brand=new Bitmap(stream))using(var dc=made.CreateDrawingContext()){
   dc.DrawImage(brand,new Rect(0,0,64,64));
   if(color!=null){dc.DrawEllipse(new SolidColorBrush(Color.Parse("#000000")),null,new Point(47,47),17,17);dc.DrawEllipse(new SolidColorBrush(Color.Parse(color)),null,new Point(47,47),12,12);}
  }
  return new WindowIcon(made);
 }
 void BuildTray(){
  trayIcons["off"]=Dot(null);trayIcons["on"]=Dot("#FFF4D9");trayIcons["warn"]=Dot("#FFC94A");
  tray=new Forms.NotifyIcon{Text="Hopscura",Icon=trayIcons["off"],Click=Restore,Visible=true,
   BalloonTipClicked=()=>Safe(()=>{if(balloonAnswers && Offer!=null)Answer(true);else Restore();balloonAnswers=false;})};
 }
 // The menu shows without asking first, so it is kept up to date.
 void UpdateTray(){
  if(tray==null)return;
  string text="Hopscura: "+TrayStatus(),icon=Held?"warn":S(state,"state")!="connected"?"off":S(state,"health")=="slow"?"warn":"on";
  string look=icon+text+busy+ready+(Offer!=null)+LastProfile()+string.Join(",",Names())+Value("Favourites")+S(Dns,"health")+OfficialOpen+PausedTill+SignIn+Value("BlockedExits");
  if(trayLook==look)return;
  trayLook=look;tray.Text=text;tray.Icon=trayIcons[icon];
  var items=new Forms.ToolStripItemCollection();FillTray(items);tray.Fill(items);
 }
 static string StartFile {get{return Path.Combine(Path.GetDirectoryName(Places.Settings),"autostart","hopscura.desktop");}}
 static bool StartsWithWindows(){return Os.Win?WindowsRegistry.StartsAtSignIn():!Os.Mac && File.Exists(StartFile);}
 static void StartWithWindows(bool on){
  if(Os.Win){WindowsRegistry.StartAtSignIn(on,Environment.ProcessPath);return;}
  if(Os.Mac)throw new Exception("Not on a Mac yet.");
  if(!on){File.Delete(StartFile);return;}
  Directory.CreateDirectory(Path.GetDirectoryName(StartFile));
  File.WriteAllText(StartFile,"[Desktop Entry]\nType=Application\nName=Hopscura\nExec=\""+Environment.ProcessPath+"\" --tray\nTryExec="+Environment.ProcessPath+"\nIcon=hopscura\n");
 }
}
