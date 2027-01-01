using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Exits by city and by server, from the list the helper saved last. A city is its country and Mullvad's code for it, such as "nl-ams".
partial class Desktop {
 const string PlaceTitle="Choose a city or server",CityPattern=@"\A[a-z]{2}-[a-z0-9]{1,8}\z";
 sealed class ExitServer {public string Id,Server,Code,City,Key;}
 static List<ExitServer> exitServers=new List<ExitServer>();static string exitServersFrom="";static Dictionary<string,string> cityNames=new Dictionary<string,string>();
 static List<ExitServer> ExitServers(){
  string raw="",from="";
#if PREVIEW
  from="preview";raw="{\"exits\":["+string.Join(",","nl-ams-wg-006|Amsterdam nl-ams-wg-101|Amsterdam nl-rtm-wg-001|Rotterdam be-bru-wg-101|Brussels ie-dub-wg-101|Dublin gb-lon-wg-001|London us-lax-wg-101|Los_Angeles jp-tyo-wg-001|Tokyo".Split(' ').Select(x=>x.Split('|')).Select(x=>"{\"id\":\"mullvad-"+x[0]+"\",\"provider_id\":\""+x[0]+"\",\"country_code\":\""+x[0].Substring(0,2)+"\",\"city_code\":\""+x[0].Substring(3,3)+"\",\"city_name\":\""+x[1].Replace('_',' ')+"\"}"))+"]}";
  if(from==exitServersFrom)return exitServers;
#else
  string file=Path.Combine(Places.Data,"catalog","exits.json");
  try{var info=new FileInfo(file);from=info.Exists?info.LastWriteTimeUtc.Ticks+" "+info.Length:"none";if(from==exitServersFrom)return exitServers;if(info.Exists)raw=ReadShared(file);}
  catch(IOException){return exitServers;}catch(UnauthorizedAccessException){return exitServers;}
#endif
  exitServers=ExitsIn(raw);exitServersFrom=from;cityNames=exitServers.GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.First().City);return exitServers;
 }
 static List<ExitServer> ExitsIn(string raw){
  return (Val(Parse(raw),"exits") as System.Collections.IEnumerable??new object[0]).OfType<Map>()
   .Select(x=>new ExitServer{Id=S(x,"id"),Server=S(x,"provider_id",S(x,"id")),Code=S(x,"country_code").ToUpperInvariant(),City=S(x,"city_name",S(x,"city_code")),Key=(S(x,"country_code")+"-"+S(x,"city_code")).ToLowerInvariant()})
   .Where(x=>Regex.IsMatch(x.Id,@"\A[a-z0-9][a-z0-9-]{2,63}\z") && Regex.IsMatch(x.Key,CityPattern)).ToList();
 }
 // The same name can be in two countries.
 static string CityName(string key){ExitServers();string name;return !cityNames.TryGetValue(key,out name)?key:cityNames.Count(x=>x.Value==name)>1?name+" ("+CountryName(key.Substring(0,2).ToUpperInvariant())+")":name;}
 static string PlaceName(string code){return code.Contains('-')?CityName(code):CountryName(code.ToUpperInvariant());}
 static bool ValidCities(string saved){var all=saved.Split(',');return saved=="" || (all.Length<=100 && all.All(x=>Regex.IsMatch(x,CityPattern)));}
 // Where a profile may exit, as countries and cities in one list.
 static string ExitsOf(Map p){return string.Join(",",new[]{S(p,"countries"),S(p,"cities")}.Where(x=>x!=""));}
 // One that was saved and is not in the list stays, as with hosting companies.
 PickField CityField(Panel p,string saved){
  ExitServers();var keys=cityNames.Keys.ToList();
  return Picker(p,"Or in one of these cities (optional)","city","cities",keys.Count==0?"The cities appear here after your first connection.":"No other city matches.",saved.Split(',').Where(c=>Regex.IsMatch(c,CityPattern)).Distinct().ToList(),keys,
   word=>{var hit=keys.Where(k=>k.Equals(word,StringComparison.OrdinalIgnoreCase) || cityNames[k].Equals(word,StringComparison.OrdinalIgnoreCase) || CityName(k).Equals(word,StringComparison.OrdinalIgnoreCase)).ToList();return hit.Count==1?hit[0]:null;},CityName);
 }
 // The fastest exit in a country or a city, without a profile. Companies to avoid still count.
 Map There(string code,string not,bool owned,string city=""){
  var q=new Map{{"action","connect"},{"where","International"},{"countries",code},{"exclude",not},{"privacyMode",true},{"excludeHosts",string.Join(",",HostList(S(ChosenRules(),"hosts")))},{"ownedOnly",owned}};
  if(city!="")q["cities"]=city;return q;
 }
 void ConnectCity(string key,string name=""){string known=CityName(key);Send(There("","",Yes(ChosenRules(),"owned"),key),known==key && name!=""?name:known);}
 static string Servers(int n){return n==1?"1 server":n+" servers";}
 // Every city, by country, and every server. A server only shows once something is typed. In the search of the whole app they come after everything else.
 List<Hit> PlaceHits(bool whole){
  var all=ExitServers();var kept=new HashSet<string>(whole?Favourites().Select(f=>S(f,"id")):new string[0]);var never=new HashSet<string>(Blocked().Select(f=>S(f,"id")));string to=whole?"Connect to ":"";
  return all.GroupBy(x=>x.Key).OrderBy(g=>CountryName(g.First().Code)).ThenBy(g=>g.First().City).Select(g=>new Hit{Title=to+g.First().City,About=CountryName(g.First().Code)+"  ·  "+Servers(g.Count()),Words=g.First().Code+" city",Go=()=>ConnectCity(g.Key)})
   .Concat(all.Where(x=>!kept.Contains(x.Id)).OrderBy(x=>x.Server,StringComparer.Ordinal).Select(x=>new Hit{Title=to+x.Server,About=x.City+", "+CountryName(x.Code)+(never.Contains(x.Id)?"  ·  Never used":""),Words="server",Last=true,Go=()=>ConnectExit(new Map{{"id",x.Id},{"server",x.Server},{"city",x.City}})})).ToList();
 }
 void ChoosePlace(){
  var all=PlaceHits(false);if(all.Count==0)throw new Exception("The list of cities and servers appears after your first connection.");
  ShowSearch(all);
 }
}
