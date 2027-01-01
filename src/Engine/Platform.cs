using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Hopscura {

public sealed class Adapter {public string Ip="",Name="",Hop="";public int Index;}
// A status request that Obscura only answers when something changes.
public interface IWatch:IDisposable {string Version {get;} long Age {get;} bool Wait(int ms);}

// Everything that differs between systems, or that a test must be able to replace. What a system does not have says so.
public sealed class RuleEdited:Exception {public RuleEdited():base("The entry server rule in the firewall was changed by something else."){}}
public abstract class Platform {
 public static readonly Platform Here=Os.Win?new WindowsPlatform():Os.Linux?new LinuxPlatform():new MacPlatform();
 protected static Exception No(string what){return new Exception(what+" is not available on this system.");}

 // ---- Time. The tests have their own.
 static readonly Stopwatch clock=Stopwatch.StartNew();
 public virtual DateTime Now {get{return DateTime.Now;}}
 public virtual long Ticks {get{return clock.ElapsedMilliseconds;}}
 public virtual void Sleep(int ms){if(ms>0)Thread.Sleep(ms);}
 public long Unix {get{return new DateTimeOffset(Now).ToUnixTimeMilliseconds();}}

 // ---- Obscura's service
 public abstract bool ObscuraInstalled();
 public abstract string Service();                      // missing, running, starting, stopped or disabled
 public abstract void StartService();
 public abstract JsonNode Ask(JsonObject command,int timeoutMs=0);
 public abstract IWatch Watch(string version);
 public abstract string LogFile {get;}
 // True when this process may control Obscura.
 public abstract bool MayControl();

 // ---- The network
 public abstract Adapter Physical();
 public virtual string TunnelSource(){
  var n=Net.Tunnel();if(n==null)throw new Exception("The Obscura tunnel adapter is not up.");
  var ip=n.GetIPProperties().UnicastAddresses.Select(a=>a.Address).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork);
  if(ip==null)throw new Exception("The Obscura tunnel adapter has no IPv4 address.");return ip.ToString();
 }
 // Does this computer still send through Obscura's adapter? Asks only which address it would use: nothing is sent.
 public virtual bool TunnelRoute(){
  try{using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){s.Connect(IPAddress.Parse("1.1.1.1"),443);string from=((IPEndPoint)s.LocalEndPoint).Address.ToString();
   var n=Net.Tunnel();return n!=null && n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString()==from);}}catch(Exception){return false;}
 }
 public virtual long[] Counters(){var n=Net.Tunnel();if(n==null)return null;var s=n.GetIPStatistics();return new[]{s.BytesReceived,s.BytesSent};}
 public abstract string NetworkName();
 // What the system itself found out about the internet on this network: full, portal (it wants you to sign in), limited or none. "" is unknown.
 public virtual string Online(){return "";}
 // The HTTP status of a public website, or 0. Only through the adapter with this address.
 public virtual int SiteCode(string host,string from){return Net.SiteCode(host,from);}
 public virtual List<string> Programs(){var all=new List<string>();foreach(var p in Process.GetProcesses())using(p)try{all.Add(p.ProcessName);}catch(Exception){}return all;}
 public abstract int[] Ping(string source,string[] targets,int timeoutMs,int parallel);
 public virtual Task<string> Fetch(string url,int ms){return Net.TextAsync(url,ms);}
 public virtual string Try(string url,string from,AddressFamily family,int connectMs,int ms,Action<double> connected=null){return Net.Try(url,from,family,connectMs,ms,connected);}
 public virtual double? Download(string from,int mb){return Net.Download(from,mb);}
 public virtual double? Upload(string from,int mb){return Net.Upload(from,mb);}

 // ---- Entry server rules. Null: there is no rule.
 // Null without a rule. Throws RuleEdited when something else changed it, so nobody knows what it was.
 public abstract List<string> SavedBlocks();
 public abstract void SetBlocks(List<string> addresses);
 public abstract List<string> ActiveBlocks(out bool enabled);

 // ---- The kill switch. OwnKillSwitch: Obscura has it, and it cannot be turned off.
 public virtual bool OwnKillSwitch {get{return true;}}
 public virtual int KillSet(bool lan,bool rehearse){throw No("Hopscura's kill switch");}
 public virtual void KillClear(){}
 public virtual int KillCount(){return 0;}
 // ---- Traffic outside the VPN
 public virtual void CloseOutside(Action<string> say){}
 public virtual bool LanAccess(Values machine){return machine.Text("LanAccess")=="1";}
 public virtual void SetLanAccess(Values machine,bool on){machine.Set("LanAccess",on?"1":"0");}
 public virtual void SyncLan(bool connected,Values machine){}

 // ---- DNS
 public abstract DnsBackend Dns(Engine engine);
 // ---- The helper
 public abstract bool JobBusy();
 public abstract void StartJob();
 public virtual bool Alive(int pid){try{using(var p=Process.GetProcessById(pid))return !p.HasExited;}catch(ArgumentException){return false;}catch(Exception){return true;}}
}

public sealed class MacPlatform:Platform {
 static Exception Only(){return new Exception("On a Mac only Obscura's own app can control its VPN. Hopscura can rank exits and check your connection.");}
 public override bool ObscuraInstalled(){return Directory.Exists("/Applications/Obscura VPN.app");}
 public override string Service(){return ObscuraInstalled()?"running":"missing";}
 public override void StartService(){throw Only();}
 public override JsonNode Ask(JsonObject command,int timeoutMs=0){throw Only();}
 public override IWatch Watch(string version){throw Only();}
 public override string LogFile {get{return "";}}
 public override bool MayControl(){return false;}
 public override Adapter Physical(){return null;}
 public override string NetworkName(){return "";}
 public override int[] Ping(string source,string[] targets,int timeoutMs,int parallel){return Pings.Run(targets,timeoutMs,parallel);}
 public override List<string> SavedBlocks(){return null;}
 public override void SetBlocks(List<string> addresses){if(addresses.Count>0)throw Only();}
 public override List<string> ActiveBlocks(out bool enabled){enabled=false;return new List<string>();}
 public override DnsBackend Dns(Engine engine){return new NoDns();}
 public override bool JobBusy(){return false;}
 public override void StartJob(){throw Only();}
}

// Pings that go the normal way. The next one starts as soon as any has finished, so a slow server does not hold up a whole group.
public static class Pings {
 public static int[] Run(string[] targets,int timeoutMs,int parallel){
  var result=new int[targets.Length];Array.Fill(result,-1);
  using(var gate=new SemaphoreSlim(parallel))Task.WhenAll(targets.Select(async (to,i)=>{
   await gate.WaitAsync().ConfigureAwait(false);
   try{using(var p=new Ping()){var r=await p.SendPingAsync(to,timeoutMs).ConfigureAwait(false);if(r.Status==IPStatus.Success)result[i]=(int)r.RoundtripTime;}}catch(Exception){}finally{gate.Release();}
  })).GetAwaiter().GetResult();
  return result;
 }
}
}
