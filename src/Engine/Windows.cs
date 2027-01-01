using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Hopscura {

public static class WindowsRegistry {
 const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run",Old=@"Software\Hopscura";
 // The country set in Windows (Settings > Time & language > Region).
 public static string Home(){return (Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\International\Geo","Name",null) as string??"").ToUpperInvariant();}
 public static object TextScale(){return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Accessibility","TextScaleFactor",null);}
 public static bool StartsAtSignIn(){using(var k=Registry.CurrentUser.OpenSubKey(Run))return k!=null && k.GetValue(Places.Name) is string;}
 public static void StartAtSignIn(bool on,string exe){using(var k=Registry.CurrentUser.CreateSubKey(Run)){if(on)k.SetValue(Places.Name,"\""+exe+"\" --tray");else k.DeleteValue(Places.Name,false);}}
 // What versions before 1.6.0 saved for this user.
 public static Dictionary<string,string> OldSettings(string from=Old){
  var all=new Dictionary<string,string>();
  foreach(var x in new[]{"","Profiles"})using(var k=Registry.CurrentUser.OpenSubKey(x==""?from:from+@"\"+x))if(k!=null)foreach(var n in k.GetValueNames())if(n!="")all[(x==""?"":"profiles/")+n]=Convert.ToString(k.GetValue(n));
  return all;
 }
 public static void ForgetOld(){Registry.CurrentUser.DeleteSubKeyTree(Old,false);}
}

// Obscura's Windows service.
static class ServiceManager {
 public const string Name="Obscura VPN Service";
 [StructLayout(LayoutKind.Sequential)] struct Status {public int Type,State,Accepts,Exit,Specific,Check,Hint;}
 [DllImport("advapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern IntPtr OpenSCManagerW(string machine,string database,uint access);
 [DllImport("advapi32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern IntPtr OpenServiceW(IntPtr manager,string name,uint access);
 [DllImport("advapi32.dll",SetLastError=true)] static extern bool QueryServiceStatus(IntPtr service,out Status status);
 [DllImport("advapi32.dll",SetLastError=true)] static extern bool StartServiceW(IntPtr service,int count,IntPtr arguments);
 [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
 static T With<T>(uint access,Func<IntPtr,T> use,T missing){
  IntPtr m=OpenSCManagerW(null,null,1);if(m==IntPtr.Zero)throw new Win32Exception();
  try{IntPtr s=OpenServiceW(m,Name,access);if(s==IntPtr.Zero){int code=Marshal.GetLastWin32Error();if(code==1060)return missing;throw new Win32Exception(code);}
   try{return use(s);}finally{CloseServiceHandle(s);}}finally{CloseServiceHandle(m);}
 }
 public static string State(){
  int state=With(4,s=>{Status x;if(!QueryServiceStatus(s,out x))throw new Win32Exception();return x.State;},0);
  if(state==0)return "missing";if(state==4)return "running";if(state==2)return "starting";
  return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+Name,"Start",null) as int?==4?"disabled":state==1?"stopped":"stopping";
 }
 public static void Start(){With(0x10,s=>{if(!StartServiceW(s,0,IntPtr.Zero)){int code=Marshal.GetLastWin32Error();if(code!=1056)throw new Win32Exception(code);}return 0;},0);}
}

public sealed class WindowsPlatform:Platform {
 static readonly string Program=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Obscura VPN","obscura.exe");
 public override bool OwnKillSwitch {get{return false;}}
 public override bool ObscuraInstalled(){return Service()!="missing";}
 public override string Service(){return ServiceManager.State();}
 public override void StartService(){ServiceManager.Start();}
 public override string LogFile {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"System32\config\systemprofile\AppData\Local\Obscura\logs\rust-log.ndjson");}}
 public override bool MayControl(){return Places.Elevated && ObscuraInstalled();}

 // ---- The named pipe, the way Obscura's own app talks to the service. The status reply holds the account number: never show it.
 static void Send(Stream s,JsonObject command){var body=Encoding.UTF8.GetBytes(Js.Text(command));var head=BitConverter.GetBytes((uint)body.Length);Array.Reverse(head);s.Write(head,0,4);s.Write(body,0,body.Length);s.Flush();}
 static byte[] Read(Stream s,int count,int ms){
  var b=new byte[count];int done=0;
  while(done<count){
   var t=s.ReadAsync(b,done,count-done);if(ms>0?!t.Wait(ms):!t.Wait(Timeout.Infinite))throw new Exception("The Obscura service took too long to answer.");
   if(t.Result<=0)throw new Exception("The Obscura service closed the connection.");done+=t.Result;
  }
  return b;
 }
 NamedPipeClientStream Open(int ms){
  var pipe=new NamedPipeClientStream(".","obscuravpn",PipeDirection.InOut,PipeOptions.Asynchronous);
  try{pipe.Connect(ms);return pipe;}
  catch(Exception e){
   pipe.Dispose();if(e.GetBaseException() is UnauthorizedAccessException)throw new Exception("The Obscura service refused access. Run as Administrator.");
   if(!ObscuraInstalled())throw new Exception("Obscura VPN is not installed.");
   throw new Exception("The Obscura VPN service is not responding. Check that Obscura is installed and running.");
  }
 }
 public override JsonNode Ask(JsonObject command,int timeoutMs=0){
  using(var pipe=Open(5000)){
   Send(pipe,command);var head=Read(pipe,4,timeoutMs);Array.Reverse(head);uint size=BitConverter.ToUInt32(head,0);if(size>10000000)throw new Exception("The Obscura service reply was too large.");
   return Reply(Encoding.UTF8.GetString(Read(pipe,(int)size,timeoutMs)));
  }
 }
 public static JsonNode Reply(string text){
  var o=Js.Object(text);if(o!=null && o.ContainsKey("Err"))throw new Exception("The Obscura service returned an error: "+(o["Err"] is JsonObject || o["Err"] is JsonArray?"see its app":Js.Plain(o["Err"])));
  if(o==null || !o.ContainsKey("Ok"))throw new Exception("Unexpected reply from the Obscura service. The app may have been updated.");
  return o["Ok"];
 }
 sealed class PipeWatch:IWatch {
  readonly Stream pipe;readonly Task read;readonly Stopwatch clock=Stopwatch.StartNew();
  public PipeWatch(Stream pipe,string version){this.pipe=pipe;Version=version;read=pipe.ReadAsync(new byte[4],0,4);}
  public string Version {get;private set;}public long Age {get{return clock.ElapsedMilliseconds;}}
  public bool Wait(int ms){try{return read.Wait(ms);}catch(AggregateException){return true;}}
  public void Dispose(){pipe.Dispose();}
 }
 public override IWatch Watch(string version){
  var pipe=Open(1000);try{Send(pipe,Js.Make(("getStatus",Js.Make(("knownVersion",version)))));return new PipeWatch(pipe,version);}catch{pipe.Dispose();throw;}
 }

 // ---- Adapters and routes
 [StructLayout(LayoutKind.Sequential)] struct Forward {public uint Dest,Mask,Policy,NextHop,Index,Type,Proto,Age,NextAs,Metric1,Metric2,Metric3,Metric4,Metric5;}
 [DllImport("iphlpapi.dll")] static extern uint GetIpForwardTable(IntPtr table,ref int size,bool sort);
 static List<Forward> Routes(){
  int size=0;GetIpForwardTable(IntPtr.Zero,ref size,false);
  for(int i=0;i<5;i++){
   size+=2048;IntPtr p=Marshal.AllocHGlobal(size);
   try{if(GetIpForwardTable(p,ref size,false)!=0)continue;int n=Marshal.ReadInt32(p),each=Marshal.SizeOf<Forward>();return Enumerable.Range(0,n).Select(k=>Marshal.PtrToStructure<Forward>(p+4+k*each)).ToList();}finally{Marshal.FreeHGlobal(p);}
  }
  return new List<Forward>();
 }
 static string Text(uint ip){return new IPAddress(ip).ToString();}
 static int IndexOf(NetworkInterface n){try{return n.GetIPProperties().GetIPv4Properties().Index;}catch(NetworkInformationException){return -1;}}
 // The adapter that carries the default route outside any VPN tunnel.
 public override Adapter Physical(){
  var cards=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up && !Regex.IsMatch(n.Name+" "+n.Description,"Obscura|WireGuard|Wintun|Mullvad|Nym|TAP-|TUN|Tunnel",RegexOptions.IgnoreCase)).ToList();
  foreach(var r in Routes().Where(r=>r.Dest==0 && r.Mask==0).OrderBy(r=>r.Metric1)){
   var n=cards.FirstOrDefault(c=>IndexOf(c)==(int)r.Index);if(n==null)continue;
   var ip=n.GetIPProperties().UnicastAddresses.Select(a=>a.Address).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254."));
   if(ip!=null)return new Adapter{Ip=ip.ToString(),Name=n.Name,Index=(int)r.Index,Hop=Text(r.NextHop)};
  }
  return null;
 }
 public override long[] Counters(){var n=Net.Tunnel();if(n==null)return null;var s=n.GetIPv4Statistics();return new[]{s.BytesReceived,s.BytesSent};}
 // The name Windows shows for the network. Asked from Windows' list of networks.
 public override string NetworkName(){var c=Connection();return c==null?"":c.GetNetwork().GetName();}
 // Windows checks every network it joins. NA_InternetConnectivityV4 has 1 in it when a page to sign in came back instead.
 public override string Online(){
  var c=Connection();if(c==null)return "none";object v=null;
  try{var bag=c.GetNetwork() as IPropertyBag;if(bag!=null && bag.Read("NA_InternetConnectivityV4",ref v,IntPtr.Zero)==0 && v!=null && (Convert.ToInt64(v)&1)!=0)return "portal";}catch(Exception){}
  return (c.GetConnectivity()&0x440)!=0?"full":"limited";       // The internet over IPv4 or IPv6
 }
 INetworkConnection Connection(){
  var a=Physical();if(a==null)return null;
  var card=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>IndexOf(n)==a.Index);if(card==null)return null;
  var list=(INetworkListManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));
  var all=list.GetNetworkConnections();INetworkConnection c;uint got;
  while(all.Next(1,out c,out got)==0 && got==1)if(c.GetAdapterId()==new Guid(card.Id))return c;
  return null;
 }
 [ComImport,Guid("55272A00-42CB-11CE-8135-00AA004BB851"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IPropertyBag {
  [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string name,[In,Out,MarshalAs(UnmanagedType.Struct)] ref object value,IntPtr log);[PreserveSig] int Write([MarshalAs(UnmanagedType.LPWStr)] string name,[In,MarshalAs(UnmanagedType.Struct)] ref object value);}
 [ComImport,Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"),InterfaceType(ComInterfaceType.InterfaceIsDual)] interface INetworkListManager {
  [return:MarshalAs(UnmanagedType.IUnknown)] object GetNetworks(int flags);[return:MarshalAs(UnmanagedType.IUnknown)] object GetNetwork(Guid id);IEnumNetworkConnections GetNetworkConnections();}
 [ComImport,Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"),InterfaceType(ComInterfaceType.InterfaceIsDual)] interface IEnumNetworkConnections {
  [return:MarshalAs(UnmanagedType.IUnknown)] object NewEnum();[PreserveSig] int Next(uint count,out INetworkConnection next,out uint got);}
 [ComImport,Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"),InterfaceType(ComInterfaceType.InterfaceIsDual)] interface INetworkConnection {
  INetwork GetNetwork();bool IsConnectedToInternet();bool IsConnected();int GetConnectivity();Guid GetConnectionId();Guid GetAdapterId();}
 [ComImport,Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"),InterfaceType(ComInterfaceType.InterfaceIsDual)] interface INetwork {[return:MarshalAs(UnmanagedType.BStr)] string GetName();}
 public override int[] Ping(string source,string[] targets,int timeoutMs,int parallel){return targets.Length==0?new int[0]:Icmp.Ping(source,targets,timeoutMs,parallel);}

 // ---- A rule in Windows Firewall, for Obscura's program only
 static dynamic Firewall(){return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));}
 static dynamic Rule(dynamic fw){foreach(dynamic r in fw.Rules)if((string)r.Name==Places.RuleTitle)return r;return null;}
 static List<string> Addresses(dynamic rule){return ((string)rule.RemoteAddresses).Split(',').Select(x=>x.Split('/')[0].Trim()).Where(x=>x!="").ToList();}
 static bool Ours(dynamic r){return string.Equals((string)r.ApplicationName,Program,StringComparison.OrdinalIgnoreCase) && (int)r.Direction==2 && (int)r.Action==0 && (bool)r.Enabled;}
 public override List<string> SavedBlocks(){
  dynamic r=Rule(Firewall());if(r==null)return null;var all=Addresses(r);
  if(all.Count==0 || all.Contains("*"))throw new RuleEdited();return all;
 }
 public override void SetBlocks(List<string> addresses){
  dynamic fw=Firewall();dynamic old=Rule(fw);
  if(old!=null && !string.Equals((string)old.ApplicationName,Program,StringComparison.OrdinalIgnoreCase))throw new Exception("Unexpected firewall rule owner.");
  if(addresses.Count==0){if(old!=null)fw.Rules.Remove(Places.RuleTitle);if(Rule(Firewall())!=null)throw new Exception("The entry server block is still active.");return;}
  if(!File.Exists(Program))throw new Exception("Standard Obscura executable not found.");
  foreach(int profile in new[]{1,2,4})if(!(bool)fw.FirewallEnabled[profile])throw new Exception("Windows Firewall must be enabled on all profiles.");
  if((int)fw.LocalPolicyModifyState==1)throw new Exception("Windows Firewall must permit local rules on all profiles.");
  string list=string.Join(",",addresses);
  if(old!=null){old.RemoteAddresses=list;old.Direction=2;old.Action=0;old.Profiles=0x7fffffff;old.Enabled=true;}
  else{
   dynamic r=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwRule"));r.Name=Places.RuleTitle;r.Description=Places.Rule;r.ApplicationName=Program;r.Direction=2;r.Action=0;r.Profiles=0x7fffffff;r.RemoteAddresses=list;r.Enabled=true;fw.Rules.Add(r);
  }
  dynamic now=Rule(Firewall());
  if(now==null || !Ours(now) || !new HashSet<string>(Addresses(now)).SetEquals(addresses))throw new Exception("Could not confirm that the entry servers are blocked.");
 }
 public override List<string> ActiveBlocks(out bool enabled){dynamic r=Rule(Firewall());enabled=r!=null && Ours(r);return r==null?new List<string>():Addresses(r);}

 // ---- Kill switch
 public override int KillSet(bool lan,bool rehearse){return KillGate.Set(Program,lan,rehearse);}
 public override int KillCount(){return KillGate.Count();}
 // Windows remembers the lookups that failed during the block, and would keep saying that those sites do not exist.
 public override void KillClear(){KillGate.Clear();try{WinDns.Clear();}catch(Exception){}}

 // ---- Connections opened before the VPN. Closing one makes its program connect again, now through the tunnel.
 // Windows can only do this for IPv4 TCP. The kill switch also stops the rest.
 public static List<Tcp.Connection> Outside(IEnumerable<Tcp.Connection> all,string address,Dictionary<int,string> programs){
  return all.Where(c=>{
   if(c.LocalAddress!=address || !new[]{"Established","SynSent","SynReceived","CloseWait"}.Contains(c.State))return false;
   // Printers, shares and other private addresses are meant to stay outside.
   if(Regex.IsMatch(c.RemoteAddress,@"^(0|10|127|169\.254|192\.168|172\.(1[6-9]|2[0-9]|3[01])|100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7])|22[4-9]|2[3-5][0-9])\."))return false;
   // Obscura's own connection is the tunnel. A program that cannot be named might be it.
   string name;return programs.TryGetValue(c.OwningProcess,out name) && name!="" && !name.Equals("obscura",StringComparison.OrdinalIgnoreCase);
  }).ToList();
 }
 public override void CloseOutside(Action<string> say){
  try{
   var a=Physical();if(a==null)return;var programs=new Dictionary<int,string>();foreach(var p in Process.GetProcesses())using(p)programs[p.Id]=p.ProcessName;
   var old=Outside(Tcp.List(),a.Ip,programs);if(old.Count==0)return;
   int closed=old.Count(c=>Tcp.Close(c.LocalAddress,c.LocalPort,c.RemoteAddress,c.RemotePort)==0);say("Closed "+closed+" of "+old.Count+" connections that were open outside the VPN.");
  }catch(Exception e){say("Connections opened before the VPN may still be outside it: "+e.Message);}
 }

 // ---- Local networks behind the router. Windows sends the network this PC is on past the VPN by itself. Every other private range
 // goes into the tunnel. Obscura has a setting for this, but on Windows it does nothing, so Hopscura adds routes. They are wider than
 // the tunnel's own address and its DNS server, so those stay inside. Windows forgets them on a restart.
 static readonly string[][] Ranges={new[]{"10.0.0.0/8","255.0.0.0"},new[]{"172.16.0.0/12","255.240.0.0"},new[]{"192.168.0.0/16","255.255.0.0"}};
 static void Netsh(params string[] a){
  var how=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"netsh.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};foreach(var x in a)how.ArgumentList.Add(x);
  using(var p=Process.Start(how)){p.StandardOutput.ReadToEnd();p.WaitForExit();if(p.ExitCode!=0)throw new Exception("Windows refused a network setting ("+p.ExitCode+").");}
 }
 internal static void NetshDns(params string[] a){Netsh(new[]{"dnsclient"}.Concat(a).ToArray());}
 // Routes that a version before 1.6.0 made.
 public static void TakeLan(Values machine){
  var router=Platform.Here.Physical();if(router==null)return;
  var mine=Ranges.Where(range=>Routes().Any(x=>Text(x.Dest)+"/"+Text(x.Mask)==range[0].Split('/')[0]+"/"+range[1] && x.Index==router.Index && Text(x.NextHop)==router.Hop)).Select(range=>Js.Make(("range",range[0]),("index",router.Index),("hop",router.Hop))).ToList();
  if(mine.Count>0)machine.Set("LanRoutes",Js.Of(mine));
 }
 public override void SyncLan(bool connected,Values machine){
  var router=connected && LanAccess(machine)?Physical():null;if(router!=null && (router.Hop=="" || router.Hop=="0.0.0.0"))router=null;
  var mine=machine.Rows("LanRoutes");var there=Routes();var kept=new List<JsonObject>();
  foreach(var r in mine){
   var range=Ranges.FirstOrDefault(x=>x[0]==r.S("range"));if(range==null)continue;
   bool alive=there.Any(x=>Text(x.Dest)+"/"+Text(x.Mask)==range[0].Split('/')[0]+"/"+range[1] && x.Index==r.L("index") && Text(x.NextHop)==r.S("hop"));if(!alive)continue;
   if(router!=null && r.L("index")==router.Index && r.S("hop")==router.Hop)kept.Add(r);
   else Netsh("interface","ipv4","delete","route","prefix="+range[0],"interface="+r.S("index"),"nexthop="+r.S("hop"),"store=active");
  }
  if(router!=null)foreach(var range in Ranges){
   if(kept.Any(k=>k.S("range")==range[0]) || Routes().Any(x=>Text(x.Dest)+"/"+Text(x.Mask)==range[0].Split('/')[0]+"/"+range[1]))continue;       // Somebody else made one: theirs wins.
   Netsh("interface","ipv4","add","route","prefix="+range[0],"interface="+router.Index,"nexthop="+router.Hop,"metric=4711","store=active");kept.Add(Js.Make(("range",range[0]),("index",router.Index),("hop",router.Hop)));
  }
  if(mine.Count>0 || kept.Count>0)machine.Set("LanRoutes",Js.Of(kept));
 }

 public override DnsBackend Dns(Engine engine){return new WindowsDns(engine,new WinDns());}
 public override bool JobBusy(){return WindowsSetup.TaskState(Places.Task)=="running";}
 public override void StartJob(){WindowsSetup.RunTask(Places.Task);}
}

// Windows' own DNS settings.
public sealed class WinDns:IWinDns {
 const string Policy=@"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig\{fb157da8-6578-4f53-81ea-0a9168e96c1f}",Service="Dnscache";
 [DllImport("dnsapi.dll")] static extern bool DnsFlushResolverCache();
 [DllImport("dnsapi.dll",CharSet=CharSet.Unicode)] static extern int DnsQuery_W(string name,ushort type,uint options,IntPtr extra,out IntPtr results,IntPtr reserved);
 [DllImport("dnsapi.dll")] static extern void DnsRecordListFree(IntPtr list,int kind);
 public static void Clear(){DnsFlushResolverCache();}
 public void Flush(){Clear();}
 public string Rule(){using(var k=Registry.LocalMachine.OpenSubKey(Policy))return k==null?null:k.GetValue("GenericDNSServers") as string??"";}
 public void Point(string servers){using(var k=Registry.LocalMachine.OpenSubKey(Policy,true)){if(k==null)throw new Exception("Obscura is not connected.");k.SetValue("GenericDNSServers",servers,RegistryValueKind.String);}}
 static List<string> ServersOf(NetworkInterface n){return n==null?new List<string>():n.GetIPProperties().DnsAddresses.Where(a=>a.AddressFamily==AddressFamily.InterNetwork).Select(a=>a.ToString()).ToList();}
 public List<string> TunnelServers(){return ServersOf(Net.Tunnel());}
 public List<string> LanServers(){var a=Platform.Here.Physical();return a==null?new List<string>():ServersOf(NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.Name==a.Name));}
 public bool CanEncrypt {get{return Environment.OSVersion.Version.Build>=20348;}}
 public Dictionary<string,Doh> AllKnown(){
  var all=new Dictionary<string,Doh>();
  dynamic wmi=((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator"))).ConnectServer(".",@"root\StandardCimv2");
  foreach(dynamic x in wmi.ExecQuery("SELECT * FROM MSFT_DNSClientDohServerAddress"))all[(string)x.Properties_.Item("ServerAddress").Value]=new Doh{Template=Convert.ToString(x.Properties_.Item("DohTemplate").Value),Auto=Convert.ToBoolean(x.Properties_.Item("AutoUpgrade").Value),Fallback=Convert.ToBoolean(x.Properties_.Item("AllowFallbackToUdp").Value)};
  return all;
 }
 public Doh Known(string ip){Doh d;return AllKnown().TryGetValue(ip,out d)?d:null;}
 // Null forgets it. What Windows then has is read back: a lookup may never go out readable because a setting was not taken.
 public void Teach(string ip,Doh how){
  if(Known(ip)!=null)WindowsPlatform.NetshDns("delete","encryption","server="+ip);
  if(how==null)return;
  WindowsPlatform.NetshDns("add","encryption","server="+ip,"dohtemplate="+how.Template,"autoupgrade="+(how.Auto?"yes":"no"),"udpfallback="+(how.Fallback?"yes":"no"));
  var now=Known(ip);if(now==null || now.Template!=how.Template || now.Auto!=how.Auto || now.Fallback!=how.Fallback)throw new Exception("Windows did not take the setting for encrypted DNS.");
 }
 public bool? Resolve(string name){
  IntPtr list;int code=DnsQuery_W(name,1,0x48,IntPtr.Zero,out list,IntPtr.Zero);        // Past the cache and the hosts file
  if(list!=IntPtr.Zero)DnsRecordListFree(list,1);
  return code==0?true:code==9003 || code==9501?false:(bool?)null;
 }
 public bool ServiceExists(){return WindowsSetup.TaskState(Places.DnsTask)!="";}
 public bool ServiceRunning(){return WindowsSetup.TaskState(Places.DnsTask)=="running";}
 public void StartService(){WindowsSetup.RegisterDns();WindowsSetup.RunTask(Places.DnsTask);}
 public void StopService(){WindowsSetup.StopTask(Places.DnsTask);}
 public void RemoveService(){WindowsSetup.DeleteTask(Places.DnsTask);}
}
}
