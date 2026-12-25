using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Every page with made-up data as a picture, dark and light, small and large, and how long each takes to open.
partial class Desktop {
 int Pictures(string to1){
  Directory.CreateDirectory(to1);asShown=true;scene="connected";Directory.CreateDirectory(dir);Build();tray=new Forms.NotifyIcon();ApplyLook();
  window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(-9000,0);window.ShowInTaskbar=window.ShowActivated=false;window.Show();Pump();
  var r=Find<Grid>("Root");
  Action<string,int,int> snap=(name,w,h)=>{window.Width=w;window.Height=h;Pump();window.UpdateLayout();Pump();
   var pic=new RenderTargetBitmap(new PixelSize(w,h));pic.Render(window);pic.Save(Path.Combine(to1,name+".png"));};
  Action<string> all=tag=>{int w=tag=="small"?920:tag=="large"?1380:1070,h=tag=="small"?720:tag=="large"?1000:760;
   foreach(int p in NavOrder){Fresh(p,0);snap(tag+"-"+Pages[p].ToLowerInvariant().Replace(' ','-'),w,h);}
   Fresh(1,3);snap(tag+"-form",w,h);Fresh(1,4);snap(tag+"-private",w,h);foreach(int i in new[]{0,1,2})  {Fresh(WelcomePage,i);snap(tag+"-welcome-"+(i+1),w,h);}};
  PlainWindow.KeyLast=true;Fresh(DnsPage,0);snap("keys-dns",1070,760);IntoPage();snap("keys-dns",1070,760);Fresh(0,0);IntoPage();snap("keys-overview",1070,760);places[2].Focus(NavigationMethod.Tab);snap("keys-sidebar",1070,760);PlainWindow.KeyLast=false;all("dark");Recolour(true);TitleBar();all("light");Recolour(false);TitleBar();all("small");zoom=1.5;Scale(r);all("large");zoom=1;Scale(r);
  foreach(var s in new[]{"disconnected","blocked","setup","busy"}){scene=s;Fresh(0,0);snap(s+"-overview",1070,760);Fresh(DnsPage,0);snap(s+"-dns",1070,760);}
  scene="connected";window.Width=1070;window.Height=760;Pump();
  using(var times=new StreamWriter(Path.Combine(to1,"times.txt"))){
   foreach(int p in NavOrder){var t=new double[9];for(int i=0;i<9;i++){Open(p==0?1:0);window.UpdateLayout();var c=Stopwatch.StartNew();Open(p);window.UpdateLayout();t[i]=c.Elapsed.TotalMilliseconds;Pump();}Array.Sort(t);times.WriteLine(Pages[p].PadRight(18)+t[4].ToString("0.0")+" ms");}
   var tick=new double[200];Open(0);for(int i=0;i<200;i++){var c=Stopwatch.StartNew();UpdatePage();window.UpdateLayout();tick[i]=c.Elapsed.TotalMilliseconds;}Array.Sort(tick);times.WriteLine("Overview, each second: "+tick[100].ToString("0.00")+" ms");
   GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();times.WriteLine("memory: "+GC.GetTotalMemory(true)/1048576+" MB managed, "+Process.GetCurrentProcess().WorkingSet64/1048576+" MB in use");
  }
  return 0;
 }
}
