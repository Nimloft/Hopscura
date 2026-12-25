using System;
using System.IO;

namespace Hopscura {

// Which system this is.
public static class Os {
 public static readonly bool Win=OperatingSystem.IsWindows(),Linux=OperatingSystem.IsLinux(),Mac=OperatingSystem.IsMacOS();
}

// Where things are. The names are those of the versions before 1.6.0, so that an update finds what they left.
public static class Places {
 public const string Name="Hopscura",Task="Hopscura",MonitorTask="Hopscura Monitor",DnsTask="Hopscura DNS",
  Rule="Nimloft.Hopscura.RelayBlock",RuleTitle="Hopscura - blocked relays",EngineName="hopscura-engine",Mullvad="10.64.0.1";
 public static readonly string Listener=Os.Win?"127.0.0.54":"127.0.0.55";
 // HOPSCURA_HOME puts everything in one other folder. For tests. The elevated helper never looks at it.
 static string Test {get{string h=Elevated?null:Environment.GetEnvironmentVariable("HOPSCURA_HOME");return string.IsNullOrEmpty(h) || !Path.IsPathRooted(h)?null:h;}}
 public static bool Elevated=Os.Win && Environment.IsPrivilegedProcess;
 static string Xdg(string name,string fallback){string v=Environment.GetEnvironmentVariable(name);return Path.Combine(!string.IsNullOrEmpty(v) && v[0]=='/'?v:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),fallback),"hopscura");}
 static string Local {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Name);}}
 // What the person set, one file per value.
 public static readonly string Settings=Test!=null?Path.Combine(Test,"settings"):Os.Win?Path.Combine(Local,"settings"):Xdg("XDG_CONFIG_HOME",".config");
 public static readonly string Profiles=Path.Combine(Settings,"profiles");
 // What Hopscura writes down for itself, and how the app and the helper talk.
 public static readonly string Data=Test!=null?Path.Combine(Test,"data"):Os.Win?Local:Xdg("XDG_STATE_HOME",".local/state");
 // What belongs to the whole computer. On Windows only administrators can change it.
 public static readonly string Shared=Test!=null?Path.Combine(Test,"shared"):Os.Win?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),Name):"/usr/lib/hopscura";
 public static readonly string Machine=Test!=null?Path.Combine(Test,"machine"):Os.Win?Path.Combine(Shared,"state"):Data;
 public static string EngineFile {get{return EngineName+(Os.Win?".exe":"");}}
 // The engine beside the app, and the one that runs with rights.
 public static string Bundled {get{return Path.Combine(AppContext.BaseDirectory,EngineFile);}}
 public static string Installed {get{return Os.Win?Path.Combine(Shared,EngineFile):Bundled;}}
}
}
