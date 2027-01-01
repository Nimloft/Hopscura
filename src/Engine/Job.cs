using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// One run of the helper: reads request.json and accepts only the fixed choices below. Any program of the person can write that file.
public static class Job {
 static readonly string[] Logged={"connect","connectExit","disconnect","entry","firewall","dns","killswitch","obscura","privacy","speed","site"};
 static readonly string[] Ends={"connected","disconnected","cancelled","error","leak","firewall","dns","killswitch","speed","obscura"};
 const string Codes="^[A-Za-z]{2}(,[A-Za-z]{2}){0,99}$",Loose=@"^\s*([A-Za-z]{2}([,; ]+[A-Za-z]{2})*)?\s*$";
 static string Checked(JsonNode q,string field,string form,string problem){string v=q.S(field);if(v!="" && !Regex.IsMatch(v,form,RegexOptions.Singleline) || v.EndsWith("\n"))throw new Exception(problem);return v;}

 // The home country, as Windows or the time zone has it.
 public static void Home(Route r){if(r.HomeSet)return;bool guessed;r.HomeCode=Countries.Home(out guessed);r.HomeGuessed=guessed;}
 // What was asked for, as a route. Throws on anything that is not one of the fixed choices.
 public static Route Read(Engine e,JsonNode q){
  string action=q.S("action"),profile=q.S("profile");var r=new Route{Rules=e.NextRules()};Home(r);
  if(profile!=""){if(!Regex.IsMatch(profile,Engine.ProfilePattern))throw new Exception("Invalid profile name.");}
  else{
   if(action=="connectExit"){
    r.Where=q.S("where");if(r.Where!="" && r.Where!="Local" && r.Where!="International")throw new Exception("Unknown exit region.");
    r.Include=Countries.Set(Checked(q,"countries",Codes,"Invalid exit countries."),"Exits");r.Exclude=Countries.Set(Checked(q,"exclude",Codes,"Invalid exit countries."),"Excluded exits");
   }
   r.BothHops=q.S("bothHops");if(r.BothHops!="" && r.BothHops!="Abroad" && r.BothHops!="Exclude")throw new Exception("Invalid two-hop selection.");
   string only=Checked(q,"relayCountries",Codes,"Invalid entry server countries."),deny=Checked(q,"excludeRelays",Codes,"Invalid entry server countries.");r.Avoid=Checked(q,"avoidCountries",Codes,"Invalid entry server countries.");
   r.EntryServer=Checked(q,"entryServer",@"\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z","Invalid entry server.");
   r.Hosts=Net.Hosts(Checked(q,"excludeHosts",@"\A[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}(,[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}){0,29}\z","Invalid hosting companies."));
   r.Separate=q.Is("separateCountries");r.Strict=q.Is("strictCountries");r.Owned=q.Is("ownedOnly");r.Privacy=q.Is("privacyMode");r.ClearRules=q.Is("clearRelayFilter");
   // Going back to a connection with all its own rules. Those of the profile in between do not count.
   if(q.Is("ownRules"))r.Rules=new Rules();r.Back=q.Is("ownRules") || q.Is("back");if(Regex.IsMatch(q.S("near"),@"\A[a-z]{2}-[a-z0-9]{0,8}\z"))r.Near=q.S("near");
   Prepare(e,r,only,deny,action=="connectExit");
  }
  if(profile!="")r=e.UseProfile(profile,r);
  if(action!="connect")return r;
  r.NewExit=q.Is("newExit");
  if(q.Is("sameCity"))r.SameCity=true;else if(q.S("method")=="compare"){r.Compare=true;r.CompareSpeed=q.Is("speed");}
  r.Learned=true;
  // A profile has its own. The other fields come along for it.
  string include=q.S("countries"),not=q.S("exclude");if(!Regex.IsMatch(include,Loose))throw new Exception("Countries must be two-letter codes, e.g. DE,NL: '"+include+"'.");
  if(!Regex.IsMatch(not,Loose))throw new Exception("Excluded countries must be two-letter codes, e.g. US: '"+not+"'.");
  if(profile==""){
   r.Where=q.S("where")=="Local"?"Local":"International";r.Include=Countries.Set(include,"Exits");r.Cities=Route.CitySet(q.S("cities"));r.Exclude=Countries.Set(not,"Excluded exits");r.Pick=q.S("method")=="test"?"T":"1";
   int n;if(Regex.IsMatch(q.S("samples"),"^[0-9]{1,2}$") && (n=int.Parse(q.S("samples")))>=3 && n<=15)r.Samples=n;
  }
  return r;
 }
 // How saved rules and new ones go together. The terminal uses it too.
 public static void Prepare(Engine e,Route r,string only,string deny,bool oneExit){
  if(r.Rules.Strict && !r.ClearRules && r.BothHops=="" && r.ProfileName=="" && (oneExit || !r.Strict)){
   // Going back or choosing one exit must not silently move the country that strict mode keeps.
   r.InheritedCountry=r.Rules.ExitCountry;if(!Regex.IsMatch(r.InheritedCountry,"^[A-Za-z]{2}$"))throw new Exception("Invalid saved strict country. Restore the defaults under Protection > Kill switch.");
   r.Strict=true;if(r.Rules.Split)r.Separate=true;
  }
  if(only=="" && deny=="" && r.EntryServer=="" && !r.ClearRules && r.BothHops=="" && r.ProfileName==""){if(r.Rules.Split)r.Separate=true;if(r.Rules.Strict)r.Strict=true;}
  if(only!="" || deny!="" || r.EntryServer!=""){
   if(r.ClearRules)throw new Exception("Cannot clear and set entry server rules together.");
   if(r.BothHops=="")r.Rules=Rules.Make(only,deny,r.EntryServer);
  }else if(r.ClearRules)r.Rules=new Rules();
 }
 static void Do(Engine e,JsonNode q){
  string action=q.S("action"),mode=q.S("mode");
  switch(action){
   case "firewall":if(!new[]{"inspect","refresh","reset"}.Contains(mode))throw new Exception("Unknown firewall action.");e.Firewall(mode);break;
   case "dns":
    // On Windows custom servers cannot be sent here: they need an administrator prompt. On Linux dns-rules asks for a password.
    if(!new[]{"set","pause","resume","blocking","speed"}.Contains(mode) && !(mode=="custom" && !Os.Win))throw new Exception("Unknown DNS action.");
    var spec=new JsonObject();
    foreach(var f in new[]{"provider","id","device","minutes"}){string v=q.S(f);if(v.Length>64)throw new Exception("Invalid DNS "+f+".");if(v!="")spec[f]=v;}
    if(q.S("providers")!="")spec["providers"]=Checked(q,"providers",@"\A[a-z0-9-]{1,32}(,[a-z0-9-]{1,32}){1,7}\z","Invalid DNS providers.");
    foreach(var f in new[]{"ad","tracker","malware","adult","gambling","socialMedia"})if(q.IsBool(f))spec[f]=q.Is(f);
    if(mode=="custom"){
     var servers=q.Arr("servers")==null?new List<string>():q.Arr("servers").Select(Js.Plain).ToList();
     if(servers.Count<1 || servers.Count>4 || servers.Any(s=>!Regex.IsMatch(s,@"\A[0-9A-Fa-f.:]{2,45}\z")))throw new Exception("Enter one to four DNS server IP addresses.");
     if(q.S("template").Length>300)throw new Exception("Invalid DNS over TLS name.");spec["servers"]=Js.Of(servers);spec["template"]=q.S("template");
    }
    e.DnsAction(mode,spec);break;
   case "killswitch":if(mode!="on" && mode!="off")throw new Exception("Unknown kill switch action.");e.KillSwitch(mode,!q.IsFalse("lan"));break;
   case "obscura":
    string name=q.S("name");if(!new[]{"padding","smallMtu","tcp","quantum","autoConnect","rotateKey","reconnect","lan"}.Contains(name))throw new Exception("Unknown Obscura setting.");e.Setting(name,q.Is("on"));break;
   case "privacy":e.LeakCheck(true);break;
   case "speed":e.SpeedTest();break;
   case "disconnect":
    int pause=0;if(q.S("minutes")!="" && (!Regex.IsMatch(q.S("minutes"),@"\A[0-9]{1,4}\z") || (pause=int.Parse(q.S("minutes")))<1 || pause>1440))throw new Exception("A pause takes 1 to 1440 minutes.");
    e.Disconnect(pause,q.Is("signin"));break;
   case "site":
    string site=q.S("host");if(!Net.SiteName(site))throw new Exception("Enter a website, such as example.com.");
    e.Status("start");var used=e.State();if(!used.On)throw new Exception("Connect first. Then Hopscura can try other exits.");
    e.FindExit(Read(e,Automation.Connect(e.UsedProfile(used),"app")),site);break;
   case "entry":e.Status("start");e.NewEntry();break;
   case "connectExit":case "connect":Connect(e,q);break;
   default:throw new Exception("Unknown request '"+action+"'.");
  }
 }
 public static void Connect(Engine e,JsonNode q){
  if(q.S("action")=="connect"){
   var r=Read(e,q);e.Status("start");
   try{e.RankAndAct(r,r.Where=="Local",r.Pick==""?"1":r.Pick);}
   // Away from a server that is never used again. Nothing has changed yet, so this is Change exit.
   catch(Engine.LastInCity x) when(q.Is("leave")){
    e.Say(x.Message,"warn");var to=Automation.Connect(e.UsedProfile(e.State()),"app");to["newExit"]=true;r=Read(e,to);e.RankAndAct(r,r.Where=="Local",r.Pick==""?"1":r.Pick);
   }
   return;
  }
  string id=q.S("exit");if(!Regex.IsMatch(id,@"\A[a-z0-9][a-z0-9-]{2,63}\z"))throw new Exception("Not an exit id: '"+id+"'.");
  var one=Read(e,q);if(one.BothHops!="")one=e.UseBothHops(one);e.Status("start");e.CheckCancel();e.StartService();e.ConnectById(one,id);
 }
 public static int Run(Engine e){
  Files.Hold(e.Data);string at(string n)=>Path.Combine(e.Data,n);string request=at("request.json"),cancel=at("cancel"),status=at("status.json"),runFile=at("run.json"),log=at("last-run.log");
  // One at a time. The lock goes when this process ends.
  FileStream only;try{only=new FileStream(at("run.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException){return 0;}
  using(only){
   // The app follows this process id to know when the run has ended.
   var info=Js.Make(("pid",Environment.ProcessId),("time",e.P.Unix));Files.WriteWhole(runFile,Js.Text(info));
   // Drop a cancel left by an earlier run, but keep one made while this run was starting.
   if(File.Exists(cancel) && File.GetLastWriteTimeUtc(cancel)<File.GetLastWriteTimeUtc(request))File.Delete(cancel);
   // Steps, times and error codes, safe to share.
   try{File.WriteAllText(log,"Hopscura "+typeof(Job).Assembly.GetName().Version.ToString(3)+"\r\n");}catch(IOException){}
   e.StatusFile=status;e.CancelFile=cancel;e.LogFile=log;JsonNode q=null;Exception problem=null;int code=0;
   try{
    if(!File.Exists(request))throw new Exception("There is no request.");
    q=Js.Object(Files.Read(request));File.Delete(request);if(q==null)throw new Exception("The request cannot be read.");
    string action=q.S("action");
    // The app may not have started this one, and shows what it does.
    if(Regex.IsMatch(action,@"\A[A-Za-z]{1,16}\z")){info["action"]=action;Files.WriteWhole(runFile,Js.Text(info));}
    if(Logged.Contains(action))e.LogRaw("action "+action);
    e.Desktop=q.S("origin")!="";Do(e,q);              // Not from a key: the keys respect a disconnect that the app or the helper asked for.
   }catch(OperationCanceledException){e.SayCancelled();code=2;}
   catch(Exception x){problem=x;e.Say(x.Message,"bad");e.Status("error",("text",x.Message));code=1;}
   finally{
    // If it stopped without saying how it ended, say so.
    var last=Js.Object(Files.TryRead(status));
    if(last==null || !Ends.Contains(last.S("stage")) || last.L("time")<info.L("time")){e.Status("error",("text","The helper stopped before finishing. Try again."));last=Js.Object(Files.TryRead(status));}
    if(problem!=null)e.LogRaw("error "+Engine.PlaceOf(problem));
    try{Note(e,q,last,problem);}catch(Exception){}
    try{File.Delete(cancel);}catch(IOException){}
    // Say this run has ended: the system can give its process id to another program.
    info["done"]=e.P.Unix;try{Files.WriteWhole(runFile,Js.Text(info));}catch(IOException){}
   }
   return code;
  }
 }
 // The timeline: what this run did, and what asked for it. Checks and speed tests change nothing, so they are left out.
 static void Note(Engine e,JsonNode q,JsonObject last,Exception problem){
  string stage=last.S("stage");if(q==null || last.S("mode")=="speed" || last.Is("stayed") || !new[]{"connected","disconnected","cancelled","error","dns","killswitch","obscura"}.Contains(stage))return;
  string why=q.S("why");if(!Regex.IsMatch(why,@"\A[a-z]{1,12}\z"))why=q.S("origin")=="desktop"?"app":q.S("origin")=="network"?"auto":"deck";
  var o=Js.Make(("why",why));
  // Nothing personal: a time or a number of hours, and of an error only that there was one. Its text can have a name, a country or an address in it.
  if(Regex.IsMatch(q.S("about"),@"\A([0-9]{1,2}|[0-9]{2}:[0-9]{2})\z"))o["about"]=q.S("about");
  if(stage=="disconnected" && last.L("minutes")>0)o["minutes"]=last.L("minutes");
  string server=last.S("server"),city=last.S("city"),kind=stage;
  if(stage=="cancelled"){o["kept"]=last.Is("connected") && !last.Is("moved");if(last.Is("moved"))o["moved"]=true;}
  // The exit stayed. What changed is the entry server.
  if(stage=="connected" && last.Is("entry")){kind="entry";server=last.S("relay");city=last.S("relayCity");}
  string note=string.Join(" ",new[]{last.S("killError")!=""?"The kill switch did not start.":"",last.S("dnsError")!=""?"Its DNS was not applied.":""}.Where(x=>x!=""));
  foreach(var x in new[]{("server",server),("city",city),("text",stage=="error"?"":last.S("text")),("note",note)})if(x.Item2!="")o[x.Item1]=x.Item2.Length>200?x.Item2.Substring(0,200):x.Item2;
  e.Event(kind,o);
 }
}
}
