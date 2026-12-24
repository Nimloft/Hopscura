using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Settings, saved files and the values read from them.
partial class Desktop {
 string F(string name){return Path.Combine(dir,name);}
 static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}}
 static object Val(Map m,string k){object v; return m!=null && m.TryGetValue(k,out v)?v:null;}
 static string S(Map m,string k,string fallback=""){var v=Val(m,k);return v==null?fallback:v.ToString();}
 static bool Yes(Map m,string k){return Equals(Val(m,k),true);}
 static long Num(Map m,string k){long n;return long.TryParse(S(m,k),out n)?n:0;}
 static Map Parse(string raw){try{return Json.Deserialize<Map>(raw)??new Map();}catch{return new Map();}}
 // Shared, so reading never gets in the way of the helper's next write. A file caught half written keeps its last content.
 readonly Map lastRead=new Map();
 static string ReadShared(string path){
  using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var r=new StreamReader(s))return r.ReadToEnd();
 }
 Map Read(string file){
  try{
   var m=Parse(ReadShared(F(file)));if(m.Count>0){lastRead[file]=m;return m;}
  }catch(FileNotFoundException){lastRead.Remove(file);}catch(DirectoryNotFoundException){lastRead.Remove(file);}catch(IOException){}catch(UnauthorizedAccessException){}
  return Val(lastRead,file) as Map??new Map();
 }
 // Newest first. The helper writes one sample per line, oldest first (Add-RouteSample). Versions before 1.3.0 kept them in the registry.
 static List<Map> RouteSamples(string path,string saved){
  if(!File.Exists(path))return Rows(saved);
  return ReadShared(path).Split('\n').Reverse().Select(Parse).Where(x=>Num(x,"time")>0).Take(720).ToList();
 }
#if PREVIEW
 static readonly Map Samples=new Map{
  {"AppProfiles","[{\"app\":\"game.exe\",\"profile\":\"Gaming\",\"auto\":true},{\"app\":\"browser.exe\",\"profile\":\"Travel\"}]"},
  {"Schedules","[{\"id\":\"a1\",\"time\":\"08:30\",\"days\":\"1111100\",\"kind\":\"connect\",\"profile\":\"Work\"},{\"id\":\"a2\",\"time\":\"21:00\",\"days\":\"1111111\",\"kind\":\"dns\",\"provider\":\"controld-family\",\"on\":false}]"},
  {"Hotkeys","{\"connect\":\"Ctrl+Alt+H\",\"fresh\":\"Ctrl+Alt+N\"}"},{"EntryTimings","[{\"id\":\"PAR-002\",\"ms\":14,\"t\":1}]"},{"TrustedNetworks","[\"Home\"]"},{"NetworkGuard","1"},
  {"Days",Json.Serialize(Enumerable.Range(0,6).Select(i=>new Map{{"d",DateTime.Today.AddDays(-i).ToString("yyyy-MM-dd")},{"up",20000+i*3500},{"off",i==3?9000:i*300},{"drops",i==2?1:0},{"ms",31.5*900},{"n",900},{"fail",i*2},{"exits",new Map{{"nl-ams-wg-006",15000+i*2000},{"be-bru-wg-101",5000}}}}).ToList())},
  {"ExitHours",Json.Serialize(new[]{"nl-ams-wg-006","be-bru-wg-101"}.SelectMany((x,j)=>Enumerable.Range(j*2,6-j*2).Select(b=>new Map{{"x",x},{"b",b},{"n",60},{"ms",30+j*6+(b==5 && j==0?41.4:b)},{"f",0},{"t","2026-12-20"}})).ToList())}};
 const string SampleCities="{\"locations\":{\"gb-lon\":{\"country\":\"UK\",\"city\":\"London\",\"latitude\":51.514125,\"longitude\":-0.093689},\"gb-mnc\":{\"country\":\"UK\",\"city\":\"Manchester\",\"latitude\":53.5,\"longitude\":-2.216667},\"be-bru\":{\"country\":\"Belgium\",\"city\":\"Brussels\",\"latitude\":50.833333,\"longitude\":4.333333},\"nl-ams\":{\"country\":\"Netherlands\",\"city\":\"Amsterdam\",\"latitude\":52.35,\"longitude\":4.916667},\"us-lax\":{\"country\":\"USA\",\"city\":\"Los Angeles, CA\",\"latitude\":34.05,\"longitude\":-118.24},\"jp-tyo\":{\"country\":\"Japan\",\"city\":\"Tokyo\",\"latitude\":35.68,\"longitude\":139.69}}}";
 static string Value(string name){return Samples.ContainsKey(name)?(string)Samples[name]:name!="Favourites"?"":"[{\"id\":\"mullvad-nl-ams-wg-006\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\",\"country\":\"NL\"},{\"id\":\"mullvad-ie-dub-wg-101\",\"server\":\"ie-dub-wg-101\",\"city\":\"Dublin\",\"country\":\"IE\"}]";}
#else
 static string Value(string name){return (string)Registry.GetValue(@"HKEY_CURRENT_USER\"+HK,name,"")??"";}
#endif
 static void Save(string name,object value){Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,name,Json.Serialize(value));}
 // Earlier builds kept settings under the old name. Values already saved under the new one win.
 static void CopyKey(RegistryKey from,RegistryKey to){
  var have=to.GetValueNames();
  foreach(var n in from.GetValueNames())if(!have.Contains(n,StringComparer.OrdinalIgnoreCase))to.SetValue(n,from.GetValue(n,null,RegistryValueOptions.DoNotExpandEnvironmentNames),from.GetValueKind(n));
  foreach(var n in from.GetSubKeyNames())using(var a=from.OpenSubKey(n))using(var b=to.CreateSubKey(n))CopyKey(a,b);
 }
 void MoveOldData(){
  try{
   using(var old=Registry.CurrentUser.OpenSubKey(OldHK)){
    if(old!=null){using(var key=Registry.CurrentUser.CreateSubKey(HK))CopyKey(old,key);Registry.CurrentUser.DeleteSubKeyTree(OldHK,false);}
   }
  }catch(Exception e){MessageBox.Show("Your saved profiles could not be moved: "+e.Message,"Hopscura");}
  var folder=Path.Combine(Path.GetDirectoryName(dir),"ObscuraStreamDeck");
  if(Directory.Exists(dir) || !Directory.Exists(folder))return;
  try{Directory.Move(folder,dir);}
  catch(IOException){Directory.CreateDirectory(dir);try{File.Copy(Path.Combine(folder,"sessions.json"),F("sessions.json"));}catch(IOException){}}
 }
 static List<Map> Rows(string raw){try{return Json.Deserialize<List<Map>>(raw)??new List<Map>();}catch{return new List<Map>();}}
#if PREVIEW
 static string[] Names(){return new[]{"Gaming","Travel","Work"};}
#else
 static string[] Names(){using(var key=Registry.CurrentUser.OpenSubKey(Profiles)){return key==null?new string[0]:key.GetValueNames().Where(n=>Regex.IsMatch(n,@"^[a-zA-Z0-9_-]{1,32}$") && !IsMine(n)).OrderBy(n=>n).ToArray();}}
#endif
#if PREVIEW
 static Map sampleMine;
 static Map sampleNamed;
 static Map Profile(string n){return IsMine(n) && sampleMine!=null?sampleMine:!IsMine(n) && sampleNamed!=null?sampleNamed:Parse("{\"where\":\"Abroad\",\"exclude\":\"FR,US\",\"privacy\":true}");}
#else
 static Map Profile(string n){return Parse((string)Registry.GetValue(@"HKEY_CURRENT_USER\"+Profiles,n,""));}
#endif
}
