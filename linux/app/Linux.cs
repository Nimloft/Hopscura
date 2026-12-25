using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

[assembly:AssemblyInformationalVersion("1.6.0")]

public sealed class App:Application {
 public override void Initialize(){Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);}
 public override void OnFrameworkInitializationCompleted(){new Desktop().Run(Desktop.Arguments.Contains("--tray"));base.OnFrameworkInitializationCompleted();}
}

namespace Hopscura {public sealed partial class MainWindow:PlainWindow {public MainWindow(){Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);}}}

// What the pages in gui/ leave to Windows, done the Linux way. tools/linux-app.ps1 takes the Windows versions out.
partial class Desktop {
 readonly string dir=RegistryKey.State;
 const string Tool="/usr/lib/hopscura/run.ps1";
 static readonly string bundle=installed;
 internal static string[] Arguments=new string[0];
 // Fluent System Icons, an open font. tools/linux-app.ps1 puts its codes in the place of Windows'.
 static FontFamily Signs {get{return new FontFamily("avares://FluentIcons.Resources.Avalonia/Assets#Seagull Fluent Icons");}}
 static FontFamily Inter {get{return new FontFamily("fonts:Inter#Inter");}}

 // ---- Starting
 [STAThread] static int Main(string[] args){
  Arguments=args;RegistryKey.Hold(RegistryKey.State);
  // One at a time. A second one asks the first to show its window. The lock goes when the process ends.
  string ask=Path.Combine(RegistryKey.State,"show");
  try{only=new FileStream(Path.Combine(RegistryKey.State,"app.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
  catch(IOException){if(!args.Contains("--tray"))File.WriteAllText(ask,"");return 0;}
  File.Delete(ask);
  return AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args,ShutdownMode.OnExplicitShutdown);
 }
 static FileStream only;FileSystemWatcher asked;
 internal static IClassicDesktopStyleApplicationLifetime Life {get{return (IClassicDesktopStyleApplicationLifetime)Application.Current.ApplicationLifetime;}}
 void Leave1(){Life.Shutdown();}
 void Build(){
  foreach(var c in Shades)B("#"+c);TitleBar();                 // The window needs its colours before it is made.
  window=shared=PlainWindow.Main=new MainWindow();
  window.SizeChanged+=ResizeHero;
  window.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.K && e.KeyModifiers==KeyModifiers.Control){e.Handled=true;Safe(Search);}else if(OnKey(e.Key,e.KeyModifiers,true))e.Handled=true;};
  window.KeyDown+=(o,e)=>{if(OnKey(e.Key,e.KeyModifiers,false))e.Handled=true;};
  Find<Button>("Search").Click+=(o,e)=>Safe(Search);
  content=Find<StackPanel>("ContentArea");notice=Find<TextBlock>("Notice");setup=Find<Button>("Setup");cancel=Find<Button>("Cancel");
  using(var stream=AssetLoader.Open(new Uri("avares://hopscura-desktop/brand.png")))Find<Image>("Brand").Source=new Bitmap(stream);
  using(var stream=AssetLoader.Open(new Uri("avares://hopscura-desktop/brand.png")))window.Icon=new WindowIcon(stream);
  var nav=Find<StackPanel>("Nav");
  for(int i=0;i<Groups.Length;i++){
   int target=Groups[i][0];
   var btn=Btn(nav,"",()=>Open(target));places[i]=btn;btn.ToolTip=PlaceHints[i]+" (Ctrl+"+(i+1)+")";btn.Style=(Style)window.FindResource("NavItem");
   btn.HorizontalAlignment=HorizontalAlignment.Stretch;btn.HorizontalContentAlignment=HorizontalAlignment.Left;btn.Padding=new Thickness(13,8,10,8);Named(btn,PlaceNames[i]);btn.Margin=new Thickness(0,0,0,4);
   var line=new StackPanel{Orientation=Orientation.Horizontal};
   var icon=Text(line,Icons[target==DnsPage?5:target],16,Muted);icon.FontFamily=Glyphs;icon.Margin=new Thickness(0,0,12,0);
   icon.SetBinding(TextBlock.ForegroundProperty,new Avalonia.Data.Binding("Foreground"){Source=btn});
   var caption=Text(line,PlaceNames[i],14,White,true);caption.SetBinding(TextBlock.ForegroundProperty,new Avalonia.Data.Binding("Foreground"){Source=btn});
   btn.Content=line;
  }
  setup.Click+=(o,e)=>Safe(Install);
  Find<Button>("Update").Click+=(o,e)=>Safe(()=>Browse("https://github.com/"+Releases));
  Find<Button>("Website").Click+=(o,e)=>Safe(()=>Browse("https://nimloft.com/"));
  cancel.Click+=(o,e)=>Safe(CancelJob);
 }
 static void Browse(string address){using(Process.Start(new ProcessStartInfo("xdg-open"){ArgumentList={address},UseShellExecute=false})){}}
 internal void Run(bool hidden){
  RegistryKey.Hold(dir);Build();
  // Such as a full disk. Say so and stay open.
  Dispatcher.UIThread.UnhandledException+=(o,e)=>{e.Handled=true;Note(e.Exception.Message,true);};
  ApplyLook();Application.Current.ActualThemeVariantChanged+=(o,e)=>{};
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
   bool leave=false;Safe(()=>leave=MayLeave());e.Cancel=!leave;exiting=leave;
  };
  window.Closed+=(o,e)=>Life.Shutdown();
  Life.Exit+=(o,e)=>{timer.Stop();if(watcher!=null)watcher.Dispose();tray.Visible=false;tray.Dispose();};
  asked=new FileSystemWatcher(dir,"show");asked.Created+=(o,e)=>window.Dispatcher.BeginInvoke(new Action(()=>Safe(()=>{File.Delete(e.FullPath);Restore();})));asked.EnableRaisingEvents=true;
  welcomeReady=ready;
  if(Value("ConnectOnStart")=="1")startUntil=Now+180000;
  Open(!hidden && FirstRun()?WelcomePage:0);Safe(Tick);timer.Start();
  if(!hidden)window.Show();
 }
 void TitleBar(){Application.Current.RequestedThemeVariant=light?ThemeVariant.Light:ThemeVariant.Dark;foreach(var b in Inks.Where(x=>x.Key[0]=='#'))Application.Current.Resources["c_"+b.Key.Substring(1)]=b.Value.Brush;}

 // ---- The helper: linux/run.ps1, as this user. It is there once Hopscura is installed.
 static readonly string installed="/usr/lib/hopscura";
 bool Current(){return File.Exists(Tool) && HasObscura();}
 // On its own, so a change that is under way is finished when this window closes.
 static Process Hidden(string exe,string args){
  var p=new ProcessStartInfo("/bin/sh"){UseShellExecute=false};
  foreach(var a in new[]{"-c","exec setsid -f /usr/lib/hopscura/desktop/hopscura-engine -NoProfile -NonInteractive -File \"$@\" </dev/null >/dev/null 2>&1","sh",Tool})p.ArgumentList.Add(a);
  if(args.Contains("Monitor"))p.ArgumentList.Add("-Monitor");
  return Process.Start(p);
 }
 void Install(){throw new Exception(HasObscura()?"Install Hopscura first: run sudo ./install.sh in its folder.":"Install Obscura first. It is at obscura.net.");}
 void Elevate(string arguments,Action<bool> done){throw new Exception("Not on Linux yet.");}
 void Uninstall(){throw new Exception("To remove Hopscura, run sudo ./install.sh remove in its folder.");}
 bool Running(){
  var r=runNow=Read("run.json");if(Now-Num(r,"time")>1200000)return false;
  if(Num(r,"done")>0)return Math.Abs(Now-Num(r,"done"))<1500;
  try{return File.ReadAllText("/proc/"+Num(r,"pid")+"/comm").Trim()=="hopscura-engine";}catch(IOException){return false;}
 }
 static bool HasObscura(){return File.Exists("/usr/bin/obscura");}

 // ---- Not on Linux yet: the official app's window and shortcuts for the whole PC
 bool OfficialOpen {get{return false;}}
 void OpenOfficial(){throw new Exception("Open Obscura from your apps.");}
 void CloseOfficial(){}
 static uint[] Keys(string text){return null;}
 List<string> ApplyShortcuts(){return new List<string>();}
 void ShortcutCard(){}

 // ---- The kill switch is Obscura's own: always on from connecting until you disconnect.
 void KillCard(){
  var box=Box(content);
  Text(box,"Kill switch",17,White,true);
  Hint(box,"Obscura has its own on Linux. It is always on while the VPN is connected or trying to reconnect, so programs cannot use your normal connection. Disconnect to use the internet without the VPN.");
  killAbout=Text(box,"",14,Muted);killAbout.Margin=new Thickness(0,8,0,0);UpdateKill();
 }
 void UpdateKill(){
  if(killAbout==null)return;
  string now=S(state,"killSwitch");killAbout.Foreground=B(now=="blocking"?Amber:now=="on"?Good:Muted);
  killAbout.Text=now=="blocking"?"Blocking now. Obscura is trying to reconnect.":now=="on"?"On.":"Ready. Starts with the next connection.";
 }
 void KillOff(){if(Ask("Disconnect the VPN? Programs then use your normal connection.","Disconnect"))Send(new Map{{"action","disconnect"}});}
 void KillOn(bool lan){}

 // ---- The tray icon
 Forms.NotifyIcon tray;string trayLook="";bool balloonAnswers;
 readonly Dictionary<string,WindowIcon> trayIcons=new Dictionary<string,WindowIcon>();
 static WindowIcon Dot(string color){
  var made=new RenderTargetBitmap(new PixelSize(64,64));
  using(var stream=AssetLoader.Open(new Uri("avares://hopscura-desktop/brand.png")))using(var brand=new Bitmap(stream))using(var dc=made.CreateDrawingContext()){
   dc.DrawImage(brand,new Rect(0,0,64,64));
   if(color!=null){dc.DrawEllipse(new SolidColorBrush(Color.Parse("#111112")),null,new Point(47,47),17,17);dc.DrawEllipse(new SolidColorBrush(Color.Parse(color)),null,new Point(47,47),12,12);}
  }
  return new WindowIcon(made);
 }
 void BuildTray(){
  trayIcons["off"]=Dot(null);trayIcons["on"]=Dot("#69D697");trayIcons["warn"]=Dot("#FFBA5C");
  tray=new Forms.NotifyIcon{Text="Hopscura",Icon=trayIcons["off"],Click=Restore,Visible=true,
   BalloonTipClicked=()=>Safe(()=>{if(balloonAnswers && Offer!=null)Answer(true);else Restore();balloonAnswers=false;})};
 }
 // Linux shows the menu without asking first, so it is kept up to date.
 void UpdateTray(){
  if(tray==null)return;
  string text="Hopscura: "+TrayStatus(),icon=Held?"warn":S(state,"state")!="connected"?"off":S(state,"health")=="slow"?"warn":"on";
  string look=icon+text+busy+ready+(Offer!=null)+LastProfile()+string.Join(",",Names())+Value("Favourites")+S(Dns,"health");
  if(trayLook==look)return;
  trayLook=look;tray.Text=text;tray.Icon=trayIcons[icon];
  var items=new Forms.ToolStripItemCollection();FillTray(items);tray.Fill(items);
 }
 static string StartFile {get{return Path.Combine(Path.GetDirectoryName(RegistryKey.Settings),"autostart","hopscura.desktop");}}
 static bool StartsWithWindows(){return File.Exists(StartFile);}
 static void StartWithWindows(bool on){
  if(!on){File.Delete(StartFile);return;}
  Directory.CreateDirectory(Path.GetDirectoryName(StartFile));
  File.WriteAllText(StartFile,"[Desktop Entry]\nType=Application\nName=Hopscura\nExec=hopscura-desktop --tray\nTryExec=hopscura-desktop\nIcon=hopscura\n");
 }
}
