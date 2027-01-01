using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Authentication;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The Tests page: is this connection private, why does one site not load, and how fast is it. The speed tests are in Measurements.cs.
partial class Desktop {
 const int CheckPage=9;
 // Level is ok, look or info. Go is what the button does, if there is one.
 sealed class Finding {public string Level,Title,Detail,Button;public Action Go;}
 Finding Found(string level,string title,string detail,string button=null,Action go=null){return new Finding{Level=level,Title=title,Detail=detail,Button=button,Go=go};}
 static void Show(Panel p,Finding f,Func<Panel,string,Action,Button> button){
  var line=Item(p);
  if(f.Button!=null){var b=button(Line(line),f.Button,f.Go);b.Margin=new Thickness(12,0,0,0);DockPanel.SetDock((UIElement)b.Parent,Dock.Right);}
  var mark=Icon(line,f.Level=="ok"?"\U000F0144":f.Level=="info"?"\U000F0288":"\U000F04E8",f.Level=="ok"?Good:f.Level=="info"?Muted:Amber,17);mark.Margin=new Thickness(2,0,14,0);
  var words=Add(line,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
  Text(words,f.Title,15,White,true);Text(words,f.Detail,13,Muted).Margin=new Thickness(0,2,8,0);
 }
 void ShowAll(Panel p,IEnumerable<Finding> all){foreach(var f in all)Show(p,f,(row,title,go)=>Btn(row,title,go));}

 // ---- Privacy check
 StackPanel privacyRows;Button privacyRun,siteRun;
 static Map PrivacyReport(){
#if PREVIEW
  return new Map{{"time",Now},{"mullvad",true},{"dnsOk",true},{"checked",2},{"ipv6","none"},{"server","nl-ams-wg-006"},{"dns",S(Dns,"provider")}};
#else
  return Parse(Value("PrivacyReport"));
#endif
 }
 // The helper leaves out addresses, so none are kept.
 void KeepPrivacy(Map st){
  var report=new Map{{"time",Num(st,"time")},{"server",Regex.Replace(S(st,"exit"),"^mullvad-","")},{"dns",S(Dns,"provider")}};
  foreach(var k in new[]{"mullvad","dnsOk","checked","ipv6"})report[k]=Val(st,k);
  Save("PrivacyReport",report);
 }
 List<Finding> Privacy(Map r){
  var list=new List<Finding>();string provider=S(r,"dns")==""?S(Dns,"provider"):S(r,"dns"),ipv6=S(r,"ipv6"),kill=KillText();
  Action other=NewExit,dnsPage=()=>Open(DnsPage),firewall=()=>Open(5);
  list.Add(Yes(r,"mullvad")?Found("ok","Your traffic leaves through Mullvad","Sites see the address of "+S(r,"server","your exit")+", not yours.")
   :Found("look","Your traffic is not leaving through Mullvad","Sites may see your own address. Try another exit.",ChangeExit,other));
  list.Add(Num(r,"checked")==0?Found("look","DNS could not be checked","No lookup reached the test server. Run the check again, or try another exit.","DNS settings",dnsPage)
   :Yes(r,"dnsOk")?Found("ok","Your DNS lookups go where you chose",(provider==S(Dns,"provider")?S(Dns,"name","Mullvad DNS"):NameOf(provider).Split(':')[0])+" answers them, through the VPN.")
   :provider=="network"?Found("look","DNS goes outside the VPN, as you chose","Your router and its provider see the sites you look up.","DNS settings",dnsPage)
   :Found("look","Some DNS lookups go somewhere else","A server you did not choose also answered. A browser with its own secure DNS setting can cause this.","DNS settings",dnsPage));
  list.Add(ipv6=="none"?Found("ok","Nothing can leak over IPv6","This connection has no IPv6 route.")
   :ipv6=="vpn"?Found("ok","IPv6 goes through the VPN","Sites see your exit's IPv6 address.")
   :ipv6=="leak"?Found("look","IPv6 is going around the VPN",Os.Win?"Turn on the kill switch, which blocks it, or turn IPv6 off for your network adapter in Windows.":"Obscura should block that. Reconnect, then check again.",Os.Win?"Kill switch":"Reconnect",Os.Win?firewall:Reconnect)
   :Found("look","IPv6 could not be checked","IPv6 works here, but Mullvad's test did not answer three times. Run the check again later."));
  list.Add(S(state,"killError")!=""?Found("look","The kill switch is not working",S(state,"killError"),"Kill switch",firewall)
   :kill=="On" || kill=="Blocking" || kill=="Ready"?Found("ok","The kill switch is on","If the VPN drops, only Obscura can use the internet.")
   :Found("info","The kill switch is off","If the VPN drops, programs use your normal connection.","Kill switch",firewall));
  return list;
 }
 static string Verdict(List<Finding> all){int n=all.Count(f=>f.Level=="look");return n==0?"Everything checked is private":n==1?"One thing to look at":n+" things to look at";}
 void RunPrivacy(){Send(new Map{{"action","privacy"}});if(page!=CheckPage)Open(CheckPage);else FillPrivacy();}
 void ChecksView(){
  var box=Box(content);var head=Add(box,new DockPanel());
  privacyRun=Btn(Line(head),"Check privacy",RunPrivacy,true);privacyRun.Margin=new Thickness(0);DockPanel.SetDock((UIElement)privacyRun.Parent,Dock.Right);
  Title(head,box,"Privacy check","It asks Mullvad's test site which address and DNS servers it sees. It takes about ten seconds, or up to 45 if the IPv6 test has to be tried again.");
  Hint(box,"Checks what sites can see. It does not interrupt your connection.");
  privacyRows=Add(box,new StackPanel());FillPrivacy();
  SpeedCard();var both=Pair(content);SiteCard(both);CompareCard(both);
  measured=Add(content,new StackPanel());FillMeasured();UpdateChecks();
 }
 // The result arrives while the job is still ending, so the page follows both.
 bool checkingShown;string checkedFor="";
 // What the page says about the last check depends on these.
 string CheckedFor(){return S(state,"state")+"|"+S(state,"server")+"|"+S(Dns,"provider");}
 bool Checking {get{return busy && lastAction=="privacy" && Num(PrivacyReport(),"time")<requested;}}
 void FillPrivacy(){
  if(privacyRows==null)return;
  privacyRows.Children.Clear();var r=PrivacyReport();
  bool on=S(state,"state")=="connected";checkingShown=Checking;checkedFor=CheckedFor();
  if(checkingShown){Hint(privacyRows,"Checking…");return;}
  if(Num(r,"time")==0){Hint(privacyRows,on?"Not checked yet.":"Not checked yet. Connect first.");return;}
  var all=Privacy(r);Gap(privacyRows,10);
  Text(privacyRows,Verdict(all),20,all.Any(f=>f.Level=="look")?Amber:CheckedHere(r,state,Now)?Good:White,true);
  string at=S(r,"server"),dns=S(r,"dns"),since=!on?". The VPN is off now.":S(state,"server")!="" && at!="" && at!=S(state,"server")?". You have moved to "+S(state,"server")+" since.":dns!="" && S(Dns,"provider")!="" && dns!=S(Dns,"provider")?". You have changed DNS provider since.":"";
  Text(privacyRows,"Checked "+Stamp(r,"time")+" on "+at+since,13,Muted).Margin=new Thickness(0,3,0,4);
  ShowAll(Pair(privacyRows,10),all);
 }
 void UpdateChecks(){
  bool on=preview || (ready && S(state,"state")=="connected");
  if(privacyRows!=null && (checkingShown!=Checking || checkedFor!=CheckedFor()))FillPrivacy();
  if(privacyRun!=null)privacyRun.IsEnabled=on && !busy;
  if(siteRun!=null)siteRun.IsEnabled=on && !siteBusy;
 }

 // ---- Site check
 sealed class SiteFacts {public bool Dns,Other,OtherAsked,Internet;public int Code;public string Fail="";}
 StackPanel siteRows;TextBox siteName;bool siteBusy;int siteRound;
 static string CleanSite(string text){
  text=text.Trim();Uri uri;
  if(!Regex.IsMatch(text,"^[a-z]+://",RegexOptions.IgnoreCase))text="https://"+text;
  string host=Uri.TryCreate(text,UriKind.Absolute,out uri) && (uri.Scheme=="https" || uri.Scheme=="http")?uri.IdnHost.ToLowerInvariant().TrimEnd('.'):"";
  if(host.Length>253 || !Regex.IsMatch(host,@"\A([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9]\z") || Regex.IsMatch(host,@"\.(local|lan|home|internal|localhost|arpa)\z"))throw new Exception("Enter a website, such as example.com.");
  return host;
 }
 // Filters answer with an empty address instead of the real one.
 static bool Real(IPAddress a){return !IPAddress.IsLoopback(a) && !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any);}
 static string Fetch(string url,string accept,out int code){
  var web=(HttpWebRequest)WebRequest.Create(url);
  web.Timeout=web.ReadWriteTimeout=12000;web.UserAgent="Mozilla/5.0 (compatible; Hopscura)";web.Accept=accept;web.MaximumAutomaticRedirections=8;web.Proxy=null;
  web.CookieContainer=new CookieContainer();            // Some sites redirect for ever without one. It is dropped afterwards.
  using(var reply=(HttpWebResponse)web.GetResponse()){
   code=(int)reply.StatusCode;
   if(accept.StartsWith("text/html"))return "";         // Only whether it answers matters.
   using(var reader=new StreamReader(reply.GetResponseStream()))return reader.ReadToEnd();
  }
 }
 static bool HasAddress(string json){
  var root=Parse(json);
  return S(root,"Status")=="0" && Rows(Json.Serialize(Val(root,"Answer"))).Any(a=>{IPAddress ip;return S(a,"type")=="1" && IPAddress.TryParse(S(a,"data"),out ip) && Real(ip);});
 }
 static SiteFacts Look(string host){
  var f=new SiteFacts();int code;
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
  try{f.Dns=System.Net.Dns.GetHostAddresses(host).Any(Real);}catch(Exception){}
  if(!f.Dns){
   try{f.Other=HasAddress(Fetch("https://1.1.1.1/dns-query?type=A&name="+Uri.EscapeDataString(host),"application/dns-json",out code));f.OtherAsked=true;}catch(Exception){}
   return f;
  }
  try{Fetch("https://"+host+"/","text/html,*/*",out code);f.Code=code;}
  catch(WebException e){
   var reply=e.Response as HttpWebResponse;
   if(reply!=null){f.Code=(int)reply.StatusCode;reply.Close();}
   else f.Fail=e.Status==WebExceptionStatus.TrustFailure || e.InnerException is AuthenticationException?"cert":e.Status==WebExceptionStatus.SecureChannelFailure?"secure":"silent";
  }catch(Exception){f.Fail="silent";}
  if(f.Fail!="")try{Fetch("https://1.1.1.1/cdn-cgi/trace","text/plain",out code);f.Internet=true;}catch(Exception){}
  return f;
 }
 Finding Judge(string host,SiteFacts f){
  string filter=S(Dns,"name","Your DNS provider");Action exit=NewExit,find=()=>FindSite(host);
  if(!f.Dns)return f.Other?Found("look","Your DNS filter is blocking "+host,filter+" gives no address for it, but unfiltered DNS does. Pause filtering, or allow the site with your provider.","DNS settings",()=>Open(DnsPage))
   :f.OtherAsked?Found("info",host+" has no address","Two DNS providers do not know it. Check the spelling. If it is right, the site itself is down."):Found("look","DNS is not answering","Neither your provider nor another one answered. Try another exit.",ChangeExit,exit);
  if(f.Fail=="cert")return Found("look",host+" does not have a valid certificate","Do not sign in there. The site may be set up wrongly, or a filter may be showing its own page.");
  if(f.Fail!="")return !f.Internet?Found("look","This connection is not working","Other sites do not answer either. Try another exit.",ChangeExit,exit)
   :Found("look",host+" does not answer this exit","Other sites work. It may be down, or it may ignore VPN addresses. Try another exit to find out.",SiteFind,find);
  if(f.Code==403 || f.Code==429 || f.Code==451)return Found("look",host+" may be refusing this exit",(f.Code==451?"It says it is not available in the exit's country":f.Code==429?"It says this address has sent too many requests":"It answered, but refused the request")+" (error "+f.Code+"). Another exit often helps.",SiteFind,find);
  if(f.Code>=500)return Found("look",host+" is having problems","It answered with error "+f.Code+". This is usually the site's own fault. Try again later, or try another exit.",ChangeExit,exit);
  return Found("ok",host+" answers from this exit","DNS and the connection are fine. If your browser still shows a problem, try a private window or turn off its extensions for the site.");
 }
 void SiteCard(Panel to){
  var box=Box(to);Title(box,box,"Why won't a site load?","It looks the site up and opens it once. If your DNS has no answer, it also asks Cloudflare. Hopscura does not save the site.");
  Hint(box,"Tells you whether the DNS filter, the exit or the site is the likely cause.");
  Label(box,"Website");var row=Add(box,new DockPanel());
  siteRun=Btn(Line(row),"Check site",CheckSite);siteRun.Margin=new Thickness(0);DockPanel.SetDock((UIElement)siteRun.Parent,Dock.Right);
  siteName=Named(Add(row,new TextBox{Margin=new Thickness(0,0,12,0),MaxLength=300}),"Website");
  siteName.KeyDown+=(o,e)=>{if(e.Key==Key.Enter && siteRun.IsEnabled)Safe(CheckSite);};
  siteRows=Add(box,new StackPanel());
 }
 void CheckSite(){
  if(preview)return;
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  string host=CleanSite(siteName.Text);int round=++siteRound;var rows=siteRows;
  siteBusy=true;UpdateChecks();rows.Children.Clear();Hint(rows,"Checking "+host+"…");
  Task.Run(()=>{
   var facts=Look(host);
   window.Dispatcher.BeginInvoke(new Action(()=>Safe(()=>{
    if(round==siteRound)siteBusy=false;
    UpdateChecks();if(round!=siteRound || rows!=siteRows)return;
    rows.Children.Clear();Gap(rows,4);ShowAll(rows,new[]{Judge(host,facts)});
   })));
  });
 }
}
