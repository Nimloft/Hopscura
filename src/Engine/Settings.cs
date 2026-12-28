using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// ---- Obscura's own measurements, from its log. Each connect, the service races every entry server and logs
// "relay X port P min rtt is Nms", then "selected relay".
public sealed class Race {
 public string Chosen="";public int Port;public DateTime Time;public List<KeyValuePair<string,int>> Servers=new List<KeyValuePair<string,int>>();
 static DateTime When(string line){var m=Regex.Match(line,"\"timestamp\":\"([^\"]+)\"");DateTimeOffset t;return m.Success && DateTimeOffset.TryParse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeUniversal,out t)?t.LocalDateTime:DateTime.MinValue;}
 const string Selected="\"message_id\":\"Xdbn2PYb\"",Starts="\"message_id\":\"eech6Ier\"";
 public static Race Last(string file,DateTime since){
  if(string.IsNullOrEmpty(file))return null;
  try{
   string text="";bool found=false;
   using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
    // The log grows to 10 MB. Read it from the end, 1 MB at a time, and stop once the whole race is there.
    long start=s.Length;
    while(start>0){
     int size=(int)Math.Min(1<<20,start);start-=size;s.Seek(start,SeekOrigin.Begin);var b=new byte[size];s.ReadExactly(b);text=Encoding.Latin1.GetString(b)+text;
     int at=text.LastIndexOf(Selected,StringComparison.Ordinal);
     if(at>=0){found=true;if(text.LastIndexOf(Starts,at,StringComparison.Ordinal)>=0)break;}
     else{
      var m=Regex.Match(text,"\"timestamp\":\"[^\"]+\"");if(m.Success && When(m.Value)<since)return null;                // Everything before this is older still.
      int cut=text.IndexOf('\n');if(cut>=0)text=text.Substring(0,cut);                        // The first line may be cut in half. Keep that half for the next round.
     }
    }
   }
   if(!found)return null;
   var lines=text.Split('\n');int i=Array.FindLastIndex(lines,l=>l.Contains(Selected));var race=new Race{Time=When(lines[i])};if(race.Time<since)return null;
   var id=Regex.Match(lines[i],"\"relay\\.id\":\"([^\"]+)\"");if(id.Success)race.Chosen=id.Groups[1].Value;
   var port=Regex.Match(lines[i],"\"relay\\.port\":\"?(\\d{1,5})\\b");if(port.Success)race.Port=int.Parse(port.Groups[1].Value);
   var rtt=new Dictionary<string,int>();
   for(int j=i-1;j>=0 && !lines[j].Contains(Starts);j--){
    var m=Regex.Match(lines[j],@"relay (\S+) port \d+ min rtt is (\d+)ms");if(!m.Success)continue;
    int ms=int.Parse(m.Groups[2].Value),had;if(!rtt.TryGetValue(m.Groups[1].Value,out had) || ms<had)rtt[m.Groups[1].Value]=ms;
   }
   race.Servers=rtt.OrderBy(x=>x.Value).ThenBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).ToList();return race;
  }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
 }
 public override string ToString(){return Servers.Count==0?"no relay timings found in the Obscura log":string.Join(", ",Servers.Take(4).Select(x=>x.Key+" "+x.Value+" ms"+(x.Key==Chosen?" (chosen)":"")));}
}

public sealed partial class Engine {
 // What Obscura measured to each entry server, for the list in the app. Servers it was not allowed to use keep their last time.
 public void KeepTimes(Race race){
  var rows=race.Servers.Where(x=>Regex.IsMatch(x.Key,@"\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z")).ToList();if(rows.Count==0)return;
  long t=new DateTimeOffset(race.Time).ToUnixTimeMilliseconds();
  var old=User.Rows("EntryTimings").Where(x=>!rows.Any(r=>r.Key==x.S("id")) && t-x.L("t")<604800000);
  User.Set("EntryTimings",Js.Of(rows.Select(x=>Js.Make(("id",x.Key),("ms",x.Value),("t",t))).Concat(old).Take(150)));
 }

 // ---- The kill switch: while it is held, only Obscura, its tunnel and (optionally) the local network can send traffic
 public struct Kill {public bool On,Lan;}
 // The saved choice. "Lan" keeps printers, file shares and casting working while traffic to the internet is blocked.
 public Kill KillWanted(){
  if(P.OwnKillSwitch){var s=TryState();bool lan=true;try{lan=P.LanAccess(Machine);}catch(Exception){}return new Kill{On=s!=null && s.State!="disconnected",Lan=lan};}
  var o=Machine.Object("KillSwitch");return new Kill{On=o.Is("on"),Lan=!o.IsFalse("lan")};
 }
 void SaveKill(bool on,bool lan){Machine.Set("KillSwitch",Js.Make(("on",on),("lan",lan)));}
 // Called once connected. A failed kill switch must not undo a working connection, so it says what went wrong.
 string UseKill(){
  if(P.OwnKillSwitch)return "";
  var k=KillWanted();if(!k.On)return "";
  try{P.KillSet(k.Lan,false);return "";}catch(Exception e){Warn(e.Message);return e.Message;}
 }
 // off, ready (starts with the next connection), on, or blocking (the VPN is down and traffic is held)
 public string KillState(string vpn){
  if(P.OwnKillSwitch)return vpn=="connected"?"on":vpn=="connecting"?(JobRunning(false)?"on":"blocking"):"ready";
  if(P.KillCount()>0)return vpn=="connected"?"on":"blocking";
  return KillWanted().On?"ready":"off";
 }
 public void KillSwitch(string mode,bool lan=true){
  string text;if(P.OwnKillSwitch)throw new Exception("The kill switch is Obscura's own on this system, and always on while connected.");
  if(mode=="off"){
   // The setting first, so the monitor cannot put the filters back.
   for(int i=1;;i++)try{SaveKill(false,KillWanted().Lan);P.KillClear();break;}catch(Exception e){if(i>=2)throw new Exception("The kill switch could not be turned off and may still block the internet. Try again, or restart Windows. "+e.Message);}
   text="Kill switch is off. Traffic is no longer blocked.";
  }else if(mode=="on"){
   if(!P.ObscuraInstalled())throw new Exception("Obscura was not found in its usual folder, so the kill switch could not let it through.");
   if(D.IsLocal())throw new Exception("Your DNS server is on your own network, which the kill switch blocks. Choose another DNS provider first.");
   P.KillSet(lan,true);var before=KillWanted();
   // It may be on already, and only the choice about the local network changes. That counts while traffic is held too.
   bool held=before.On && P.KillCount()>0,up;try{up=State().On;}catch(Exception){if(!held)throw;up=false;}
   SaveKill(true,lan);
   if(up || held){
    // Windows changes all filters or none, so after a refusal the earlier ones still work.
    try{P.KillSet(lan,false);}catch{SaveKill(before.On,before.On?before.Lan:lan);throw;}
    text=up?"Kill switch is on.":"Kill switch is on, and blocks the internet until the VPN is back.";
   }else text="Kill switch is ready. It starts when Obscura connects.";
  }else if(mode=="test")text="Windows accepted all "+P.KillSet(lan,true)+" filters. Nothing was changed.";
  else if(mode=="status"){var s=TryState();text="Kill switch: "+KillState(s==null?"unknown":s.State);}
  else throw new Exception("Unknown kill switch action.");
  Say(text);Status("killswitch",("text",text),("on",KillWanted().On));
 }

 // ---- Obscura's own settings. The app's names for its switches:
 public static readonly Dictionary<string,string> Flags=new Dictionary<string,string>{{"padding","quicFramePadding"},{"smallMtu","forceSmallMtu"},{"tcp","tcpTlsTunnel"},{"quantum","postQuantumTunnel"}};
 static readonly Dictionary<string,string> FlagNames=new Dictionary<string,string>{{"padding","Packet padding"},{"smallMtu","Small MTU compatibility"},{"tcp","TCP/TLS tunnel"},{"quantum","Post-quantum tunnel"}};
 // What the app may show. Never the account number: this ends up in a file any program of the person can read.
 public JsonObject ObscuraOptions(JsonNode status){
  var keys=status.Arr("featureFlagKeys")==null?new List<string>():status.Arr("featureFlagKeys").Select(Js.Plain).ToList();
  var o=Js.Make(("autoConnect",status.Is("autoConnect")),("signedIn",status.S("accountId")!="" || status.O("accountId")!=null),("lan",P.LanAccess(Machine)));
  long changed;long.TryParse(Machine.Text("KeyChanged"),out changed);if(changed>0)o["keyAt"]=changed;
  foreach(var f in Flags)if(keys.Contains(f.Value))o[f.Key]=status.O("featureFlags").Is(f.Value);
  var info=status.O("account").O("account_info");
  if(info!=null){o["active"]=info.Is("active");if(info.L("current_expiry")>0)o["until"]=1000*info.L("current_expiry");if(info.L("auto_renews")>0)o["renews"]=1000*info.L("auto_renews");}
  return o;
 }
 // Only the official app refreshes the subscription date, so ask once a day in case it is closed.
 bool RefreshAccount(JsonNode status,DateTime lastTry){
  if(!status.Has("accountId") || (P.Now-lastTry).TotalHours<1)return false;
  if(P.Unix/1000-status.O("account").L("last_updated_sec")<86400)return false;
  try{P.Ask(Js.Make(("apiGetAccountInfo",new JsonObject())),5000);}catch(Exception){}
  return true;
 }
 // ---- The WireGuard key. A new one is used from the next connection. Obscura registers it then and removes the old one.
 void NewKey(){P.Ask(Js.Make(("rotateWgKey",new JsonObject())));Machine.Set("KeyChanged",P.Unix.ToString());}
 // Before connecting. The setting is "daily" or "connect". A test of several exits is one connection and uses one key.
 // idle: from the monitor, so a daily change also reaches connections the official app makes.
 public void ChangeKey(bool idle){
  string when=User.Text("KeyChange");
  if(when=="connect"){if(idle || keyFresh)return;}
  else if(when=="daily"){long had;long.TryParse(Machine.Text("KeyChanged"),out had);long age=P.Unix-had;if(age>=0 && age<86400000)return;}
  else return;
  // An old key is better than no connection.
  try{NewKey();keyFresh=true;}catch(Exception e){Warn("The WireGuard key was not changed: "+e.Message);}
 }
 public void Setting(string name,bool on){
  string text;
  if(name=="reconnect"){
   var before=State();if(!before.On)throw new Exception("Obscura is not connected. Your settings apply when it connects.");
   Status("connecting",("server",before.Server),("city",before.ExitCity));var s=Reconnect();keyFresh=false;
   Status("connected",("killError",UseKill()),("exit",s.ExitId),("server",s.Server),("city",s.ExitCity),("country",s.ExitCountry.ToUpperInvariant()));return;
  }
  if(name=="rotateKey"){NewKey();text="WireGuard key rotated. The new one is used from the next connection.";}
  else if(name=="lan"){
   // Kept for the next connection when Obscura does not answer.
   P.SetLanAccess(Machine,on);var now=TryState();P.SyncLan(now!=null && now.On,Machine);
   text=P.OwnKillSwitch?(on?"Local networks can be reached outside the VPN.":"Local networks are blocked while the VPN is on."):on?"Local networks behind your router go outside the VPN while you are connected.":"Only your own network is reachable outside the VPN.";
   if(on && !P.OwnKillSwitch && KillWanted().On && !KillWanted().Lan)text+=" The kill switch still blocks them, because it is set to block the local network.";
  }else if(name=="autoConnect"){P.Ask(Js.Make(("setAutoConnect",Js.Make(("enable",on)))));text=(Os.Win?"Obscura app: connect when it opens is ":"Connect when Obscura starts is ")+(on?"on":"off")+".";}
  else{
   string flag;if(!Flags.TryGetValue(name,out flag))throw new Exception("Unknown Obscura setting.");
   // Obscura ignores a name it does not know, so check that it does, and that the change was kept.
   if(!ObscuraStatus().Arr("featureFlagKeys").Select(Js.Plain).Contains(flag))throw new Exception("This version of Obscura does not have that setting. Update Obscura.");
   P.Ask(Js.Make(("setFeatureFlag",Js.Make(("flag",flag),("active",on)))));var now=ObscuraStatus();
   if(now.O("featureFlags").Is(flag)!=on)throw new Exception("Obscura did not keep the change.");
   text=FlagNames[name]+" is "+(on?"on":"off")+(ObscuraState.Of(now).State!="disconnected"?". Reconnect to use the change":" for the next connection")+".";
  }
  Changed();Say(text);Status("obscura",("text",text),("ok",true),("mode",name));
 }
 // The monitor reads Obscura and DNS again at once.
 public void Changed(){try{Machine.Set("DnsChanged",P.Unix.ToString());}catch(Exception){}}
 public void Blocking(JsonNode wanted){
  var all=new[]{"ad","tracker","malware","adult","gambling","socialMedia"};
  if(!all.Any(k=>wanted.IsBool(k)))throw new Exception("Say what to block, such as {\"ad\":true,\"tracker\":true}. The others are turned off.");
  var v=new JsonObject();foreach(var k in all)v[k]=wanted.Is(k);
  P.Ask(Js.Make(("setDnsContentBlock",Js.Make(("value",v)))));
 }

 // ---- The speed of the current exit, without reconnecting
 public void SpeedTest(){
  var s=State();if(!s.On)throw new Exception("Connect first");string source=P.TunnelSource();
  Action<string> step=x=>{Status("speedtest",("server",s.Server),("city",s.ExitCity),("step",x));CheckCancel();};
  step("latency");var got=new List<double?>();for(int i=0;i<6;i++){CheckCancel();var ms=TunnelSample(source);if(i>0)got.Add(ms);}
  step("download");var down=P.Download(source,25);step("upload");var up=P.Upload(source,10);
  var after=State();if(!after.On || after.ExitId!=s.ExitId)throw new Exception("The connection changed during the test. Try again.");
  if(down==null && up==null)throw new Exception("The speed test server did not answer. It may be refusing this exit.");
  var sample=Sample(s,got);sample["down"]=Js.Of(down);sample["up"]=Js.Of(up);sample["id"]=s.ExitId;AddBenchmark(sample);
  string text=s.Server+": "+(down==null?"download failed":down+" Mbps down")+", "+(up==null?"upload failed":up+" Mbps up");
  Say(text,"good");Status("speed",("server",s.Server),("city",s.ExitCity),("down",down),("up",up),("ms",sample.N("ms")),("text",text));
 }
}
}
namespace Hopscura {
public sealed partial class Engine {
 // Undoes every change to the computer, before the helper is removed.
 public void Cleanup(){
  if(!P.OwnKillSwitch){SaveKill(false,true);P.KillClear();}
  P.SyncLan(false,Machine);D.Remove();SetRules(new Rules());
 }
}
}
