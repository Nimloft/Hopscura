using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

public sealed class HourScore {public double Ms;public bool Busy;}
// What the computer remembers: a summary per day, and how each exit does at different times of day. Nothing here leaves it.
// Time counts only while Hopscura is watching.
public sealed class Ledger {
 const int DayLimit=35,HourLimit=240;
 public sealed class Day {public string D;public double Up,Off,Ms;public int Drops,N,Fail;public Dictionary<string,double> Exits=new Dictionary<string,double>();}
 public sealed class Reading {public string Exit;public int Part;public double? Ms;}
 public Day Today;public DateTime? Seen;public string Last="";public DateTime Saved=DateTime.MinValue;public readonly List<Reading> Readings=new List<Reading>();
 readonly Values user;public Ledger(Values user){this.user=user;}
 public static int Part(DateTime at){return at.Hour/4;}
 static string Text(DateTime d){return d.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);}
 static double Whole(double d){return Math.Round(d);}

 // Once per look. "expected": a Hopscura job is changing the connection, so losing it is not a drop.
 public void Moment(DateTime now,string state,string server,bool expected){
  double passed=Seen==null?0:(now-Seen.Value).TotalSeconds;Seen=now;
  if(Today!=null && Today.D!=Text(now))Save(now);
  if(Today==null)Today=new Day{D=Text(now)};
  // A long gap means the computer slept. Nobody knows what happened then.
  if(passed>0 && passed<=30){
   if(state=="connected"){Today.Up+=passed;if(server!=""){double had;Today.Exits.TryGetValue(server,out had);Today.Exits[server]=had+passed;}}
   else if(state!="")Today.Off+=passed;
   // Obscura says "connecting" while it retries by itself, and "disconnected" when someone asked for it.
   if(Last=="connected" && state=="connecting" && !expected)Today.Drops++;
  }
  Last=state;
 }
 public void Add(string server,double? ms,DateTime now){
  if(Today==null)Today=new Day{D=Text(now)};
  if(ms==null)Today.Fail++;else{Today.Ms+=ms.Value;Today.N++;}
  if(server!="")Readings.Add(new Reading{Exit=server,Part=Part(now),Ms=ms});
 }
 public static List<JsonObject> MergeDay(List<JsonObject> days,Day add){
  var rows=days.Where(d=>Regex.IsMatch(d.S("d"),@"\A\d{4}-\d\d-\d\d\z")).ToList();var old=rows.FirstOrDefault(d=>d.S("d")==add.D);
  var exits=new JsonObject();if(old.O("exits")!=null)foreach(var e in old.O("exits"))exits[e.Key]=old.O("exits").N(e.Key)??0;
  foreach(var e in add.Exits)exits[e.Key]=Whole((exits.N(e.Key)??0)+e.Value);
  Func<string,double,double> sum=(k,v)=>Whole((old.N(k)??0)+v);
  var row=Js.Make(("d",add.D),("up",sum("up",add.Up)),("off",sum("off",add.Off)),("drops",sum("drops",add.Drops)),("ms",sum("ms",add.Ms)),("n",sum("n",add.N)),("fail",sum("fail",add.Fail)),("exits",exits));
  return new[]{row}.Concat(rows.Where(d=>d.S("d")!=add.D)).OrderByDescending(d=>d.S("d"),StringComparer.Ordinal).Take(DayLimit).ToList();
 }
 // A running average per exit and four-hour block. Old readings fade once there are 200.
 public static List<JsonObject> MergeHours(List<JsonObject> hours,IEnumerable<Reading> add,string today){
  var table=new Dictionary<string,JsonObject>();
  foreach(var h in hours)if(Regex.IsMatch(h.S("x"),@"\A[a-z0-9-]{3,64}\z") && Regex.IsMatch(h.S("b"),@"\A[0-5]\z"))table[h.S("x")+"|"+h.S("b")]=Js.Make(("x",h.S("x")),("b",(int)h.L("b")),("n",(int)h.L("n")),("ms",h.N("ms")??0),("f",(int)h.L("f")),("t",h.S("t")));
  foreach(var s in add){
   string k=s.Exit+"|"+s.Part;JsonObject h;if(!table.TryGetValue(k,out h))table[k]=h=Js.Make(("x",s.Exit),("b",s.Part),("n",0),("ms",0.0),("f",0),("t",today));
   h["t"]=today;if(s.Ms==null)h["f"]=(int)h.L("f")+1;else{int n=(int)Math.Min(200,h.L("n")+1);double ms=h.N("ms")??0;h["n"]=n;h["ms"]=Math.Round(ms+(s.Ms.Value-ms)/n,2);}
  }
  return table.Values.OrderByDescending(h=>h.S("t"),StringComparer.Ordinal).ThenByDescending(h=>h.L("n")).Take(HourLimit).ToList();
 }
 public void Save(DateTime now){
  if(Today!=null && Today.Up+Today.Off+Today.N+Today.Fail>0)user.Set("Days",Js.Of(MergeDay(user.Rows("Days"),Today)));
  Today=null;                                            // Added to the day now, so not again if the next one cannot be saved.
  if(Readings.Count>0){user.Set("ExitHours",Js.Of(MergeHours(user.Rows("ExitHours"),Readings,Text(now))));Readings.Clear();}
  Saved=now;
 }
 // Exit server to what is known about this part of the day. Needs five minutes of readings from the last 30 days.
 // "Busy" means clearly slower now than the same exit usually is.
 public static Dictionary<string,HourScore> Scores(List<JsonObject> hours,DateTime now){
  int part=Part(now);string since=Text(now.AddDays(-30));var scores=new Dictionary<string,HourScore>(StringComparer.OrdinalIgnoreCase);
  foreach(var g in hours.Where(h=>h.L("n")>=15 && string.CompareOrdinal(h.S("t"),since)>=0).GroupBy(h=>h.S("x"),StringComparer.OrdinalIgnoreCase)){
   var here=g.FirstOrDefault(h=>h.L("b")==part);if(here==null)continue;
   var rest=g.Where(h=>h.L("b")!=part).ToList();double ms=here.N("ms")??0;double? usual=rest.Count==0?(double?)null:rest.Sum(h=>h.L("n")*(h.N("ms")??0))/rest.Sum(h=>h.L("n"));
   scores[g.Key]=new HourScore{Ms=ms,Busy=usual!=null && ms>1.3*usual+10};
  }
  return scores;
 }
}
}
