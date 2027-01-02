using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {
// dotnet run --project src/Tools -- <what>        Runs on Windows and Linux, and builds for both on either.
//   package                       the downloads: the Windows ZIP, the Stream Deck plugin and the Linux archive
//   publish <system> <folder>     only the programs, for win-x64, linux-x64, osx-arm64 or osx-x64
//   dnsproxy                      fetches dnsproxy for Windows into build/
//   ui [scene ...]                presses every button, list, search result and tray item in a copy of the app that reaches nothing. On Linux
//                                 it needs Xvfb
//   copy <system> <folder>        that copy of the app, to run on another computer: Hopscura <scene>, pictures=<folder> or docs=<folder>
//   notes                         what CHANGELOG.md says about this version, for the release
//   hosts [--all]                 checks the list of companies behind entry servers against the servers Obscura has now
static class Tools {
 const string Plugin="com.nimloft.obscura.sdPlugin";
 static readonly DateTime Day=DateTime.UtcNow.Date;
 static string root,build;
 static string At(params string[] parts){return Path.Combine(new[]{root}.Concat(parts).ToArray());}

 static int Main(string[] args){
  root=Directory.GetCurrentDirectory();while(!File.Exists(Path.Combine(root,"src","Directory.Build.props"))){root=Path.GetDirectoryName(root);if(root==null){Console.Error.WriteLine("Run this in the source folder.");return 1;}}
  build=At("build");
  try{
   switch(args.FirstOrDefault()){
    case "package":Package();return 0;
    case "publish" when args.Length==3:Publish(args[1],Path.GetFullPath(args[2]));return 0;
    case "dnsproxy":Console.WriteLine(DnsProxyFile());return 0;
    case "ui":return Press(args.Skip(1).ToArray());
    case "copy" when args.Length==3:Copy(args[1],Path.GetFullPath(args[2]));return 0;
    case "notes":Console.Write(Notes(File.ReadAllText(At("CHANGELOG.md")),Version("src/Directory.Build.props",@"<Version>(\d+\.\d+\.\d+)</Version>")));return 0;
    case "hosts":CheckHosts(args.Contains("--all"));return 0;
   }
   Console.Error.WriteLine("package | publish <win-x64|linux-x64|osx-arm64|osx-x64> <folder> | dnsproxy | ui | copy <system> <folder> | notes | hosts [--all]");return 1;
  }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
 }

 // ---- Building
 static void Publish(string system,string to){
  if(Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any())throw new Exception(to+" is not empty.");
  // One file each, with .NET inside. What Avalonia draws with stays beside the app, so nothing has to be unpacked at the start.
  foreach(var project in new[]{"Terminal","App"})
   Run("dotnet","publish",At("src",project,project+".csproj"),"-c","Release","-r",system,"--self-contained","-v","q","-p:PublishSingleFile=true","-p:DebugType=none","-o",to);
  foreach(var f in Directory.GetFiles(to))if(f.EndsWith(".pdb") || Path.GetFileName(f).StartsWith("createdump"))File.Delete(f);
 }
 static void Run(string file,params string[] arguments){
  var how=new ProcessStartInfo(file){UseShellExecute=false};foreach(var a in arguments)how.ArgumentList.Add(a);how.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]=how.Environment["DOTNET_NOLOGO"]="1";
  using(var p=Process.Start(how)){p.WaitForExit();if(p.ExitCode!=0)throw new Exception(file+" "+arguments[0]+" failed.");}
 }
 static string Version(string file,string pattern){
  var m=Regex.Match(File.ReadAllText(At(file.Split('/'))),pattern);if(!m.Success)throw new Exception("No version found in "+file);return m.Groups[1].Value;
 }
 static void Package(){
  string version=Version("src/Directory.Build.props",@"<Version>(\d+\.\d+\.\d+)</Version>");
  // Stream Deck wants a fourth number. In a release it is 0.
  foreach(var x in new[]{(Plugin+"/manifest.json","\"Version\"\\s*:\\s*\"(\\d+\\.\\d+\\.\\d+)\\.0\""),("CHANGELOG.md",@"## Hopscura (\d+\.\d+\.\d+)")})
   if(Version(x.Item1,x.Item2)!=version)throw new Exception(x.Item1+" is "+Version(x.Item1,x.Item2)+", but the app is "+version);
  if(Directory.Exists(build))foreach(var d in new[]{"win-x64","linux-x64"})if(Directory.Exists(Path.Combine(build,d)))Directory.Delete(Path.Combine(build,d),true);
  string win=Path.Combine(build,"win-x64"),linux=Path.Combine(build,"linux-x64"),proxy=DnsProxyFile(),proxyLicense=At(Plugin,"elevated","dnsproxy-LICENSE.txt");
  Publish("win-x64",win);Publish("linux-x64",linux);
  string engine=Path.Combine(win,"hopscura-engine.exe");

  // The plugin has the helper in it, so it works without the app.
  var plugin=Tree(At(Plugin),Plugin);plugin[Plugin+"/elevated/hopscura-engine.exe"]=engine;plugin[Plugin+"/elevated/"+Path.GetFileName(proxy)]=proxy;Licenses(plugin,Plugin+"/elevated/licenses/","win-x64",false);
  Zip("com.nimloft.obscura.streamDeckPlugin",plugin);

  var app=Tree(win,"");app[Path.GetFileName(proxy)]=proxy;app["licenses/dnsproxy-LICENSE.txt"]=proxyLicense;Licenses(app,"licenses/","win-x64",true);
  foreach(var f in new[]{"README.md","CHANGELOG.md","LICENSE"})app[f]=At(f);foreach(var f in Tree(At("docs"),"docs"))app[f.Key]=f.Value;
  Zip("Hopscura-"+version+"-Windows-x64.zip",app);

  string name="Hopscura-"+version+"-Linux-x64";var all=Tree(linux,name+"/app");foreach(var f in Directory.GetFiles(At("src","Linux")))all[name+"/"+Path.GetFileName(f)]=f;
  all[name+"/hopscura.png"]=At("src","App","brand.png");all[name+"/LICENSE"]=At("LICENSE");all[name+"/CHANGELOG.md"]=At("CHANGELOG.md");Licenses(all,name+"/licenses/","linux-x64",true);
  // The other guide is not in this download.
  string guide=Path.Combine(build,"linux-README.md");File.WriteAllText(guide,File.ReadAllText(At("docs","linux.md")).Replace("(terminal.md","(https://github.com/Nimloft/Hopscura/blob/main/docs/terminal.md"));all[name+"/README.md"]=guide;
  Tar(name+".tar.gz",all,new[]{"install.sh","entry-rules","dns-rules","app/Hopscura","app/hopscura-engine"}.Select(x=>name+"/"+x).ToHashSet());
  File.WriteAllText(At(name+".tar.gz.sha256"),Hash(At(name+".tar.gz"))+"  "+name+".tar.gz\n");
  // Last, so that a warning is seen. It does not stop the release.
  try{CheckHosts(false);}catch(Exception e){Console.WriteLine("WARNING: the companies of the entry servers were not checked: "+e.Message);}
 }

 // ---- Packing: name in the archive, and the file
 static SortedDictionary<string,string> Tree(string folder,string under){
  var all=new SortedDictionary<string,string>(StringComparer.Ordinal);
  foreach(var f in Directory.GetFiles(folder,"*",SearchOption.AllDirectories))all[(under==""?"":under+"/")+Path.GetRelativePath(folder,f).Replace('\\','/')]=f;return all;
 }
 // What the programs are built from: our list, and the notices that come with the packages.
 static void Licenses(IDictionary<string,string> to,string under,string system,bool drawing){
  to[under+"README.txt"]=At("src","licenses.txt");var assets=Js.Object(File.ReadAllText(At("src","App","obj","project.assets.json")));
  string packages=assets.O("packageFolders").First().Key,os=system.StartsWith("win")?"win32":"linux";
  Action<string,string> add=(id,version)=>{
   string from=Path.Combine(packages,id,version);int n=0;
   if(Directory.Exists(from))foreach(var f in Directory.GetFiles(from)){string plain=Path.GetFileNameWithoutExtension(f).ToLowerInvariant();if(plain=="license" || plain=="third-party-notices"){to[under+id+"-"+plain+".txt"]=f;n++;}}
   if(n==0)throw new Exception("The licence of "+id+" was not found in "+from);
  };
  // The runtime inside the programs: its version is in the list of what was downloaded for them.
  var down=assets.O("project").O("frameworks").First().Value as JsonObject;string runtime="microsoft.netcore.app.runtime."+system;
  var one=down.Rows("downloadDependencies").FirstOrDefault(x=>x.S("name").Equals(runtime,StringComparison.OrdinalIgnoreCase));
  string v=one!=null?Regex.Match(one.S("version"),@"\d+\.\d+\.\d+").Value:Directory.GetDirectories(Path.Combine(packages,runtime)).Select(d=>new Version(Path.GetFileName(d))).Max().ToString();
  add(runtime,v);if(!drawing)return;
  foreach(var id in new[]{"skiasharp.nativeassets."+os,"harfbuzzsharp.nativeassets."+os}.Concat(os=="win32"?new[]{"avalonia.angle.windows.natives"}:new string[0])){
   var used=assets.O("libraries").Select(x=>x.Key).FirstOrDefault(k=>k.StartsWith(id+"/",StringComparison.OrdinalIgnoreCase));if(used==null)throw new Exception(id+" is not in the app any more.");add(id,used.Split('/')[1]);
  }
 }
 static string Hash(string file){using(var s=File.OpenRead(file))return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();}
 static void Zip(string name,SortedDictionary<string,string> files){
  string to=At(name);File.Delete(to);
  using(var zip=ZipFile.Open(to,ZipArchiveMode.Create))foreach(var f in files){
   var entry=zip.CreateEntry(f.Key,CompressionLevel.Optimal);entry.LastWriteTime=new DateTimeOffset(Day,TimeSpan.Zero);entry.ExternalAttributes=0;using(var o=entry.Open())using(var i=File.OpenRead(f.Value))i.CopyTo(o);
  }
  Console.WriteLine(Hash(to)+"  "+name);
 }
 // No user name or build times in the file.
 static void Tar(string name,SortedDictionary<string,string> files,HashSet<string> programs){
  string to=At(name);using(var o=File.Create(to))using(var gzip=new GZipStream(o,CompressionLevel.Optimal))using(var tar=new TarWriter(gzip,TarEntryFormat.Ustar)){
   var made=new HashSet<string>();
   foreach(var f in files){
    var parts=f.Key.Split('/');for(int i=1;i<parts.Length;i++){string d=string.Join("/",parts.Take(i))+"/";if(made.Add(d))tar.WriteEntry(new UstarTarEntry(TarEntryType.Directory,d){Mode=(UnixFileMode)493,ModificationTime=Day});}
    using(var i=File.OpenRead(f.Value))tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile,f.Key){Mode=(UnixFileMode)(programs.Contains(f.Key)?493:420),ModificationTime=Day,DataStream=i});
   }
  }
  foreach(var p in programs)if(!files.ContainsKey(p))throw new Exception(p+" is missing.");
  Console.WriteLine(Hash(to)+"  "+name);
 }

 // ---- The app's test
 // A copy of the app in which settings, programs, the internet, questions and the helper are replaced by the stand-ins in PressAll.cs.
 static void Pressable(string to){
  string own="$0",none="if(Fake.Folder!=\"\")return;";
  var changes=new[]{
   (@"Microsoft\.Win32\.Registry\.(?=[GSCL])","Fake."),(@"(?<![\w.])Registry\.(?=[GSCL])","Fake."),(@"(?<![\w.])Process\.Start\(","Fake.Start("),(@"Process\.GetProcessesByName\(","Fake.None("),(@"Clipboard\.SetText\(","Fake.Clip("),
   (@"\b(dialog|d)\.ShowDialog\(window\)","Fake.File($1)"),(@"WebRequest\.Create\(","Fake.Web("),(@"new WebClient\(\)","Fake.Client()"),(@"System\.Net\.Dns\.GetHostAddresses\(","Fake.Lookup("),
   (@"int Choose\(string message,bool danger,params string\[\] actions\)\{",own+"if(Fake.Folder!=\"\")return Fake.Choose(message,actions);"),(@"void Tip\(string title,string text\)\{",own+"if(Fake.Folder!=\"\"){Fake.Did(\"tip \"+title);return;}"),(@"string AskText\(string title,[^)]*\)\{",own+"if(Fake.Folder!=\"\")return Fake.Type(title,check);"),(@"static string Pull\(Release what,[^{]*\{",own+"if(Fake.Folder!=\"\")return Fake.Pull(percent);"),(@"static void Drop\(ContextMenu menu,Button under\)\{",own+"Fake.Did(\"menu\");"+none),
   (@"void ShowSearch\(List<Hit> places\)\{",own+"Fake.Did(\"search\");"+none),(@"void ShowMini\(bool \w+\)\{",own+"Fake.Did(\"mini window\");"+none),(@"void Restore\(\)\{",own+"Fake.Did(\"show the window\");"+none),
   (@"if\(!Os\.Win \|\| preview\)return taken;","if(Fake.Folder!=\"\")return taken;"),(@"void Safe\(Action a\)\{try\{a\(\);\}catch\(Exception e\)\{",own+"Fake.Caught(e);"),
   (@"try\{a\(\);if\(page==0\)UpdateOverview\(\);\}\s*catch\(Exception e\)\{",own+"Fake.Caught(e);"),(@"WindowsRegistry\.StartAtSignIn\(","Fake.AtSignIn("),
   (@"new Desktop\(\)\.Run\(Desktop\.Arguments\.Contains\(""--tray""\)\);","Environment.Exit(new Desktop().Pressed(Desktop.Arguments[0]));"),(@"Hopscura\.Import\.Once\(\);",""),(@"public static class Registry \{","public static class RealRegistry {")};
  var used=new HashSet<string>();Directory.CreateDirectory(to);
  foreach(var f in Directory.GetFiles(At("src","App"))){
   string name=Path.GetFileName(f);if(!name.EndsWith(".cs")){File.Copy(f,Path.Combine(to,name));continue;}
   string t=File.ReadAllText(f);foreach(var (a,b) in changes){if(name=="Adapter.cs" && !a.Contains("static class Registry"))continue;string n=Regex.Replace(t,a,b);if(n!=t)used.Add(a);t=n;}
   if(name!="Adapter.cs" && Regex.IsMatch(t,@"(?<!Fake)(?<![\w.])Registry\.|(?<!Fake\.)(?<![\w.])Process\.Start\(|Clipboard\.Set|(?<!Fake\.)WebRequest\.Create"))throw new Exception(name+" still reaches the system.");
   File.WriteAllText(Path.Combine(to,name),t);
  }
  foreach(var (a,b) in changes)if(!used.Contains(a))throw new Exception("The app no longer has: "+a);
  foreach(var f in Tree(At("src","App","fonts"),"fonts")){string font=Path.Combine(to,f.Key);Directory.CreateDirectory(Path.GetDirectoryName(font));File.Copy(f.Value,font);}
  foreach(var f in Directory.GetFiles(At("src","Tests","Ui")))File.Copy(f,Path.Combine(to,Path.GetFileName(f)));
 }
 // Beside the engine, as in the source folder.
 static string PressableApp(string work){
  foreach(var f in Tree(At("src","Engine"),""))if(!Regex.IsMatch(f.Key,"^(bin|obj)/")){string to=Path.Combine(work,"src","Engine",f.Key);Directory.CreateDirectory(Path.GetDirectoryName(to));File.Copy(f.Value,to);}
  // As administrator, Hopscura ignores the folder of a test. GitHub's Windows computers always are, and then all scenes would share one.
  string os=Path.Combine(work,"src","Engine","Os.cs"),had=File.ReadAllText(os),now=had.Replace("Elevated=Os.Win && Environment.IsPrivilegedProcess","Elevated=false");if(now==had)throw new Exception("Os.cs no longer says who is administrator.");File.WriteAllText(os,now);
  string app=Path.Combine(work,"src","App");File.Copy(At("src","Directory.Build.props"),Path.Combine(work,"src","Directory.Build.props"));Pressable(app);return Path.Combine(app,"App.csproj");
 }
 static void Copy(string system,string to){
  string work=Path.Combine(Path.GetTempPath(),"hopscura-copy-"+Guid.NewGuid().ToString("N"));
  try{Run("dotnet","publish",PressableApp(work),"-c","Release","-r",system,"--self-contained","-v","q","-p:DebugType=none","-o",to);}finally{if(Directory.Exists(work))Directory.Delete(work,true);}
 }
 // Links to other files of the project work on the release's page too.
 static string Notes(string all,string version){
  all=all.Replace("\r\n","\n");var m=Regex.Match(all,@"(?ms)^## Hopscura "+Regex.Escape(version)+@"\n(.*?)(?=^## |\z)");if(!m.Success || m.Groups[1].Value.Trim()=="")throw new Exception("CHANGELOG.md says nothing about "+version);
  return Regex.Replace(m.Groups[1].Value.Trim(),@"\]\((?!https?:|#)([^)]+)\)","](https://github.com/Nimloft/Hopscura/blob/main/$1)")+"\n";
 }
 static int Press(string[] scenes){
  scenes=scenes.Select(s=>s.Contains('=')?s.Split('=',2)[0]+"="+Path.GetFullPath(s.Split('=',2)[1]):s).ToArray();if(scenes.Length==0)scenes=new[]{"connected","disconnected","blocked","setup","busy","tips","hosts"};
  string work=Path.Combine(Path.GetTempPath(),"hopscura-ui-"+Guid.NewGuid().ToString("N"));var all=new List<(string,Process,Process,string)>();
  try{
   string built=Path.Combine(work,"built");Run("dotnet","build",PressableApp(work),"-c","Release","-v","q","-o",built);
   foreach(var scene in scenes){
    string folder=Path.Combine(work,scene.Split('=')[0]);foreach(var d in new[]{"test","config","state"})Directory.CreateDirectory(Path.Combine(folder,d));
    var how=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};how.ArgumentList.Add(Path.Combine(built,"Hopscura.dll"));how.ArgumentList.Add(scene);
    how.Environment["HOPSCURA_TEST"]=Path.Combine(folder,"test");how.Environment["HOPSCURA_HOME"]=folder;Process x=null;
    if(!Os.Win){
     var s=new ProcessStartInfo("Xvfb"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in new[]{"-displayfd","1","-screen","0","1200x900x24"})s.ArgumentList.Add(a);x=Process.Start(s);
     string free=x.StandardOutput.ReadLine();if(string.IsNullOrEmpty(free))throw new Exception("Xvfb did not start: "+x.StandardError.ReadToEnd());string display=":"+free;      // It picks a free screen itself, so two runs at once do not share one.
     how.Environment["DISPLAY"]=display;how.Environment.Remove("WAYLAND_DISPLAY");how.Environment.Remove("DBUS_SESSION_BUS_ADDRESS");how.Environment["XDG_CONFIG_HOME"]=Path.Combine(folder,"config");how.Environment["XDG_STATE_HOME"]=Path.Combine(folder,"state");
    }
    all.Add((scene,null,x,folder));int at=all.Count-1;System.Threading.Thread.Sleep(Os.Win?0:300);var p=Process.Start(how);all[at]=(scene,p,x,folder);
   }
   int presses=0,bad=0;
   foreach(var (scene,p,x,folder) in all){
    var o=p.StandardOutput.ReadToEndAsync();var e=p.StandardError.ReadToEndAsync();if(!p.WaitForExit(600000)){p.Kill(true);p.WaitForExit();}
    string result=Files.TryRead(Path.Combine(folder,"test","result.txt"));var wrong=result.Split('\n').Where(l=>Regex.IsMatch(l,"^(BUG|DEAD)")).ToList();
    if(p.ExitCode!=0 || wrong.Count>0 || (result=="" && !scene.Contains('='))){bad++;Console.WriteLine(scene+": exit code "+p.ExitCode+"\n"+string.Join("\n",wrong)+"\n"+string.Join("\n",(o.Result+e.Result).Split('\n').Take(12)));}
    foreach(Match m in Regex.Matches(result,@"(?m)^PRESSED\s+(\d+)"))presses+=int.Parse(m.Groups[1].Value);
   }
   Console.WriteLine(bad==0?"UI checks passed: "+presses+" presses in "+scenes.Length+" scenes":bad+" of "+scenes.Length+" scenes went wrong");return bad==0?0:1;
  }finally{
   foreach(var (scene,p,x,folder) in all)foreach(var y in new[]{p,x})if(y!=null)try{if(!y.HasExited)y.Kill(true);}catch(InvalidOperationException){}
   try{Directory.Delete(work,true);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
 }

 // ---- dnsproxy for Windows: the version and hash that the helper accepts
 static string DnsProxyFile(){
  string name=Path.GetFileName(WindowsDns.ProxyFile),version=Regex.Match(name,@"\d+\.\d+\.\d+").Value,to=Path.Combine(build,name);
  if(File.Exists(to) && Hash(to).Equals(WindowsSetup.ProxyHash,StringComparison.OrdinalIgnoreCase))return to;
  Directory.CreateDirectory(build);byte[] zip;using(var web=new HttpClient())zip=web.GetByteArrayAsync("https://github.com/AdguardTeam/dnsproxy/releases/download/v"+version+"/dnsproxy-windows-amd64-v"+version+".zip").Result;
  using(var z=new ZipArchive(new MemoryStream(zip)))using(var i=z.GetEntry("windows-amd64/dnsproxy.exe").Open())using(var o=File.Create(to+".new"))i.CopyTo(o);
  if(!Hash(to+".new").Equals(WindowsSetup.ProxyHash,StringComparison.OrdinalIgnoreCase)){File.Delete(to+".new");throw new Exception("dnsproxy "+version+" does not have the expected SHA-256.");}
  File.Move(to+".new",to,true);return to;
 }

 // ---- The companies behind entry servers. For one that is not in the list, says which network announces its address, from RIPEstat.
 static void CheckHosts(bool every){
  using(var web=new HttpClient{Timeout=TimeSpan.FromSeconds(20)}){
   var servers=Js.Rows(Js.Parse(web.GetStringAsync(Engine.Api+"/relays").Result)).ToList();if(servers.Count==0)throw new Exception("The server list is empty.");int unknown=0;
   foreach(var s in servers){
    string listed=Net.EntryHost(s.S("ip_v4"));if(listed=="")unknown++;if(listed!="" && !every)continue;string who;
    try{var d=Js.Object(web.GetStringAsync("https://stat.ripe.net/data/prefix-overview/data.json?resource="+s.S("ip_v4")).Result).O("data");who=d.S("resource")+"  "+string.Join(", ",d.Rows("asns").Select(a=>a.S("holder")));}catch(Exception){who="no answer from RIPEstat";}
    Console.WriteLine(s.S("id")+"  "+s.S("ip_v4")+"  "+(listed==""?"not in the list":listed)+"  |  "+who);
   }
   Console.WriteLine(unknown>0?"WARNING: "+unknown+" of "+servers.Count+" entry servers have no known company. Add their networks to EntryHosts in src/Engine/Net.cs.":"The company of all "+servers.Count+" entry servers is known.");
  }
 }
}
}
