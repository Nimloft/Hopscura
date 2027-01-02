using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// What was asked for: where the exit may be, what the entry server must keep to, and how to choose.
public sealed class Route {
 public string Where="",Pick="",HomeCode="",BothHops="",Avoid="",EntryServer="",ProfileName="",InheritedCountry="",Near="";          // Near: where the exit was that it goes back to, "nl-ams"
 public bool HomeSet,HomeGuessed;                       // HomeSet: given by the person
 public List<string> Include=new List<string>(),Cities=new List<string>(),Exclude=new List<string>(),Hosts=new List<string>(),OnlyHosts=new List<string>();
 public bool Owned,Separate,Strict,Privacy,NewExit,SameCity,Compare,CompareSpeed,Learned,ClearRules,RankOnly,Picked,Back;                  // Picked: the person chose this very server. Back: going back to an earlier one
 public int Blocked;                                    // How many fitted, but the person chose never to use them
 public int Samples=5,TimeoutMs=1000,Top=5,MaxPerCity=2,Rounds=3,PerVisit=4,SpeedMB=25;
 public Rules Rules=new Rules();
 public JsonObject Dns;
 public ObscuraState CityNow;
 // Countries and cities go together: an exit counts when it is in one of either. A city is its country and Mullvad's code for it, "nl-ams".
 public bool Chosen {get{return Include.Count+Cities.Count>0;}}
 public static string City(string country,string city){return (country+"-"+city).ToLowerInvariant();}
 public bool Takes(string country,string city){return Include.Contains(country.ToUpperInvariant()) || Cities.Contains(City(country,city));}
 public static List<string> CitySet(string list){
  var all=(list??"").Split(',').Where(x=>x!="").Distinct().ToList();
  if(all.Count>100 || all.Any(x=>!Regex.IsMatch(x,@"\A[a-z]{2}-[a-z0-9]{1,8}\z")))throw new Exception("Invalid exit cities.");return all;
 }
 public Route Copy(){return (Route)MemberwiseClone();}
}

public sealed partial class Engine {
 // Single spaces between words, as a space at either end would be lost in a file name. The plugin has the same rule (PROFILE_NAME in bin/logic.js, and ui/pi.html).
 public const string ProfilePattern=@"\A(?=.{1,32}\z)[A-Za-z0-9_-]+( [A-Za-z0-9_-]+)*\z";
 // The app lists the old names of renamed profiles. Keys, scripts and jobs that are already running may still use one.
 public string ProfileNow(string name){
  if(string.IsNullOrEmpty(name) || !Regex.IsMatch(name,ProfilePattern))return name??"";
  if(Profiles.Get(name)!="")return name;
  foreach(var x in User.Rows("Renamed"))if(x.S("from").Equals(name,StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(x.S("to"),ProfilePattern) && Profiles.Get(x.S("to"))!="")return x.S("to");
  return name;
 }
 // Fills a route from a saved profile. Everything in it is checked again, because any program of the person can write there.
 public Route UseProfile(string name,Route from){
  if(!Regex.IsMatch(name??"",ProfilePattern))throw new Exception("Invalid profile name.");
  name=ProfileNow(name);var p=Profiles.Object(name);if(p==null)throw new Exception("Unknown profile: "+name);
  var r=from.Copy();r.Dns=null;var dns=p.O("dns");
  if(dns!=null){if(dns.S("provider")=="network")throw new Exception("A profile cannot use DNS outside the VPN.");DnsChoice.Of(this,dns);r.Dns=dns;}
  string where=p.S("where");var relay=p.O("relay");
  if(!new[]{"Local","International","Countries","Abroad","Exclude"}.Contains(where) || !p.IsBool("privacy") || !p.IsBool("test") || !relay.Has("only") || !relay.Has("exclude"))throw new Exception("Invalid profile data.");
  r.Include=Countries.Set(p.S("countries"),"Exits");r.Exclude=Countries.Set(p.S("exclude"),"Excluded exits");
  r.Cities=where=="Countries"?Route.CitySet(p.S("cities")):new List<string>();
  if(where=="Countries" && !r.Chosen)throw new Exception("Profile needs exit countries.");
  r.BothHops=where=="Abroad" || where=="Exclude"?where:"";r.Avoid=p.S("exclude");r.EntryServer=relay.S("id");
  r.Rules=Rules.Make(relay.S("only"),relay.S("exclude"),r.EntryServer);
  r.ClearRules=r.Rules.Only=="" && r.Rules.Exclude=="" && r.EntryServer=="";rulesReady=false;
  r.Hosts=Net.Hosts(p.S("hosts"));if(p.Is("owned"))r.Owned=true;
  r.Separate=p.Is("separate");r.Strict=p.Is("strict");r.Privacy=p.Is("privacy");
  r.Where=where=="Local"?"Local":"International";r.Pick=p.Is("test")?"T":"1";r.ProfileName=name;return r;
 }
 const string NoZone="Your time zone does not say which country you are in. Set it to a city in your country, then try again.";
 // The same limits for ranking and for one chosen exit.
 public Route UseBothHops(Route from){
  if(from.BothHops!="Abroad" && from.BothHops!="Exclude")throw new Exception("Choose Abroad or Exclude for both hops.");
  var r=from.Copy();var codes=Countries.Set(from.Avoid,"Both hops");
  if(from.BothHops=="Abroad"){
   if(r.HomeGuessed)throw new Exception(NoZone);
   if(!Regex.IsMatch(r.HomeCode,"^[A-Za-z]{2}$"))throw new Exception("No home country available. Check your Windows region.");
   if(!codes.Contains(r.HomeCode.ToUpperInvariant()))codes.Add(r.HomeCode.ToUpperInvariant());
  }
  if(codes.Count==0)throw new Exception("Enter countries to exclude from both hops.");
  r.Rules=Rules.Make("",string.Join(",",codes),r.EntryServer);r.Include=new List<string>();r.Cities=new List<string>();r.Exclude=codes;r.ClearRules=false;
  Say("Both hops exclude "+r.Rules.Exclude+". Connecting replaces the entry server rules.");return r;
 }
 // "Maximum privacy" of the app, with the same lists (Private.cs, which says why these). Neither server is ever in the home country.
 public static JsonObject PrivateProfile(string home){
  Func<string,string> abroad=codes=>string.Join(",",codes.Split(',').Where(c=>!c.Equals(home,StringComparison.OrdinalIgnoreCase)));
  return Js.Make(("where","Countries"),("countries",abroad("CH,EE,FI,PL")),("exclude",""),("relay",Js.Make(("only",abroad("CH,CZ,PL")),("exclude",""))),("privacy",true),("test",false),("strict",true),
   ("separate",true),("hosts","DataPacket"),("owned",true),("dns",Js.Make(("provider","obscura"))));
 }
 // What limits the exits beyond their country, for a message about finding none.
 static string Limits(Route r){
  var all=new List<string>();if(r.Owned)all.Add("You allow only servers Mullvad owns.");
  if(r.Hosts.Count>0)all.Add("You avoid these hosting companies: "+string.Join(", ",r.Hosts)+".");
  if(r.Blocked>0)all.Add("You chose never to use "+(r.Blocked==1?"a server":r.Blocked+" servers")+" there.");return string.Join(" ",all);
 }
}
}
