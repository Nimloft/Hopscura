using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Hopscura {
// hopscura-tests [part ...]     every part, or only these.
// hopscura-tests --sent <file>  whether the helper takes everything the plugin asked for in tests/deck.test.js.
static partial class Tests {
 static int checks;
 static void Must(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
 static void Same(object want,object got,string what){Must(Equals(want?.ToString()??"",got?.ToString()??""),what+": expected '"+want+"', got '"+got+"'");}
 static string Refused(Action a,string what){checks++;try{a();}catch(Exception e){return e.Message;}throw new Exception("Accepted: "+what);}
 static string root;static int folders;
 static string Fresh(){string f=Path.Combine(root,(++folders).ToString());Directory.CreateDirectory(f);return f;}
 static Engine Make(FakePlatform p){string f=Fresh();var e=new Engine(p,Path.Combine(f,"data"),Path.Combine(f,"settings"),Path.Combine(f,"machine"));Directory.CreateDirectory(e.Data);if(p.Dns1 is FakeWinDns)((FakeWinDns)p.Dns1).P=p;return e;}
 static JsonObject Status(Engine e){return Js.Object(Files.TryRead(e.StatusFile));}

 static int Main(string[] args){
  if(args.Length>0 && args[0]=="--look"){Look();return 0;}
  if(args.Length>0 && args[0]=="--sent" && (args.Length<2 || !File.Exists(args[1]))){Console.WriteLine("No list of requests there. tests/deck.test.js makes one when DECK_SENT is set.");return 1;}
  if(args.Length>1 && args[0]=="--sent"){root=Path.Combine(Path.GetTempPath(),"hopscura-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);try{return Sent(File.ReadAllLines(args[1]));}finally{Directory.Delete(root,true);}}
  root=Path.Combine(Path.GetTempPath(),"hopscura-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);int bad=0;
  try{
   var all=typeof(Tests).GetMethods(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Where(m=>m.Name.StartsWith("Test") && m.GetParameters().Length==0 && (args.Length==0 || args.Contains(m.Name.Substring(4),StringComparer.OrdinalIgnoreCase))).ToList();
   foreach(var m in all){
    var clock=Stopwatch.StartNew();int before=checks;
    try{m.Invoke(null,null);Console.WriteLine("ok    "+m.Name.Substring(4).PadRight(14)+(checks-before)+" checks, "+clock.ElapsedMilliseconds+" ms");}
    catch(Exception x){bad++;var e=x.InnerException??x;Console.WriteLine("WRONG "+m.Name.Substring(4)+": "+e.Message+(e.GetType()==typeof(Exception)?"":"\n"+e.StackTrace));}
   }
   Console.WriteLine(bad==0?"All "+all.Count+" parts passed, "+checks+" checks":bad+" of "+all.Count+" parts went wrong");
  }finally{try{Directory.Delete(root,true);}catch(IOException){}}
  return bad==0?0:1;
 }
}
}
