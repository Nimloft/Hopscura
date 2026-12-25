using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Hopscura {

// Versions before 1.6.0 were PowerShell: other files in the same folder, a DNS task under another name, and settings in the registry.
// Setup takes over what they did and removes them. It can stop at any point and run again.
public static class WindowsUpgrade {
 public const string DnsTask="Obscura Custom DNS";
 const string Machine=@"SOFTWARE\Hopscura";
 // What belongs to the whole PC. The rest there is about the old DNS task.
 public static readonly string[] Kept={"RelayPolicy","KillSwitch","ExpectedExit","DnsCustom","DnsSpreadKey","KeyChanged","LanAccess"};
 static readonly string[] OldFiles={"run.ps1","Hopscura.cmd","DnsRelay.cs","DnsProxy.cs","setup.ps1","uninstall.ps1"};

 // An old version put its own helper back over this one. Windows runs that until setup runs again.
 public static bool OldIsBack(){return File.Exists(Path.Combine(Places.Shared,"Hopscura.cmd"));}
 public static Dictionary<string,string> OldMachine(){
  var all=new Dictionary<string,string>();
  using(var k=Registry.LocalMachine.OpenSubKey(Machine))if(k!=null)foreach(var n in k.GetValueNames())all[n]=Convert.ToString(k.GetValue(n));
  return all;
 }
 // Values that are there already are newer.
 public static void Take(Dictionary<string,string> old,Values machine){foreach(var n in Kept){string v;if(old.TryGetValue(n,out v) && v!="" && !machine.Has(n))machine.Set(n,v);}}
 // The old task had its choice in its description, with what has to be undone. What it did not keep is looked up again.
 public static JsonObject Dns(Engine e,JsonObject old){
  if(old==null || old.Is("temp") || old.S("provider")=="" || old.S("provider")=="obscura")return null;
  DnsChoice c;try{c=DnsChoice.Of(e,Js.Make(("provider",old.S("provider")),("id",old.S("id")),("device",old.S("device")),("providers",string.Join(",",DnsChoice.From(old).Over))));}catch(Exception){c=DnsChoice.From(old);}
  var now=c.Json();now["doh"]=Js.Of(old.Rows("doh"));return now;
 }
 // The old programs run in PowerShell. Stopping their task leaves them running.
 static void EndOld(){
  dynamic wmi=((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator"))).ConnectServer(".",@"root\cimv2");
  foreach(dynamic x in wmi.ExecQuery("SELECT ProcessId,CommandLine FROM Win32_Process WHERE Name='powershell.exe'")){
   string line=Convert.ToString(x.Properties_.Item("CommandLine").Value)??"";if(line.IndexOf(Path.Combine(Places.Shared,"run.ps1"),StringComparison.OrdinalIgnoreCase)<0)continue;
   try{using(var p=Process.GetProcessById(Convert.ToInt32(x.Properties_.Item("ProcessId").Value))){p.Kill();p.WaitForExit(3000);}}catch(ArgumentException){}catch(InvalidOperationException){}
  }
 }
 // Before the new helper is set up: from here on nothing old acts any more.
 public static void Take(Engine e){
  var old=OldMachine();Take(old,e.Machine);
  string about=WindowsSetup.TaskAbout(DnsTask);
  if(about!=null){
   if(!e.Machine.Has("Dns")){var c=Dns(e,Js.Object(about));if(c!=null)e.Machine.Set("Dns",c);}
   WindowsSetup.StopTask(DnsTask);WindowsSetup.DeleteTask(DnsTask);
  }
  EndOld();
  // The old version knew its routes to local networks by their metric. This one keeps a list.
  if(old.Count>0 && !e.Machine.Has("LanRoutes") && e.P.LanAccess(e.Machine))WindowsPlatform.TakeLan(e.Machine);
  foreach(var f in OldFiles)File.Delete(Path.Combine(Places.Shared,f));
  // Until 1.0.0 the tasks and the folder had another name.
  foreach(var t in new[]{"Obscura Stream Deck Monitor","Obscura Stream Deck"}){WindowsSetup.StopTask(t);WindowsSetup.DeleteTask(t);}
 }
 // Last, when everything works.
 public static void Forget(){using(var k=Registry.LocalMachine.OpenSubKey(Machine))if(k==null)return;Registry.LocalMachine.DeleteSubKeyTree(Machine,false);}
}
}
