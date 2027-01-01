using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace Hopscura {

// A newer version of Hopscura on GitHub, and its download. GitHub lists a SHA-256 for every file, so one that was damaged or changed on
// the way is thrown away. That says nothing about a release that was wrong to begin with.
public sealed class Release {
 public const string Project="Nimloft/Hopscura";
 public string Version="",File="",Url="",Hash="";public long Size;
 public bool Complete {get{return Url!="";}}
 // Null without a newer version. Only a file of this project, with the name it always has, can be downloaded.
 public static Release Of(string json,Version current,bool windows){
  var root=Js.Object(json);var m=Regex.Match(root.S("tag_name"),@"\Av?(\d{1,4}\.\d{1,4}\.\d{1,4})\z");
  if(!m.Success || new Version(m.Groups[1].Value)<=new Version(current.Major,current.Minor,current.Build))return null;
  var r=new Release{Version=m.Groups[1].Value};r.File="Hopscura-"+r.Version+(windows?"-Windows-x64.zip":"-Linux-x64.tar.gz");
  var a=root.Rows("assets").FirstOrDefault(x=>x.S("name")==r.File);var hash=Regex.Match(a.S("digest"),@"\Asha256:([0-9a-f]{64})\z");
  string from="https://github.com/"+Project+"/releases/download/"+root.S("tag_name")+"/"+r.File;
  if(hash.Success && a.S("browser_download_url")==from && a.L("size")>0 && a.L("size")<500000000){r.Url=from;r.Hash=hash.Groups[1].Value;r.Size=a.L("size");}
  return r;
 }
 static bool Same(string file,string hash){return Files.Hash(file).Equals(hash,StringComparison.OrdinalIgnoreCase);}
 // Returns the finished file. An earlier download of the same file is used again, and another file with this name is left alone.
 public string Get(string folder,Action<int> percent,CancellationToken stop){
  string to=Path.Combine(folder,File),part;
  for(int n=2;System.IO.File.Exists(to);n++){if(Same(to,Hash))return to;to=Path.Combine(folder,n+"-"+File);}
  part=to+".part";
  try{
   using(var web=new HttpClient(new SocketsHttpHandler{ConnectTimeout=TimeSpan.FromSeconds(15)}){Timeout=Timeout.InfiniteTimeSpan}){
    web.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent","Hopscura");
    using(var quiet=CancellationTokenSource.CreateLinkedTokenSource(stop)){
     quiet.CancelAfter(30000);
     using(var reply=web.Send(new HttpRequestMessage(HttpMethod.Get,Url),HttpCompletionOption.ResponseHeadersRead,quiet.Token)){
      if(!reply.IsSuccessStatusCode)throw new Exception("GitHub answered with error "+(int)reply.StatusCode+".");
      long got=0;var block=new byte[1<<17];int said=-1,count;
      using(var from=reply.Content.ReadAsStream(quiet.Token))using(var file=new FileStream(part,FileMode.Create,FileAccess.Write,FileShare.None))
       while((count=from.ReadAsync(block,0,block.Length,quiet.Token).GetAwaiter().GetResult())>0){
        quiet.CancelAfter(30000);                         // Half a minute without anything is the end of it.
        got+=count;if(got>Size)break;file.Write(block,0,count);int p=(int)(100*got/Size);if(p!=said){said=p;percent(p);}
       }
     }
    }
   }
   if(new FileInfo(part).Length!=Size || !Same(part,Hash))throw new Exception("The download is damaged or is not the file that GitHub lists, so it was deleted. Try again.");
   System.IO.File.Move(part,to);Mark(to);return to;
  }catch(OperationCanceledException){if(stop.IsCancellationRequested)throw;throw new Exception("The download stopped. Try again.");}
  catch(HttpRequestException){throw new Exception("GitHub could not be reached. Try again.");}
  finally{try{System.IO.File.Delete(part);}catch(IOException){}catch(UnauthorizedAccessException){}}
 }
 // As a browser does, so that Windows still looks at the program before it starts.
 static void Mark(string file){if(Os.Win)try{System.IO.File.WriteAllText(file+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");}catch(Exception){}}
}
}
