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
 // Without the event loop of the app, a part that changed can keep its old size.
 void Afresh(Grid r){foreach(var c in Under(r))c.InvalidateMeasure();window.UpdateLayout();}
 // The places for the map, which the other pictures of Overview go without.
 void Mapped(){Catalog();Open(0);UpdatePage();}
 int Pictures(string to1){
  // Off the screen, a window without a largest size grows at every layout, until a page comes out empty.
  Directory.CreateDirectory(to1);asShown=true;scene="connected";Directory.CreateDirectory(dir);Build();tray=new Forms.NotifyIcon();ApplyLook();
  window.MaxWidth=window.Width;window.MaxHeight=window.Height;window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(-9000,0);window.ShowInTaskbar=window.ShowActivated=false;window.Show();Pump();
  var r=Find<Grid>("Root");
  r.Background=window.Background;r.HorizontalAlignment=HorizontalAlignment.Left;r.VerticalAlignment=VerticalAlignment.Top;
  // Drawn at that size, whatever size the window got. With larger text, less fits in the same window.
  Action<string,int,int> snap=(name,w,h)=>{r.Width=w/zoom;r.Height=h/zoom;Pump();Afresh(r);Pump();
   var pic=new RenderTargetBitmap(new PixelSize(w,h),new Vector(96*zoom,96*zoom));pic.Render(r);pic.Save(Path.Combine(to1,name+".png"));};
  Action<string> all=tag=>{int w=tag=="small"?920:tag=="large"?1280:tag=="wide"?1700:1200,h=tag=="small"?720:tag=="large"?840:tag=="wide"?950:800;
   foreach(int p in NavOrder){Fresh(p,0);if(p==0)Mapped();snap(tag+"-"+Pages[p].ToLowerInvariant().Replace(' ','-'),w,h);}
   Fresh(1,3);snap(tag+"-form",w,h);Fresh(1,4);snap(tag+"-private",w,h);for(int i=0;i<Steps.Length;i++){Fresh(WelcomePage,i);snap(tag+"-welcome-"+(i+1),w,h);}};
  PlainWindow.KeyLast=true;Fresh(DnsPage,0);snap("keys-dns",1200,800);IntoPage();snap("keys-dns",1200,800);Fresh(0,0);IntoPage();snap("keys-overview",1200,800);places[2].Focus(NavigationMethod.Tab);snap("keys-head",1200,800);PlainWindow.KeyLast=false;all("dark");Recolour(true);TitleBar();all("light");Recolour(false);TitleBar();all("small");all("wide");zoom=Larger=1.5;all("large");zoom=Larger=1;
  foreach(var s in new[]{"disconnected","blocked","setup","busy"}){scene=s;Fresh(0,0);Mapped();snap(s+"-overview",1200,800);Fresh(DnsPage,0);snap(s+"-dns",1200,800);}
  // A pause, a profile with cities, and the list of cities over the page.
  foreach(bool bright in new[]{false,true}){
   Recolour(bright);string tag=bright?"light-":"dark-";
   scene="disconnected";Fresh(0,0);state["pausedUntil"]=Now+900000;UpdateOverview();snap(tag+"paused",1200,800);Open(1);UpdatePage();snap(tag+"paused-bar",1200,800);
   Fresh(0,0);state["signIn"]="maybe";state["network"]="Hotel";Save("Favourites",new[]{new Map{{"id","nl-ams"},{"kind","city"},{"city","Amsterdam"},{"country","NL"}},new Map{{"id","ie-dub"},{"kind","city"},{"city","Dublin"},{"country","IE"},{"name","Streaming"}},new Map{{"id","mullvad-nl-ams-wg-006"},{"server","nl-ams-wg-006"},{"city","Amsterdam"},{"country","NL"}}});Open(0);UpdateOverview();snap(tag+"sign-in",1200,800);
   Save("BlockedExits",new[]{new Map{{"id","mullvad-ie-dub-wg-101"},{"server","ie-dub-wg-101"},{"city","Dublin"},{"country","IE"}}});Open(1);snap(tag+"never",1070,1000);
   Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Schedules","[{\"id\":\"a1\",\"time\":\"08:30\",\"days\":\"1111100\",\"kind\":\"disconnect\"},{\"id\":\"a2\",\"time\":\"12:30\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":90}]");Open(AutoPage);Lay();Under(content).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="Edit 12:30").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));snap(tag+"schedule",1070,900);editor=null;
   {Fresh(0,0);Mapped();Note("Profile saved.");snap(tag+"word",1200,800);var small=MiniCard(()=>{},()=>{});UpdateMini();small.HorizontalAlignment=HorizontalAlignment.Center;small.VerticalAlignment=VerticalAlignment.Top;Grid.SetRowSpan(small,9);r.Children.Add(small);snap(tag+"mini",1200,800);r.Children.Remove(small);miniName=null;}
   {Fresh(0,0);TextBox line;var ask=TypeCard("Pause for how long?",PauseHint,"","Pause",t=>PauseLength(t),t=>{},out line,PauseExample);ask.Width=440;ask.HorizontalAlignment=HorizontalAlignment.Center;ask.VerticalAlignment=VerticalAlignment.Top;Grid.SetColumnSpan(ask,9);Grid.SetRowSpan(ask,9);r.Children.Add(ask);Pump();Under(ask).OfType<Button>().First(b=>"Pause".Equals(b.Content)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));snap(tag+"question",1200,800);r.Children.Remove(ask);}
   scene="connected";Fresh(1,0);SomeExits();Fake.SetValue("HKEY_CURRENT_USER\\"+HK+"\\Profiles","Trip","{\"where\":\"Countries\",\"countries\":\"DE\",\"cities\":\"nl-ams,us-bir\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}");
   Open(1);EditProfile("Trip");snap(tag+"cities-form",1200,800);editor=null;Fresh(0,0);TextBox typed;var card=SearchCard(h=>{},out typed,PlaceHits(false));card.Width=608;card.HorizontalAlignment=HorizontalAlignment.Center;card.VerticalAlignment=VerticalAlignment.Top;Grid.SetColumnSpan(card,9);Grid.SetRowSpan(card,9);r.Children.Add(card);
   snap(tag+"cities",1200,800);typed.Text="ams";snap(tag+"cities-typed",1200,800);r.Children.Remove(card);Directory.Delete(Path.Combine(dir,"catalog"),true);
  }
  Recolour(false);
  scene="connected";window.Width=1070;window.Height=760;Pump();
  using(var times=new StreamWriter(Path.Combine(to1,"times.txt"))){
   foreach(int p in NavOrder){var t=new double[9];for(int i=0;i<9;i++){Open(p==0?1:0);window.UpdateLayout();var c=Stopwatch.StartNew();Open(p);window.UpdateLayout();t[i]=c.Elapsed.TotalMilliseconds;Pump();}Array.Sort(t);times.WriteLine(Pages[p].PadRight(18)+t[4].ToString("0.0")+" ms");}
   var tick=new double[200];Open(0);for(int i=0;i<200;i++){var c=Stopwatch.StartNew();UpdatePage();window.UpdateLayout();tick[i]=c.Elapsed.TotalMilliseconds;}Array.Sort(tick);times.WriteLine("Overview, each second: "+tick[100].ToString("0.00")+" ms");
   GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();times.WriteLine("memory: "+GC.GetTotalMemory(true)/1048576+" MB managed, "+Process.GetCurrentProcess().WorkingSet64/1048576+" MB in use");
  }
  return 0;
 }
 // "reach=folder" has only Profiles, with the maps, and Programs and times.
 int Reached(string to1){
  Directory.CreateDirectory(to1);asShown=true;scene="connected";Directory.CreateDirectory(dir);Build();tray=new Forms.NotifyIcon();ApplyLook();int bad=0;
  window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(-9000,0);window.ShowInTaskbar=window.ShowActivated=false;window.Show();Pump();
  Action<string,int,int> snap=(name,w,h)=>{window.Width=w;window.Height=h;for(int i=0;i<6;i++){Pump();window.UpdateLayout();}using(var pic=new RenderTargetBitmap(new PixelSize(w,h))){pic.Render(window);pic.Save(Path.Combine(to1,name+".png"));}};
  // Two profiles with their maps, at the sizes people use. They fill the page, and nobody has to scroll for them.
  foreach(var (tag,w,h,bright) in new[]{("dark-reach",1151,779,false),("light-reach",1151,779,true),("small-reach",920,720,false),("wide-reach",1700,950,false)}){
   scene="connected";Recolour(bright);Fresh(1,0);ManyExits();string own="HKEY_CURRENT_USER\\"+HK+"\\Profiles";foreach(string n in Names())new FakeKey(own).DeleteValue(n,false);
   Fake.SetValue(own,Mine,"{\"where\":\"International\",\"privacy\":true,\"separate\":true,\"owned\":true,\"dns\":{\"provider\":\"cloudflare\"}}");Fake.SetValue(own,"Max-privacy","{\"where\":\"Countries\",\"countries\":\"CH,EE,FI,PL\",\"relay\":{\"only\":\"CH,CZ,PL\",\"exclude\":\"\"},\"privacy\":true,\"separate\":true,\"owned\":true,\"strict\":true,\"hosts\":\"DataPacket\"}");
   Open(1);snap(tag,w,h);if(reachMaps.Count!=2 || !reachMaps[0].IsVisible || Find<ScrollViewer>("Scroll").Extent.Height>Find<ScrollViewer>("Scroll").Viewport.Height+1){bad++;Console.WriteLine("BUG reach: "+tag);}Console.WriteLine(tag+": maps of "+(reachMaps.Count==0?0:reachMaps[0].Height)+", page "+Find<ScrollViewer>("Scroll").Extent.Height+" of "+Find<ScrollViewer>("Scroll").Viewport.Height);
   Directory.Delete(Path.Combine(dir,"catalog"),true);cities=null;
  }
  // The maps and the chart are there in the first moment, without waiting for something else to change the page.
  foreach(int p in new[]{1,ActivityPage}){
   Recolour(false);Fresh(0,0);ManyExits();if(p==1)foreach(string n in Names())new FakeKey("HKEY_CURRENT_USER\\"+HK+"\\Profiles").DeleteValue(n,false);
   else File.WriteAllLines(F("routes.ndjson"),new[]{"{\"ms\":30,\"time\":"+Now+",\"entry\":\"BE\",\"country\":\"NL\",\"relay\":\"BRU-001\",\"exit\":\"x\"}"});
   File.Delete(EventFile);window.Width=1151;window.Height=779;for(int i=0;i<6;i++)Pump();
   var clock=Stopwatch.StartNew();Open(p);long made=clock.ElapsedMilliseconds;Func<bool> there=()=>p==1?reachMaps.Count>0 && reachMaps.All(m=>m.IsVisible && m.Bounds.Height>100):chartPlot.Height>LeastChart;
   while(!there() && clock.ElapsedMilliseconds<3000){System.Threading.Thread.Sleep(5);Pump();}
   File.WriteAllText(Path.Combine(to1,"first-"+p+".txt"),"opened in "+made+" ms, complete after "+clock.ElapsedMilliseconds+" ms");
   if(!there()){bad++;Console.WriteLine("BUG reach: "+Pages[p]+" is not complete after "+clock.ElapsedMilliseconds+" ms");}
   Directory.Delete(Path.Combine(dir,"catalog"),true);cities=null;
  }
  Recolour(false);foreach(var (tag,w,h) in new[]{("dark-auto",1151,779),("small-auto",920,720)}){Fresh(AutoPage,0);snap(tag,w,h);if(tag.StartsWith("dark-") && Find<ScrollViewer>("Scroll").Extent.Height>Find<ScrollViewer>("Scroll").Viewport.Height){bad++;Console.WriteLine("BUG reach: "+tag+" scrolls");}}
  // History with and without samples, and the two pages of Protection.
  foreach(var (tag,p,w,h,full) in new[]{("dark-history",ActivityPage,1151,779,true),("small-history",ActivityPage,920,760,true),("dark-history-empty",ActivityPage,1151,779,false),("dark-dns2",DnsPage,1151,779,true),("small-dns2",DnsPage,920,760,true),("dark-kill2",5,1151,779,true),("dark-app2",6,1151,779,true),("small-app2",6,920,760,true)}){
   Fresh(p,0);File.Delete(F("routes.ndjson"));File.Delete(EventFile);
   if(full){
    File.WriteAllLines(F("routes.ndjson"),Enumerable.Range(0,60).Reverse().Select(i=>Json.Serialize(new Map{{"ms",i==14?null:(object)(30+(int)(6*Math.Cos(i*.4))+(i%5)+(i%17==0?17:0))},{"time",Now-i*20000},{"entry","BE"},{"country","NL"},{"relay","BRU-001"},{"exit","nl-ams-wg-006"}})));
    File.WriteAllLines(EventFile,new[]{"{\"k\":\"connected\",\"why\":\"schedule\",\"about\":\"08:30\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\",\"t\":"+(Now-7200000)+"}","{\"k\":\"drop\",\"server\":\"nl-ams-wg-006\",\"t\":"+(Now-3600000)+"}","{\"k\":\"back\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\",\"t\":"+(Now-3540000)+"}"});
   }
   Open(p);snap(tag,w,h);var s=Find<ScrollViewer>("Scroll");if((tag=="dark-dns2" || tag=="dark-kill2" || tag=="dark-app2" || tag=="dark-history-empty") && s.Extent.Height>s.Viewport.Height){bad++;Console.WriteLine("BUG reach: "+tag+" scrolls, "+s.Extent.Height+" of "+s.Viewport.Height);}
  }
  window.Hide();return bad==0?0:1;
 }
 // The window's own frame, on Windows: what each part of the top line is to the system. "frame=folder" also has a picture of the window as it is on the screen.
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
 [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,int[] header,int usage,out IntPtr bits,IntPtr section,int at);
 [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr what);
 [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to,int x,int y,int w,int h,IntPtr from,int fromX,int fromY,int how);
 [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr what);
 [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
 static void OnScreen(PixelPoint at,int w,int h,string to1){
  IntPtr screen=GetDC(IntPtr.Zero),dc=CreateCompatibleDC(screen),bits;var made=CreateDIBSection(screen,new[]{40,w,-h,1|32<<16,0,0,0,0,0,0},0,out bits,IntPtr.Zero,0);var old=SelectObject(dc,made);
  BitBlt(dc,0,0,w,h,screen,at.X,at.Y,0x00CC0020);
  using(var pic=new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888,Avalonia.Platform.AlphaFormat.Opaque,bits,new PixelSize(w,h),new Vector(96,96),w*4))pic.Save(to1);
  SelectObject(dc,old);DeleteObject(made);DeleteDC(dc);ReleaseDC(IntPtr.Zero,screen);
 }
 int Framed(string to1){
  Directory.CreateDirectory(to1);asShown=true;scene="connected";Directory.CreateDirectory(dir);Build();tray=new Forms.NotifyIcon();ApplyLook();int bad=0;
  window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(80,60);window.ShowActivated=false;window.Topmost=true;window.Show();Fresh(0,0);Mapped();
  var handle=window.TryGetPlatformHandle().Handle;var said=new List<string>{"size "+window.Bounds.Size+" inside "+window.ClientSize+" frame "+window.WindowDecorationMargin};
  Action<int,Func<bool>,string> press=(i,ok,what)=>{((Control)Find<StackPanel>("Captions").Children[i]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));for(var w=Stopwatch.StartNew();w.ElapsedMilliseconds<2000 && !ok();Pump())System.Threading.Thread.Sleep(15);if(!ok()){bad++;Console.WriteLine("BUG frame: "+what);}};
  foreach(bool large in new[]{false,true}){
   if(large)press(1,()=>window.WindowState==WindowState.Maximized,"Maximize does nothing");
   for(var w=Stopwatch.StartNew();w.ElapsedMilliseconds<1500;Pump())System.Threading.Thread.Sleep(15);
   foreach(var (what,wanted) in new (Control,int)[]{(Find<StackPanel>("Logo"),2),(places[1],1),(Find<Button>("Search"),1),((Control)Find<StackPanel>("Captions").Children[0],8),((Control)Find<StackPanel>("Captions").Children[1],9),((Control)Find<StackPanel>("Captions").Children[2],20),(toggle,1)}){
    var p=what.PointToScreen(new Point(what.Bounds.Width/2,what.Bounds.Height/2));int got=(int)SendMessage(handle,0x84,IntPtr.Zero,(IntPtr)((p.Y<<16)|(p.X&0xFFFF)));if(got!=wanted){bad++;Console.WriteLine("BUG frame: "+Words(what)+" is "+got+", not "+wanted);}
   }
   said.Add((large?"maximised":"normal")+": off the screen "+window.OffScreenMargin);OnScreen(window.PointToScreen(new Point(0,0)),(int)(window.ClientSize.Width*window.RenderScaling),(int)(window.ClientSize.Height*window.RenderScaling),Path.Combine(to1,large?"large.png":"normal.png"));
  }
  File.WriteAllLines(Path.Combine(to1,"frame.txt"),said);press(1,()=>window.WindowState==WindowState.Normal,"Restore does nothing");press(0,()=>window.WindowState==WindowState.Minimized,"Minimize does nothing");window.WindowState=WindowState.Normal;Pump();
  bool closing=false;window.Closing+=(o,e)=>{closing=true;e.Cancel=true;};press(2,()=>closing,"Close does nothing");window.Hide();return bad==0?0:1;
 }
 // The pictures in the README. One person's setup, made up, with everything working.
 int ForDocs(string to1){
  Directory.CreateDirectory(to1);asShown=true;scene="connected";Directory.CreateDirectory(dir);Build();tray=new Forms.NotifyIcon();ApplyLook();
  window.MaxWidth=window.Width;window.MaxHeight=window.Height;window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(-9000,0);window.ShowInTaskbar=window.ShowActivated=false;window.Show();Pump();
  string hk="HKEY_CURRENT_USER\\"+HK;Action<string,object> put=(n,v)=>Fake.SetValue(hk,n,v is string?v:Json.Serialize(v));
  Action<int,int> stage=(p,at)=>{
   Fresh(p,at);
   foreach(var x in new[]{"Gaming|{\"where\":\"International\",\"privacy\":true}","Travel|{\"where\":\"Abroad\",\"exclude\":\"FR,US\",\"relay\":{\"only\":\"\",\"exclude\":\"FR,US\"},\"privacy\":true}","Work|{\"where\":\"Abroad\",\"privacy\":true,\"separate\":true,\"strict\":true}"})Fake.SetValue(hk+"\\Profiles",x.Split('|')[0],x.Split('|')[1]);
   put("Favourites",new[]{"nl-ams-wg-006 Amsterdam NL","ie-dub-wg-101 Dublin IE"}.Select(x=>x.Split(' ')).Select(x=>new Map{{"id","mullvad-"+x[0]},{"server",x[0]},{"city",x[1]},{"country",x[2]}}).ToArray());
   put("Benchmarks",Enumerable.Range(0,5).Select(i=>new Map{{"time",Now-i*(i<2?9000000L:70000000L)},{"relay",i%2==0?"BRU-001":"PAR-002"},{"exit",new[]{"nl-ams-wg-006","be-bru-wg-101","de-fra-wg-402","nl-ams-wg-006","ie-dub-wg-101"}[i]},{"id","mullvad-"+new[]{"nl-ams-wg-006","be-bru-wg-101","de-fra-wg-402","nl-ams-wg-006","ie-dub-wg-101"}[i]},{"ms",31+i*4},{"jitter",Math.Round(1.2+i*.4,1)},{"failed",0},{"attempts",5},{"down",i==4?null:(object)(412-i*57)},{"up",i==4?null:(object)(96-i*9)}}).ToArray());
   foreach(var x in new Map{{"port",443},{"killSwitch","on"},{"exitHost","31173"},{"exitOwned",true},{"sampleAt",Now}})state[x.Key]=x.Value;
   Fake.SetValue("HKEY_LOCAL_MACHINE\\"+HK,"RelayPolicy","{\"exclude\":\"FR,US\"}");policy=Parse("{\"exclude\":\"FR,US\"}");
   Fake.SetValue("HKEY_LOCAL_MACHINE\\"+HK,"KillSwitch","{\"on\":true,\"lan\":true}");
   put("PrivacyReport",new Map{{"time",Now-600000},{"server","nl-ams-wg-006"},{"dns",S(Dns,"provider")},{"mullvad",true},{"dnsOk",true},{"checked",2},{"ipv6","none"}});
   File.WriteAllLines(F("routes.ndjson"),Enumerable.Range(0,60).Reverse().Select(i=>Json.Serialize(new Map{{"ms",i==14?null:(object)(30+(int)(6*Math.Cos(i*.4))+(i%5)+(i%17==0?17:0))},{"time",Now-i*20000},{"entry","BE"},{"country","NL"},{"relay","BRU-001"},{"exit","nl-ams-wg-006"}})));
   long day=new DateTimeOffset(DateTime.Today.AddHours(-5.6)).ToUnixTimeMilliseconds();
   File.WriteAllLines(EventFile,new[]{"rotate|||||1500","connected|guard||be-bru-wg-101|Brussels|1460","disconnected|deck||||1390","connected|schedule|08:30|nl-ams-wg-006|Amsterdam|594","dns|app||||512","entry|app||BRU-001|Brussels|300","drop|||nl-ams-wg-006||260","blocking|||||260","back|||nl-ams-wg-006|Amsterdam|259","slow|||nl-ams-wg-006|Amsterdam|95","connected|rotate|4|nl-ams-wg-101|Amsterdam|61","connected|program||be-bru-wg-103|Brussels|12"}.Select((x,i)=>{
    var v=x.Split('|');var e=new Map{{"k",v[0]},{"t",day-long.Parse(v[5])*60000+i}};if(v[1]!="")e["why"]=v[1];if(v[2]!="")e["about"]=v[2];if(v[3]!="")e["server"]=v[3];if(v[4]!="")e["city"]=v[4];if(v[0]=="dns")e["text"]="DNS set to Control D Free";if(v[0]=="slow")e["ms"]=82;return Json.Serialize(e);}));
   Catalog();
   // Two profiles, so there is room for their maps.
   if(p==1 && at==0){ManyExits();foreach(string n in new[]{"Gaming","Work"})new FakeKey(hk+"\\Profiles").DeleteValue(n,false);Fake.SetValue(hk+"\\Profiles","Travel","{\"where\":\"Countries\",\"countries\":\"CH,NL,NO,SE\",\"privacy\":true,\"separate\":true}");}
   Open(p);if(p==1 && at>0)EditProfile("Travel");UpdatePage();Say(FooterText(),false);dot.Background=B("#FF6A33");window.UpdateLayout();
  };
  // As high as what is on the page, unless a height is given. Drawn at that size, whatever size the window got.
  var root=Find<Grid>("Root");root.Background=window.Background;zoom=1;Scale(root);root.HorizontalAlignment=HorizontalAlignment.Left;root.VerticalAlignment=VerticalAlignment.Top;root.Width=1200;
  Action<double> size=high=>{root.Height=high;Pump();Afresh(root);Pump();};
  Action<string,int,int,int> snap=(name,p,at,h)=>{
   stage(p,at);Pump();size(h==0?760:h);
   if(h==0){var scroll=Find<ScrollViewer>("Scroll");h=(int)Math.Max(690,Math.Ceiling(760+scroll.Extent.Height-scroll.Viewport.Height));size(h);}
   if(Shows(barGo) && barText.Bounds.Width<20)throw new Exception("The words on the button in the bar cannot be seen on "+Pages[p]);      // Seen once, after starting on Overview.
   var pic=new RenderTargetBitmap(new PixelSize(1200,h));pic.Render(root);pic.Save(Path.Combine(to1,"desktop-"+name+".png"));
  };
  snap("overview",0,0,800);snap("checks",CheckPage,0,0);snap("dns",DnsPage,0,0);snap("obscura",ObscuraPage,0,0);snap("profiles",1,0,760);snap("profile",1,3,760);snap("timeline",ActivityPage,0,0);snap("welcome",WelcomePage,1,0);
  Recolour(true);TitleBar();snap("light",0,0,800);return 0;
 }
}
