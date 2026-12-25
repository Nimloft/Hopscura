using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Hopscura {
// hopscura-tests --look: what the platform layer sees on this computer. Reads only, and prints hashes instead of names and addresses.
static partial class Tests {
 static void Look(){
  var p=Platform.Here;Action<string,Func<string>> say=(n,f)=>{var c=Stopwatch.StartNew();string v;try{v=f();v=v==""?"-":Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(v))).Substring(0,12);}catch(Exception e){v="failed: "+e.GetType().Name;}Console.WriteLine(n+"="+v+(Environment.GetEnvironmentVariable("LOOK_TIMES")=="1"?"  "+c.ElapsedMilliseconds+" ms":""));};
  say("adapter",()=>{var a=p.Physical();return a==null?"":a.Ip+"|"+a.Name+"|"+a.Index+"|"+a.Hop;});say("network",p.NetworkName);say("service",p.Service);say("home",()=>{bool g;return Countries.Home(out g);});
  if(!Os.Win)return;
  var w=new WinDns();say("rule",()=>w.Rule()??"");say("doh",()=>string.Join("\n",w.AllKnown().OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Key+"|"+x.Value.Template+"|"+x.Value.Auto+"|"+x.Value.Fallback)));say("lan",()=>string.Join(",",w.LanServers()));
  say("task",()=>WindowsSetup.TaskState("Hopscura"));say("notask",()=>WindowsSetup.TaskState("Hopscura no such task"));say("settings",()=>string.Join(",",WindowsRegistry.OldSettings().Keys.OrderBy(x=>x,StringComparer.Ordinal)));
  say("tcp",()=>Tcp.List().Any(c=>c.State=="Established").ToString());say("ping",()=>(p.Ping(null,new[]{"127.0.0.1"},500,1)[0]>=0).ToString());say("blocks",()=>{var b=p.SavedBlocks();return b==null?"none":"some";});
 }
}
}
