using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hopscura {

public static class Net {
 // Only literal public IPv4 addresses are ever pinged or blocked. Private and special ranges are not.
 public static bool Public(string address){
  IPAddress ip;if(!Regex.IsMatch(address??"",@"\A([0-9]{1,3}\.){3}[0-9]{1,3}\z") || !IPAddress.TryParse(address,out ip) || ip.ToString()!=address)return false;
  var b=ip.GetAddressBytes();int a=b[0],c=b[1],d=b[2];
  return !(a==0 || a==10 || a==127 || a>=224 || (a==100 && c>=64 && c<=127) || (a==169 && c==254) || (a==172 && c>=16 && c<=31)
   || (a==192 && (c==168 || (c==0 && (d==0 || d==2)) || (c==88 && d==99))) || (a==198 && (c==18 || c==19 || (c==51 && d==100))) || (a==203 && c==0 && d==113));
 }
 public static double Km(double lat1,double lon1,double lat2,double lon2){
  double rad=Math.PI/180,a=(lat2-lat1)*rad,b=(lon2-lon1)*rad;
  double h=Math.Pow(Math.Sin(a/2),2)+Math.Cos(lat1*rad)*Math.Cos(lat2*rad)*Math.Pow(Math.Sin(b/2),2);
  return 2*6371*Math.Asin(Math.Min(1.0,Math.Sqrt(h)));
 }
 public static double Median(IEnumerable<double> values){var s=values.OrderBy(x=>x).ToArray();return (s[(s.Length-1)/2]+s[s.Length/2])/2.0;}

 // ---- Web requests. "from" binds them to one adapter's address, so they cannot leave another way: a request fails rather than go around the VPN.
 static HttpClient Client(string from,AddressFamily family,int connectMs,Action<double> connected,bool site=false){
  var h=new SocketsHttpHandler{AllowAutoRedirect=!site,UseCookies=true,UseProxy=from!=null || family!=AddressFamily.Unspecified?false:true,AutomaticDecompression=from==null?DecompressionMethods.All:DecompressionMethods.None,ConnectTimeout=TimeSpan.FromMilliseconds(connectMs),PooledConnectionLifetime=TimeSpan.FromMinutes(2)};
  if(from!=null || family!=AddressFamily.Unspecified)h.ConnectCallback=async (c,stop)=>{
   var s=new Socket(family==AddressFamily.InterNetworkV6?AddressFamily.InterNetworkV6:AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
   try{
    if(from!=null)s.Bind(new IPEndPoint(IPAddress.Parse(from),0));
    IPAddress to;if(!IPAddress.TryParse(c.DnsEndPoint.Host.Trim('[',']'),out to))to=(await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host,s.AddressFamily,stop)).First();
    if(site && !Public(to.ToString()))throw new IOException("Not a public address.");
    var clock=Stopwatch.StartNew();await s.ConnectAsync(new IPEndPoint(to,c.DnsEndPoint.Port),stop);if(connected!=null)connected(clock.Elapsed.TotalMilliseconds);
    return new NetworkStream(s,true);
   }catch{s.Dispose();throw;}
  };
  return new HttpClient(h){Timeout=Timeout.InfiniteTimeSpan};
 }
 static readonly HttpClient plain=Client(null,AddressFamily.Unspecified,15000,null);
 public static async Task<string> TextAsync(string url,int ms){
  using(var stop=new CancellationTokenSource(ms))try{
   using(var r=await plain.GetAsync(url,stop.Token)){
    if(!r.IsSuccessStatusCode)throw new HttpRequestException("The server answered with error "+(int)r.StatusCode+".",null,r.StatusCode);
    return await r.Content.ReadAsStringAsync(stop.Token);
   }
  }catch(OperationCanceledException){throw new TimeoutException("The operation has timed out.");}
 }
 // Nothing on any problem.
 public static string Try(string url,string from,AddressFamily family,int connectMs,int ms,Action<double> connected=null){
  try{using(var web=Client(from,family,connectMs,connected))using(var stop=new CancellationTokenSource(ms))using(var r=web.GetAsync(url,stop.Token).GetAwaiter().GetResult())return r.IsSuccessStatusCode?r.Content.ReadAsStringAsync(stop.Token).GetAwaiter().GetResult():null;}
  catch(Exception){return null;}
 }
 // A public name, as people type it. No address, no name of a device at home.
 public static bool SiteName(string host){
  return host!=null && host.Length<=253 && Regex.IsMatch(host,@"\A([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9]\z") && !Regex.IsMatch(host,@"\.(local|localhost|internal|lan|home|arpa|test|invalid|example|onion)\z");
 }
 // A browser's own headers, because many sites refuse anything else. Every step of a redirect has to be a public website too.
 public static int SiteCode(string host,string from){
  string url="https://"+host+"/";
  try{
   using(var stop=new CancellationTokenSource(15000))using(var web=Client(from,AddressFamily.InterNetwork,8000,null,true))for(int step=0;step<6;step++){
    using(var q=new HttpRequestMessage(HttpMethod.Get,url)){
     q.Headers.TryAddWithoutValidation("User-Agent",Browser);q.Headers.TryAddWithoutValidation("Accept","text/html,application/xhtml+xml,*/*;q=0.8");q.Headers.TryAddWithoutValidation("Accept-Language","en");
     using(var r=web.Send(q,HttpCompletionOption.ResponseHeadersRead,stop.Token)){
      int code=(int)r.StatusCode;var to=r.Headers.Location;if(code<300 || code>=400 || to==null)return code;
      to=new Uri(new Uri(url),to);if(to.Scheme!="https" || !to.IsDefaultPort || !SiteName(to.Host))return code;url=to.AbsoluteUri;
     }
    }
   }
   return 310;                                              // It answers, but keeps sending you on.
  }catch(Exception){return 0;}
 }
 public const string Browser="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/144.0.0.0 Safari/537.36";
 static double? Mbps(double bytes,double seconds){if(bytes<=0 || seconds<=0)return null;double rate=bytes*8/1e6/seconds;return Math.Round(rate,rate<10?1:0,MidpointRounding.ToEven);}
 // Without the time to connect. One cut off by the time limit still says how fast it was.
 public static double? Download(string from,int mb){
  long got=0;Stopwatch clock=null;
  try{
   using(var web=Client(from,AddressFamily.InterNetwork,5000,null))using(var stop=new CancellationTokenSource(30000))
   using(var r=web.GetAsync("https://speed.cloudflare.com/__down?bytes="+mb*1000000L,HttpCompletionOption.ResponseHeadersRead,stop.Token).GetAwaiter().GetResult()){
    if(!r.IsSuccessStatusCode)return null;
    clock=Stopwatch.StartNew();var part=new byte[1<<17];
    using(var s=r.Content.ReadAsStream(stop.Token)){int n;while((n=s.ReadAsync(part,0,part.Length,stop.Token).GetAwaiter().GetResult())>0)got+=n;}
   }
  }catch(OperationCanceledException){}catch(Exception){return null;}
  return clock==null?null:Mbps(got,clock.Elapsed.TotalSeconds);
 }
 sealed class Pushed:HttpContent {
  public long Sent;public Stopwatch Clock;readonly long size;public Pushed(long size){this.size=size;Headers.TryAddWithoutValidation("Content-Type","application/octet-stream");}
  protected override Task SerializeToStreamAsync(Stream to,TransportContext c){return SerializeToStreamAsync(to,c,CancellationToken.None);}
  protected override async Task SerializeToStreamAsync(Stream to,TransportContext c,CancellationToken stop){
   var part=new byte[1<<16];Random.Shared.NextBytes(part);Clock=Stopwatch.StartNew();
   while(Sent<size){int n=(int)Math.Min(part.Length,size-Sent);await to.WriteAsync(part,0,n,stop);Sent+=n;}
  }
  protected override bool TryComputeLength(out long length){length=size;return true;}
 }
 public static double? Upload(string from,int mb){
  var body=new Pushed(mb*1000000L);
  try{
   using(var web=Client(from,AddressFamily.InterNetwork,5000,null))using(var stop=new CancellationTokenSource(30000))
   using(var r=web.PostAsync("https://speed.cloudflare.com/__up",body,stop.Token).GetAwaiter().GetResult()){if(!r.IsSuccessStatusCode)return null;}
  }catch(OperationCanceledException){}catch(Exception){return null;}
  return body.Clock==null?null:Mbps(body.Sent,body.Clock.Elapsed.TotalSeconds);
 }

 // ---- Who hosts an entry server. Obscura does not say, so this goes by the network that announces its address. Every one of these
 // belonged to Datacamp Limited, which Mullvad calls DataPacket, when they were looked up in RIPEstat on 23 December 2026.
 // Any other address is unknown, never "different".
 static readonly Dictionary<string,string[]> EntryHosts=new Dictionary<string,string[]>{{"DataPacket",("121.127.40.0/24 121.127.44.0/24 138.199.24.0/23 138.199.40.0/23 138.199.51.0/24 152.233.22.0/23 "+
  "152.233.58.0/24 152.233.78.0/24 156.146.53.0/24 169.150.246.0/24 185.156.47.0/24 185.229.190.0/23 195.181.166.0/24 195.181.170.0/24 "+
  "212.102.40.0/23 212.102.48.0/24 212.102.54.0/23 212.102.58.0/23 46.151.196.0/24 79.127.130.0/24 79.127.137.0/24 79.127.207.0/24 "+
  "79.127.209.0/24 79.127.216.0/24 79.127.221.0/24 79.127.223.0/24 79.127.224.0/24 79.127.229.0/24 79.127.246.0/24 79.127.249.0/24 "+
  "79.127.255.0/24 84.17.54.0/23 87.249.128.0/24 89.187.166.0/23 89.187.170.0/23 89.187.184.0/22 89.222.109.0/24 89.222.113.0/24 "+
  "95.173.193.0/24 95.173.207.0/24").Split(' ')},{"IT7 Networks",new[]{"212.50.232.0/22"}}};
 static uint Number(string ip){var b=IPAddress.Parse(ip).GetAddressBytes();return (uint)b[0]<<24|(uint)b[1]<<16|(uint)b[2]<<8|b[3];}
 public static string EntryHost(string address){
  if(!Public(address))return "";
  uint ip=Number(address);
  foreach(var h in EntryHosts)foreach(var range in h.Value){var p=range.Split('/');uint mask=uint.MaxValue<<(32-int.Parse(p[1]));if((ip&mask)==(Number(p[0])&mask))return h.Key;}
  return "";
 }

 // ---- Hosting companies as Mullvad names them. Obscura's entry servers and Mullvad's exits do not use the same name for one of them.
 public static readonly string[] HostNames={"DataPacket","Tzulo","M247","31173","xtom","Eisenia","hostuniversal","HostRoyale","Zenlayer","Blix","techfutures","iRegister","Creanova","Veloxserv","PrivateLayer"};
 public static List<string> Hosts(string list){
  var set=new List<string>();
  foreach(var part in Regex.Split(list??"","[,;]").Select(x=>x.Trim()).Where(x=>x!="")){
   if(!Regex.IsMatch(part,@"\A[A-Za-z0-9][A-Za-z0-9 ._&-]{0,39}\z"))throw new Exception("Not a hosting company: '"+part+"'. Use Mullvad's name for it, e.g. DataPacket.");
   string name=new[]{"Datacamp","Datacamp Limited","CDN77"}.Contains(part,StringComparer.OrdinalIgnoreCase)?"DataPacket":part;
   if(!set.Contains(name,StringComparer.OrdinalIgnoreCase))set.Add(name);
  }
  return set;
 }
 // A misspelt name would exclude nothing, so it is refused. One that has left Mullvad's list is fine: it has no exits.
 public static void KnownHosts(IEnumerable<string> names,IEnumerable<JsonObject> servers){
  var known=servers.Select(s=>s.S("provider")).Where(x=>x!="").Concat(HostNames).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToList();
  foreach(var n in names)if(!known.Contains(n,StringComparer.OrdinalIgnoreCase))throw new Exception("Mullvad has no hosting company '"+n+"'. Choose from: "+string.Join(", ",known)+".");
 }
 public static NetworkInterface Tunnel(){
  return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.OperationalStatus!=OperationalStatus.Down && (n.Name.StartsWith("Obscura",StringComparison.OrdinalIgnoreCase) || n.Description.StartsWith("Obscura",StringComparison.OrdinalIgnoreCase)));
 }
}
}
