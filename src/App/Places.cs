using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

// What the person keeps about exits: favourites, which are a server or a whole city and can have a name, servers never to use again,
// and looking for an exit that loads a certain site.
partial class Desktop {
 const int MostFavourites=12,MostBlocked=50,LongestName=30;
 const string ServerPattern=@"\A[a-z0-9][a-z0-9-]{2,63}\z",NeverTitle="Servers you never use",NeverDo="Never use this server",SiteFind="Find an exit that works";

 // ---- Favourites. Both kinds are in one list, in the order they were added.
 static bool IsCity(Map f){return S(f,"kind")=="city";}
 static List<Map> FavouritesIn(string raw){
  return Rows(raw).Where(f=>Regex.IsMatch(S(f,"id"),IsCity(f)?CityPattern:ServerPattern)).Select(f=>{
   var row=new Map{{"id",S(f,"id")}};if(IsCity(f))row["kind"]="city";
   foreach(var k in new[]{"server","city","country"}){var v=S(f,k);if(k!="server" || !IsCity(f))row[k]=v.Length>60?v.Substring(0,60):v;}
   if(GoodName(S(f,"name")))row["name"]=S(f,"name");return row;}).ToList();
 }
 static List<Map> Favourites(){return FavouritesIn(Value("Favourites"));}
 static bool GoodName(string name){return name!="" && name.Length<=LongestName && name==name.Trim() && !name.Any(char.IsControl);}
 // The city of a server, as in the list of cities. The list may not be there yet, but the server's own name says it too.
 static string CityKey(string id,string server){
  var x=ExitServers().FirstOrDefault(e=>e.Id==id);if(x!=null)return x.Key;
  var m=Regex.Match(server,@"\A([a-z]{2}-[a-z0-9]{1,8})-");return m.Success?m.Groups[1].Value:"";
 }
 string CityNow(){return S(state,"state")=="connected"?CityKey(S(state,"exit"),S(state,"server")):"";}
 // A city is in use when one of its servers is, unless that server is a favourite itself.
 bool FavouriteNow(Map f,List<Map> all){
  string now=S(state,"state")=="connected"?S(state,"exit"):"";if(now=="")return false;
  return IsCity(f)?S(f,"id")==CityNow() && !all.Any(x=>S(x,"id")==now):S(f,"id")==now;
 }
 static string FavouriteDetail(Map f){return IsCity(f)?"Any server in "+S(f,"city"):S(f,"server");}
 // Two in one city that have no name: the number tells their servers apart.
 static string FavouriteTitle(Map f,List<Map> all){
  if(S(f,"name")!="")return S(f,"name");
  var number=Regex.Match(S(f,"server"),"[0-9]+$");
  return S(f,"city")+(number.Success && all.Count(x=>S(x,"name")=="" && S(x,"city")==S(f,"city") && S(x,"country")==S(f,"country"))>1?"  ·  "+number.Value:"");
 }
 void AddFavourite(Map f){
  var rows=Favourites();if(rows.Any(x=>S(x,"id")==S(f,"id")))return;
  if(rows.Count>=MostFavourites)throw new Exception("You can keep "+MostFavourites+" favourites. Remove one first.");
  rows.Add(f);Save("Favourites",rows);removed=null;if(page==0)UpdateFavourites();
 }
 Map ServerHere(){return new Map{{"id",S(state,"exit")},{"server",S(state,"server")},{"city",S(state,"city")},{"country",S(state,"country")}};}
 Map CityHere(){return new Map{{"id",CityNow()},{"kind","city"},{"city",S(state,"city")},{"country",S(state,"country")}};}
 static bool Kept(string id){return Favourites().Any(f=>S(f,"id")==id);}
 void AddMenu(){
  string here=S(state,"exit");if(here=="")return;
  var does=new List<Act>();
  if(!Kept(here))does.Add(new Act("This server",()=>AddFavourite(ServerHere()),"Always connects to "+S(state,"server")+"."));
  if(CityNow()!="" && !Kept(CityNow()))does.Add(new Act("Any server in "+S(state,"city"),()=>AddFavourite(CityHere()),"Connects to a fast server there each time."));
  Pop(addFavourite,new[]{"Add to favourites"},does.ToArray());
 }
 void RenameFavourite(Map f){
  string typed=AskText("Name for "+(IsCity(f)?S(f,"city"):S(f,"server")),"Up to "+LongestName+" characters, such as Streaming. Leave it empty to go by the city.",S(f,"name"),"Save",t=>{if(t!="" && !GoodName(t))throw new Exception("Use up to "+LongestName+" characters.");});
  if(typed==null)return;
  var rows=Favourites();var row=rows.FirstOrDefault(x=>S(x,"id")==S(f,"id"));if(row==null)return;
  if(typed=="")row.Remove("name");else row["name"]=typed;
  Save("Favourites",rows);if(page==0)UpdateFavourites();UpdateTray();
 }

 // ---- Servers never to use again. The engine leaves them out everywhere (Never in src/Engine/Connect.cs).
 static List<Map> BlockedIn(string raw){
  return Rows(raw).Where(f=>Regex.IsMatch(S(f,"id"),ServerPattern)).GroupBy(f=>S(f,"id")).Select(g=>g.First()).Take(MostBlocked).Select(f=>{
   var row=new Map{{"id",S(f,"id")}};foreach(var k in new[]{"server","city","country"}){var v=S(f,k);row[k]=v.Length>60?v.Substring(0,60):v;}return row;}).ToList();
 }
 static List<Map> Blocked(){return BlockedIn(Value("BlockedExits"));}
 void NeverUse(Map f){
  bool here=S(state,"state")=="connected" && S(state,"exit")==S(f,"id");if(here)MustBeFree();
  var rows=Blocked();if(rows.Any(x=>S(x,"id")==S(f,"id")))return;
  if(rows.Count>=MostBlocked)throw new Exception("You can block "+MostBlocked+" servers. Use one again first, under Profiles.");
  if(!Ask("Never use "+S(f,"server")+"? Hopscura skips it from now on, also for profiles, schedules and Stream Deck. Obscura's own app can still choose it. You can use it again under Profiles."
   +(here?" You are connected to it, so Hopscura moves to another exit now.":""),"Never use"))return;
  var row=new Map(f);row.Remove("name");row.Remove("kind");rows.Add(row);Save("BlockedExits",rows);
  var kept=Favourites();if(kept.RemoveAll(x=>S(x,"id")==S(f,"id"))>0)Save("Favourites",kept);removed=null;
  Note(S(f,"server")+" is never used again.");if(page==0)UpdateFavourites();
  // One the person chose for its city stays in the city, if that has another server.
  if(here){var made=Parse(Value("ActiveProfile"));if(S(made,"exit")==S(f,"id") && Yes(made,"chosen"))SwitchCity(true);else NewExit();}
 }
 static void UseAgain(string id){var rows=Blocked();rows.RemoveAll(x=>S(x,"id")==id);Save("BlockedExits",rows);}
 void NeverCard(){
  var rows=Blocked();if(rows.Count==0)return;
  var box=Box(content);((Border)box.Parent).Margin=new Thickness(0,14,0,0);Title(box,box,NeverTitle,"Hopscura never connects to these, whatever asks for it. After a pause that began on one, it takes another server in the same country. Obscura's own app does not know this list.");
  foreach(var item in rows){
   var x=item;var buttons=Entry(box,S(x,"server"),S(x,"city")+(S(x,"country")==""?"":", "+CountryName(S(x,"country"))));
   Named(WordOnly(Btn(buttons,"Use again",()=>{UseAgain(S(x,"id"));Open(1);Note(S(x,"server")+" can be used again.");})),"Use "+S(x,"server")+" again");
  }
 }
 // Every way to a favourite or a chosen server comes through here.
 void ConnectExit(Map f){
  if(IsCity(f)){ConnectCity(S(f,"id"),S(f,"city"));return;}
  if(Blocked().Any(x=>S(x,"id")==S(f,"id"))){
   MustBeFree();if(!Ask("Use "+S(f,"server",Regex.Replace(S(f,"id"),"^mullvad-",""))+" again? You chose never to use it.","Use again"))return;UseAgain(S(f,"id"));
  }
  Send(new Map{{"action","connectExit"},{"exit",S(f,"id")}},S(f,"city"));
 }

 // ---- An exit that loads a site. The engine tries them (FindExit in src/Engine/Connect.cs).
 string siteAsked="";
 void FindSite(string host){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  MustBeFree();
  if(!Ask("Try other exits for "+host+"? Hopscura connects to up to five others within your profile and keeps the first that loads it. If none does, you go back to this one. Each try drops the connection for a few seconds.","Try other exits"))return;
  Send(new Map{{"action","site"},{"host",host}});siteAsked=host;
 }
 void SiteDone(Map st){
  string stage=S(st,"stage");if(siteAsked=="" || (stage!="connected" && stage!="error" && stage!="cancelled" && stage!="disconnected"))return;
  string host=siteAsked;siteAsked="";if(stage!="connected" || !Yes(st,"site") || siteRows==null || page!=CheckPage)return;
  siteRows.Children.Clear();Gap(siteRows,4);
  ShowAll(siteRows,new[]{Yes(st,"stayed")?Found("ok",host+" loads through the exit you have","If your browser still shows a problem, try a private window or turn off its extensions for the site.")
   :Found("ok",host+" loads through "+S(st,"city"),"You are connected to "+S(st,"server")+" now. Keep it under Favourites if you need it again.")});
 }
}
