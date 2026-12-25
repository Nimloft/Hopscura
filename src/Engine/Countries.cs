using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hopscura {

public static class Countries {
 // A country by code or name. Null when there is none.
 public static RegionInfo Of(string name){
  name=(name??"").Trim();
  if(new[]{"UK","U.K.","Britain","Great Britain","England","Scotland","Wales","Northern Ireland"}.Contains(name,StringComparer.OrdinalIgnoreCase))name="GB";
  if(new[]{"USA","United States of America"}.Contains(name,StringComparer.OrdinalIgnoreCase))name="US";
  if(Regex.IsMatch(name,"^[A-Za-z]{2}$")){string code=name.ToUpperInvariant();if(!Known.ContainsKey(code))return null;try{return new RegionInfo(code);}catch(ArgumentException){return null;}}
  foreach(var r in Known.Values)if(new[]{r.EnglishName,r.NativeName,r.DisplayName,r.ThreeLetterISORegionName}.Contains(name,StringComparer.OrdinalIgnoreCase))return r;
  return null;
 }
 static Dictionary<string,RegionInfo> known;
 // .NET makes a region of any two letters, so a code only counts when a culture has it, or when it is one of the few without.
 static Dictionary<string,RegionInfo> Known {get{
  if(known!=null)return known;
  var all=new Dictionary<string,RegionInfo>();
  foreach(var c in CultureInfo.GetCultures(CultureTypes.SpecificCultures))try{var r=new RegionInfo(c.Name);if(Regex.IsMatch(r.TwoLetterISORegionName,"^[A-Z]{2}$") && r.EnglishName.Length>2)all[r.TwoLetterISORegionName]=r;}catch(ArgumentException){}
  return known=all;
 }}
 public static string Name(string code){try{var r=new RegionInfo((code??"").ToUpperInvariant());return r.EnglishName;}catch(ArgumentException){return (code??"").ToUpperInvariant();}}

 // "de, NL" to a set of codes. Throws on anything else.
 public static List<string> Set(string list,string what){
  var set=new List<string>();
  foreach(var c in Regex.Split(list??"","[,; ]+").Where(x=>x!="")){
   string code=c.Trim().ToUpperInvariant();if(code=="UK")code="GB";
   if(!Regex.IsMatch(code,"^[A-Z]{2}$"))throw new Exception(what+" takes two-letter country codes, e.g. DE,NL. '"+c+"' is not one.");
   if(!set.Contains(code))set.Add(code);
  }
  return set;
 }

 // ---- Your own country
 // Older names of time zones, which zone.tab leaves out. The links in tzdata do not help: Iceland's leads to Ivory Coast.
 const string OldZones="AR America/Buenos_Aires America/Catamarca America/Cordoba America/Jujuy America/Mendoza America/Rosario America/Argentina/ComodRivadavia;AS Pacific/Samoa US/Samoa;AU Australia/*;BD Asia/Dacca;BR America/Porto_Acre Brazil/*;BT Asia/Thimbu;CA America/Coral_Harbour America/Montreal America/Nipigon America/Pangnirtung America/Rainy_River America/Thunder_Bay America/Yellowknife Canada/*;CL Chile/*;CN PRC Asia/Chongqing Asia/Chungking Asia/Harbin Asia/Kashgar;CU Cuba;EG Egypt;ER Africa/Asmera;FM Pacific/Ponape Pacific/Truk Pacific/Yap;FO Atlantic/Faeroe;GB GB GB-Eire Europe/Belfast;GL America/Godthab;HK Hongkong;ID Asia/Ujung_Pandang;IE Eire;IL Israel Asia/Tel_Aviv;IN Asia/Calcutta;IR Iran;IS Iceland;JM Jamaica;JP Japan;KI Pacific/Enderbury;KR ROK;LY Libya;MD Europe/Tiraspol;MH Kwajalein;ML Africa/Timbuktu;MM Asia/Rangoon;MN Asia/Choibalsan Asia/Ulan_Bator;MO Asia/Macao;MX America/Ensenada America/Santa_Isabel Mexico/*;NO Atlantic/Jan_Mayen;NP Asia/Katmandu;NZ NZ NZ-CHAT;PL Poland;PT Portugal;SG Singapore;TM Asia/Ashkhabad;TR Turkey Asia/Istanbul;TW ROC;UA Europe/Kiev Europe/Uzhgorod Europe/Zaporozhye;US Navajo America/Atka America/Fort_Wayne America/Indianapolis America/Knox_IN America/Louisville America/Shiprock US/*;VI America/Virgin;VN Asia/Saigon";
 public static string OfZone(string zone,string file="/usr/share/zoneinfo/zone.tab"){
  if(File.Exists(file))foreach(var line in File.ReadLines(file)){var p=line.Split('\t');if(p.Length>=3 && p[2]==zone && Regex.IsMatch(p[0],@"\A[A-Z]{2}\z"))return p[0];}
  string group=zone.Contains('/')?zone.Split('/')[0]+"/*":zone;
  foreach(var row in OldZones.Split(';')){var names=row.Split(' ');if(Array.IndexOf(names,zone,1)>0 || Array.IndexOf(names,group,1)>0)return names[0];}
  return "";
 }
 public static void Forget(){TimeZoneInfo.ClearCachedData();}
 // Windows knows it. Elsewhere it is the country of the time zone. "guessed" is for a time zone without one, such as UTC:
 // then it goes by the language, which must not decide which servers are left out.
 public static string Home(out bool guessed){
  guessed=false;string code=Os.Win?WindowsRegistry.Home():OfZone(TimeZoneInfo.Local.Id);
  if(Of(code)!=null)return code;
  guessed=!Os.Win;
  try{code=RegionInfo.CurrentRegion.TwoLetterISORegionName;}catch(ArgumentException){code="";}
  return Of(code)==null?"":code;
 }
}
}
