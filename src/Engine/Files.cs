using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace Hopscura {

// ---- JSON, read without surprises: what is missing or of another kind is empty.
public static class Js {
 static readonly JsonSerializerOptions Loose=new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
 public static JsonNode Parse(string text){if(string.IsNullOrWhiteSpace(text))return null;try{return JsonNode.Parse(text);}catch(JsonException){return null;}}
 public static JsonObject Object(string text){return Parse(text) as JsonObject;}
 public static string Text(JsonNode n){return n==null?"null":n.ToJsonString(Loose);}
 static JsonNode Get(JsonNode n,string k){var o=n as JsonObject;JsonNode v;return o!=null && o.TryGetPropertyValue(k,out v)?v:null;}
 public static bool Has(this JsonNode n,string k){return Get(n,k)!=null;}
 public static string S(this JsonNode n,string k){return Plain(Get(n,k));}
 public static string Plain(JsonNode v){
  if(v==null || v is JsonObject || v is JsonArray)return "";
  switch(v.GetValueKind()){case JsonValueKind.String:return v.GetValue<string>();case JsonValueKind.True:return "True";case JsonValueKind.False:return "False";}
  return v.ToJsonString();
 }
 public static bool Is(this JsonNode n,string k){var v=Get(n,k);return v!=null && v.GetValueKind()==JsonValueKind.True;}
 public static bool IsFalse(this JsonNode n,string k){var v=Get(n,k);return v!=null && v.GetValueKind()==JsonValueKind.False;}
 public static bool IsBool(this JsonNode n,string k){return n.Is(k) || n.IsFalse(k);}
 public static double? N(this JsonNode n,string k){double d;return double.TryParse(n.S(k),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out d)?d:(double?)null;}
 public static long L(this JsonNode n,string k){return (long)(n.N(k)??0);}
 public static JsonObject O(this JsonNode n,string k){return Get(n,k) as JsonObject;}
 public static JsonArray Arr(this JsonNode n,string k){return Get(n,k) as JsonArray;}
 public static List<JsonObject> Rows(this JsonNode n,string k){return Rows(Get(n,k));}
 // One object counts as a list of one, as earlier versions wrote it.
 public static List<JsonObject> Rows(JsonNode n){var one=n as JsonObject;return one!=null?new List<JsonObject>{one}:(n as JsonArray)==null?new List<JsonObject>():((JsonArray)n).OfType<JsonObject>().ToList();}
 public static JsonNode Of(object v){
  if(v==null)return null;var n=v as JsonNode;if(n!=null)return n.Parent==null?n:n.DeepClone();
  if(v is string)return JsonValue.Create((string)v);if(v is bool)return JsonValue.Create((bool)v);
  if(v is int)return JsonValue.Create((int)v);if(v is long)return JsonValue.Create((long)v);if(v is double){double d=(double)v;return double.IsInfinity(d) || double.IsNaN(d)?null:JsonValue.Create(d);}
  if(v is IEnumerable<string>)return new JsonArray(((IEnumerable<string>)v).Select(x=>(JsonNode)JsonValue.Create(x)).ToArray());
  if(v is IEnumerable<JsonObject>)return new JsonArray(((IEnumerable<JsonObject>)v).Select(x=>x.Parent==null?x:x.DeepClone()).ToArray());
  throw new ArgumentException("Not for JSON: "+v.GetType().Name);
 }
 public static JsonObject Make(params (string,object)[] all){var o=new JsonObject();foreach(var x in all)o[x.Item1]=Of(x.Item2);return o;}
}

public static class Files {
 public static void Hold(string folder){
  if(Directory.Exists(folder))return;
  // Only this user can look inside.
  if(Os.Win)Directory.CreateDirectory(folder);else Directory.CreateDirectory(folder,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
 }
 public static string Hash(string file){using(var s=File.OpenRead(file))return Convert.ToHexString(SHA256.HashData(s));}
 // Others read these files at any moment. A finished file is renamed over the old one, so they never see half of it.
 // Windows refuses while someone has the old one open in the wrong way, so try again.
 public static void WriteWhole(string path,string text){
  string next=path+"."+Environment.ProcessId+"."+Environment.CurrentManagedThreadId+".tmp";
  try{
   File.WriteAllText(next,text);
   for(int i=0;i<15;i++){try{File.Move(next,path,true);return;}catch(IOException){}catch(UnauthorizedAccessException){}Thread.Sleep(20);}
   File.WriteAllText(path,text);
  }finally{try{File.Delete(next);}catch(IOException){}}
 }
 // Shared, so reading never gets in the way of the next write.
 public static string Read(string path){using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var r=new StreamReader(s))return r.ReadToEnd();}
 public static string TryRead(string path){try{return Read(path);}catch(IOException){return "";}catch(UnauthorizedAccessException){return "";}}
}

// ---- Saved values: a file per value in one folder. Names do not depend on capitals.
public sealed class Values {
 public readonly string Folder;
 // Windows keeps these names for devices, also with an extension. A file with one is lost, at least on Windows 10.
 public static bool Reserved(string name){return Regex.IsMatch(name??"",@"\A(con|prn|aux|nul|com[0-9]|lpt[0-9])\z",RegexOptions.IgnoreCase);}
 // A setting, or a profile under the name its user gave it.
 public const string Form=@"\A(?=.{1,64}\z)[A-Za-z0-9_-]+( [A-Za-z0-9_-]+)*\z";
 public Values(string folder){Folder=folder;}
 public Action<string> Saving;                          // The tests listen here.
 string FileOf(string name){
  if(!Regex.IsMatch(name??"",Form))throw new Exception("Not a setting: '"+name+"'.");
  return Found().FirstOrDefault(f=>Path.GetFileNameWithoutExtension(f).Equals(name,StringComparison.OrdinalIgnoreCase))??Path.Combine(Folder,name+".json");
 }
 IEnumerable<string> Found(){return Directory.Exists(Folder)?Directory.EnumerateFiles(Folder,"*.json"):new string[0];}
 public string[] Names(){return Found().Select(Path.GetFileNameWithoutExtension).OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray();}
 public string Get(string name){return Files.TryRead(FileOf(name));}
 public string Text(string name){return Get(name).Trim('"');}
 public bool Has(string name){return File.Exists(FileOf(name));}
 public void Set(string name,string value){if(Saving!=null)Saving(name);Files.Hold(Folder);Files.WriteWhole(FileOf(name),value??"");}
 public void Set(string name,JsonNode value){Set(name,Js.Text(value));}
 public void Delete(params string[] names){if(Saving!=null)Saving("-"+string.Join(",",names));foreach(var n in names)File.Delete(FileOf(n));}
 public JsonObject Object(string name){return Js.Object(Get(name));}
 public List<JsonObject> Rows(string name){return Js.Rows(Js.Parse(Get(name)));}
}

// ---- Versions before 1.6.0 kept settings on Windows in the registry. They are copied once, by whichever part of Hopscura starts first.
// On Linux they are already where they belong.
public static class Import {
 public static void Once(){
  Files.Hold(Places.Settings);Files.Hold(Places.Profiles);
  if(!Os.Win || Environment.GetEnvironmentVariable("HOPSCURA_NOIMPORT")=="1")return;
  string done=Path.Combine(Places.Data,"imported");if(File.Exists(done))return;
  // Without the mark it is tried again at the next start.
  Files.Hold(Places.Data);try{Copy(WindowsRegistry.OldSettings(),new Values(Places.Settings),new Values(Places.Profiles));File.WriteAllText(done,"");}catch(IOException){}catch(UnauthorizedAccessException){}
 }
 // A value that is there already is newer.
 public static void Copy(Dictionary<string,string> old,Values settings,Values profiles){
  foreach(var x in old){
   bool profile=x.Key.StartsWith("profiles/");string name=profile?x.Key.Substring(9):x.Key;var to=profile?profiles:settings;
   if(!Regex.IsMatch(name,profile?Engine.ProfilePattern:@"\A[A-Za-z0-9_-]{1,64}\z") || profile && Js.Object(x.Value)==null || to.Has(name))continue;
   to.Set(name,x.Value);
  }
 }
}

// ---- Account keys. On Windows encrypted for the user's account. Elsewhere in a file only the user can read.
public static class Secret {
 static readonly byte[] Salt=Encoding.UTF8.GetBytes("Hopscura account key");
 [StructLayout(LayoutKind.Sequential)] struct Blob {public int Size;public IntPtr Data;}
 [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CryptProtectData(ref Blob from,string about,ref Blob salt,IntPtr reserved,IntPtr prompt,int flags,out Blob to);
 [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CryptUnprotectData(ref Blob from,IntPtr about,ref Blob salt,IntPtr reserved,IntPtr prompt,int flags,out Blob to);
 [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
 static byte[] Run(byte[] data,bool close){
  var a=GCHandle.Alloc(data,GCHandleType.Pinned);var b=GCHandle.Alloc(Salt,GCHandleType.Pinned);Blob to=default(Blob);
  try{
   var from=new Blob{Size=data.Length,Data=a.AddrOfPinnedObject()};var salt=new Blob{Size=Salt.Length,Data=b.AddrOfPinnedObject()};
   if(!(close?CryptProtectData(ref from,null,ref salt,IntPtr.Zero,IntPtr.Zero,1,out to):CryptUnprotectData(ref from,IntPtr.Zero,ref salt,IntPtr.Zero,IntPtr.Zero,1,out to)))throw new CryptographicException(Marshal.GetLastWin32Error());
   var o=new byte[to.Size];Marshal.Copy(to.Data,o,0,to.Size);return o;
  }finally{a.Free();b.Free();if(to.Data!=IntPtr.Zero)LocalFree(to.Data);}
 }
 public static string Close(string text){var b=Encoding.UTF8.GetBytes(text);return Convert.ToBase64String(Os.Win?Run(b,true):b);}
 public static string Open(string kept){if(string.IsNullOrEmpty(kept))return "";var b=Convert.FromBase64String(kept);return Encoding.UTF8.GetString(Os.Win?Run(b,false):b);}
}
}
