using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace Hopscura {

// The helper on Windows: one file in a folder that only administrators can change, and scheduled tasks that run it with rights.
public static class WindowsSetup {
 const string Admins="S-1-5-32-544",System1="S-1-5-18",Users="S-1-5-32-545";
 public const string ProxyHash="87EF5A96E99784A7E05FEAF67E4509808AA70A020EE224571596B4F65A0F9F9B";
 static dynamic Folder(){dynamic s=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));s.Connect();return s.GetFolder("\\");}
 static dynamic Task(string name){try{return Folder().GetTask(name);}catch(FileNotFoundException){return null;}catch(UnauthorizedAccessException){return null;}}
 // "", or running, ready, queued or disabled
 public static string TaskState(string name){dynamic t=Task(name);if(t==null)return "";int s=(int)t.State;return s==4?"running":s==3?"ready":s==2?"queued":"disabled";}
 // What the task says about itself, or null without the task.
 public static string TaskAbout(string name){dynamic t=Task(name);return t==null?null:(string)t.Definition.RegistrationInfo.Description??"";}
 public static bool TasksExist(){return TaskState(Places.Task)!="" && TaskState(Places.MonitorTask)!="";}
 public static void RunTask(string name){dynamic t=Task(name);if(t==null)throw new Exception("The background helper is not set up.");t.Run(null);}
 public static void DeleteTask(string name){if(Task(name)!=null)Folder().DeleteTask(name,0);}
 // Stopping a task leaves what conhost started running. End that too, but only this helper's own file.
 public static void StopTask(string name){
  dynamic t=Task(name);if(t!=null && (int)t.State==4)t.Stop(0);
  if(name==Places.DnsTask || name==WindowsUpgrade.DnsTask)for(int i=0;i<30 && TaskState(name)=="running";i++)Thread.Sleep(100);
 }
 static void EndHelpers(){
  foreach(var p in Process.GetProcessesByName(Places.EngineName))using(p)try{if(p.Id!=Environment.ProcessId && string.Equals(p.MainModule.FileName,Places.Installed,StringComparison.OrdinalIgnoreCase)){p.Kill();p.WaitForExit(3000);}}catch(Exception){}
  foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(WindowsDns.ProxyFile)))using(p)try{if(string.Equals(p.MainModule.FileName,WindowsDns.ProxyFile,StringComparison.OrdinalIgnoreCase)){p.Kill();p.WaitForExit(3000);}}catch(Exception){}
 }
 static string X(string s){return SecurityElement.Escape(s);}
 // conhost --headless keeps a window from flashing up while the helper runs.
 public static string TaskXml(string about,string user,bool system,string command,string arguments,string limit,int priority){
  return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n <RegistrationInfo><Description>"+X(about)+"</Description></RegistrationInfo>\n"
   +(system?" <Triggers><BootTrigger><Enabled>true</Enabled></BootTrigger></Triggers>\n":" <Triggers/>\n")
   +" <Principals><Principal id=\"Author\"><UserId>"+X(user)+"</UserId>"+(system?"":"<LogonType>InteractiveToken</LogonType>")+"<RunLevel>HighestAvailable</RunLevel></Principal></Principals>\n"
   +" <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
   +(system?"<RestartOnFailure><Interval>PT1M</Interval><Count>999</Count></RestartOnFailure>":"")+"<ExecutionTimeLimit>"+limit+"</ExecutionTimeLimit><Priority>"+priority+"</Priority></Settings>\n"
   +" <Actions Context=\"Author\"><Exec><Command>"+X(command)+"</Command><Arguments>"+X(arguments)+"</Arguments></Exec></Actions>\n</Task>";
 }
 static void Register(string name,string xml,string user,bool system){Folder().RegisterTask(name,xml,6,user,null,system?5:3,null);}
 public static void RegisterDns(){
  Register(Places.DnsTask,TaskXml("Keeps the DNS provider chosen in Hopscura while Obscura is connected.",System1,true,Places.Installed,"--dns-service","PT0S",7),System1,true);
 }

 // Only administrators and SYSTEM own it or can change it, users read and run, nothing is inherited and nobody else is named.
 static bool Safe(string path,string owner){
  if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
  DirectorySecurity acl;try{acl=new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner|AccessControlSections.Access);}catch(Exception){return false;}
  string by=acl.GetOwner(typeof(SecurityIdentifier)).Value;if(!acl.AreAccessRulesProtected || (by!=owner && by!=System1))return false;
  foreach(FileSystemAccessRule r in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))){
   string who=r.IdentityReference.Value;if(who==Admins || who==System1)continue;
   if(who!=Users || ((int)r.FileSystemRights&~0x1200a9)!=0)return false;
  }
  return true;
 }
 // Any account can make this folder before Hopscura does, and keep rights to it. Such a folder is moved away, not repaired.
 public static void Protect(string path,string owner=Admins){
  if(Directory.Exists(path) || File.Exists(path)){
   if(Safe(path,owner))return;
   Directory.Move(path,path+".old-"+Guid.NewGuid().ToString("N"));
  }
  var acl=new DirectorySecurity();acl.SetSecurityDescriptorSddlForm("O:"+owner+"D:PAI(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)");
  FileSystemAclExtensions.Create(new DirectoryInfo(path),acl);
  if(!Safe(path,owner))throw new Exception("Could not set permissions on the setup folder.");
 }
 static void Place(string from,string to){
  // A new file each time, so nothing of an older file or link stays.
  for(int i=0;;i++)try{if(File.Exists(to))File.Delete(to);break;}catch(Exception){if(i>=20)throw;Thread.Sleep(200);}
  File.Copy(from,to);
 }
 // The app and the plugin share the helper, and keep one that a newer version of either installed. Versions before 1.6.0 look for theirs
 // in run.ps1, which is only this line now. Without it they would put their own helper back.
 static string VersionFile {get{return Path.Combine(Places.Shared,"version.txt");}}
 static void WriteVersion(){
  string line="Helper version: "+typeof(WindowsSetup).Assembly.GetName().Version.ToString(3)+"\n";
  File.WriteAllText(VersionFile,line);File.WriteAllText(Path.Combine(Places.Shared,"run.ps1"),"# "+line+"# Not a program. It tells Hopscura 1.5.0 and earlier that a newer helper is installed.\n");
 }
 public static Version InstalledVersion(){var m=System.Text.RegularExpressions.Regex.Match(Files.TryRead(VersionFile),@"\AHelper version: (\d+\.\d+\.\d+)\s*\z");return m.Success?new Version(m.Groups[1].Value):null;}
 public static void Install(Engine e){
  if(!Places.Elevated)throw new Exception("Setting up the helper needs administrator rights.");
  foreach(var t in new[]{Places.MonitorTask,Places.Task,Places.DnsTask})StopTask(t);
  EndHelpers();Protect(Places.Shared);Directory.CreateDirectory(Places.Machine);WindowsUpgrade.Take(e);Place(Environment.ProcessPath,Places.Installed);WriteVersion();
  // Without dnsproxy, Windows' own encrypted DNS is used.
  string mine=Path.Combine(Path.GetDirectoryName(Environment.ProcessPath),Path.GetFileName(WindowsDns.ProxyFile));
  try{
   if(!File.Exists(WindowsDns.ProxyFile) || Files.Hash(WindowsDns.ProxyFile)!=ProxyHash){
    if(File.Exists(mine))Place(mine,WindowsDns.ProxyFile);
    // Checked where only administrators can change it.
    if(File.Exists(WindowsDns.ProxyFile) && Files.Hash(WindowsDns.ProxyFile)!=ProxyHash)File.Delete(WindowsDns.ProxyFile);
   }
  }catch(Exception x){e.Warn("dnsproxy was not installed, so Windows' own encrypted DNS is used. "+x.Message);}
  // Versions of dnsproxy that nothing uses any more.
  foreach(var f in Directory.GetFiles(Places.Shared,"dnsproxy-*.exe"))if(!f.Equals(WindowsDns.ProxyFile,StringComparison.OrdinalIgnoreCase))try{File.Delete(f);}catch(Exception){}
  string user;using(var id=WindowsIdentity.GetCurrent())user=id.Name;string conhost=Path.Combine(Environment.SystemDirectory,"conhost.exe"),run="--headless \""+Places.Installed+"\" ";
  Register(Places.Task,TaskXml("Started by Hopscura: connects, disconnects and changes what the app asks for.",user,false,conhost,run+"--job","PT20M",4),user,false);
  Register(Places.MonitorTask,TaskXml("Started by Hopscura: reports Obscura's state and latency. Stops when the app closes.",user,false,conhost,run+"--monitor","PT0S",6),user,false);
  // The DNS service runs the new version now.
  bool temp;var dns=e.D.Current(out temp);if(dns!=null)e.D.Set(dns,false);
  // The kill switch as this version makes it, where one is active.
  if(e.KillWanted().On && e.P.KillCount()>0)e.P.KillSet(e.KillWanted().Lan,false);
  WindowsUpgrade.Forget();
 }
 public static void Remove(Engine e){
  if(!Places.Elevated)throw new Exception("Removing the helper needs administrator rights.");
  foreach(var t in new[]{Places.MonitorTask,Places.Task})StopTask(t);
  EndHelpers();Directory.CreateDirectory(Places.Machine);WindowsUpgrade.Take(e);
  // If DNS or the firewall cannot be restored, stop here and keep the helper, so it can be tried again.
  e.Cleanup();
  foreach(var t in new[]{Places.MonitorTask,Places.Task,Places.DnsTask})DeleteTask(t);
  WindowsUpgrade.Forget();
  // This runs from the unpacked folder, so the installed file can go.
  for(int i=0;Directory.Exists(Places.Shared);i++)try{Directory.Delete(Places.Shared,true);}catch(Exception){if(i>=10)throw;Thread.Sleep(300);}
 }
}
}
