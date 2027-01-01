using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// New in 1.8.0: pausing the VPN, choosing a city or server, and moving away from a slow exit.
partial class Desktop {
 void SomeExits(){Catalog();File.WriteAllText(Path.Combine(dir,"catalog","exits.json"),Json.Serialize(new Map{{"exits","nl-ams-wg-006|Amsterdam nl-ams-wg-101|Amsterdam ie-dub-wg-101|Dublin gb-bir-wg-001|Birmingham us-bir-wg-001|Birmingham us-lax-wg-101|Los_Angeles".Split(' ').Select(x=>x.Split('|'))
   .Select(x=>new Map{{"id","mullvad-"+x[0]},{"provider_id",x[0]},{"country_code",x[0].Substring(0,2)},{"city_code",x[0].Substring(3,3)},{"city_name",x[1].Replace('_',' ')}}).ToArray()}}));}
 Map Asked1(){return File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();}
 void Newest(Action<bool,string> want,Action<string> press,Func<string,Button> named){
  string hk="HKEY_CURRENT_USER\\"+HK;
  Func<List<string>> trayNow=()=>{var m=new Forms.ToolStripItemCollection();FillTray(m);return m.OfType<Forms.ToolStripMenuItem>().Select(i=>i.Text).ToList();};
  Action<string> trayPress=n=>{var m=new Forms.ToolStripItemCollection();FillTray(m);var all=m.OfType<Forms.ToolStripMenuItem>();var it=all.Concat(all.SelectMany(x=>x.DropDownItems.OfType<Forms.ToolStripMenuItem>())).FirstOrDefault(x=>x.Text==n);if(it==null)want(false,"Not in the tray: "+n);else it.Click(null,null);Pump();};
  Action<string> find=n=>{var h=Everything().FirstOrDefault(x=>x.Title==n);if(h==null)want(false,"Search does not find "+n);else Safe(h.Go);Pump();};
  Action<string> shortcut=n=>{bool done=false;OnShortcut(IntPtr.Zero,0x0312,(IntPtr)1,IntPtr.Zero,ref done);};
  // ---- Pause
  Fresh(0,0);bool on=S(state,"state")=="connected" && ready && !busy;
  want(Shows(pauseGo)==on,"The pause button: "+Shows(pauseGo));want(trayNow().Contains("Pause the VPN")==on,"Pause in the tray: "+string.Join("|",trayNow()));
  if(on){
   want(Choices(pauseGo)=="Pause the VPN|"+PauseAbout+"|For 5 minutes|For 15 minutes|For 30 minutes|For 1 hour","The pause menu: "+Choices(pauseGo));
   foreach(var go in new Action[]{()=>Pick(pauseGo,"For 15 minutes"),()=>trayPress("For 15 minutes"),()=>find("Pause the VPN for 15 minutes")}){Fresh(0,0);go();var q=Asked1();want(S(q,"action")=="disconnect" && S(q,"minutes")=="15","Pausing asks for "+Json.Serialize(q));requests.Add(Json.Serialize(q));}
  }
  if(scene=="disconnected"){
   Action<string,long> pause=(job,left)=>{Fresh(0,0);state["pausedUntil"]=Now+left;if(job!="")Fake.SetValue(hk,"VpnPause","{\"until\":"+(Now+left)+",\"minutes\":15,\"job\":"+job+"}");picked=false;UpdateOverview();Lay();};
   const string work="{\"action\":\"connect\",\"profile\":\"Work\",\"where\":\"International\",\"privacyMode\":true,\"why\":\"pause\"}",exit1="{\"action\":\"connectExit\",\"exit\":\"mullvad-ie-dub-wg-101\",\"ownRules\":true,\"why\":\"pause\"}";
   pause(work,600000);string at=DateTimeOffset.FromUnixTimeMilliseconds(Num(state,"pausedUntil")).LocalDateTime.ToString("HH:mm");
   want(link.Text=="VPN is paused" && connectionDetail.Text=="Reconnects at "+at && Shows(connectionDetail) && toggleText.Text=="Connect" && toggle.IsEnabled && Shows(pauseGo),"Overview during a pause: "+link.Text+", "+connectionDetail.Text+", "+toggleText.Text);
   want(TrayStatus()=="VPN is paused · Reconnects at "+at && trayNow().Contains("Connect now") && trayNow().Contains(StayOffTitle),"The tray during a pause: "+string.Join("|",trayNow()));
   MiniCard(()=>{},()=>{});UpdateMini();want(miniName.Text=="VPN is paused" && miniInfo.Text=="Reconnects at "+at && miniGo.Content as string=="Connect","The mini window during a pause: "+miniName.Text+", "+miniInfo.Text);miniName=null;
   state["pausedUntil"]=Now-5;UpdateOverview();want(connectionDetail.Text=="Reconnects in a moment","A pause that is over: "+connectionDetail.Text);
   Open(CheckPage);state["pausedUntil"]=Now+600000;UpdateBar();want(barTitle.Text.StartsWith("VPN is paused  ·  Reconnects at ") && barText.Text=="Connect","The bar during a pause: "+barTitle.Text);
   // The route is the one it goes back to.
   pause(exit1,600000);want(exit.Text=="Your earlier exit" && Choices(cityB).StartsWith("Exit server|Your earlier exit|"),"The exit to go back to: "+exit.Text);SomeExits();UpdateOverview();want(exit.Text=="Dublin","The exit to go back to: "+exit.Text);Directory.Delete(Path.Combine(dir,"catalog"),true);cities=null;relayCity.Clear();
   Remember("Travel");pause(work,600000);Fake.SetValue(hk+"\\Profiles","Work","{\"where\":\"Countries\",\"countries\":\"DE\",\"relay\":{\"id\":\"PAR-002\"}}");UpdateOverview();want(relay.Text=="PAR-002" && Choices(cityB).Contains("|In "+CountryName("DE")+"|"),"The route of a pause: "+relay.Text+", "+Choices(cityB));
   // Connect goes back to what was in use, from everywhere.
   foreach(var go in new Action[]{()=>press("Connect"),()=>trayPress("Connect now"),()=>find("Connect"),()=>shortcut("")}){
    pause(work,600000);go();var q=Asked1();want(S(q,"action")=="connect" && S(q,"profile")=="Work" && S(q,"why")=="","Connecting during a pause asks for "+Json.Serialize(q));
    pause(exit1,600000);go();q=Asked1();want(S(q,"action")=="connectExit" && S(q,"exit")=="mullvad-ie-dub-wg-101" && Yes(q,"ownRules") && S(q,"why")=="","Going back to an exit asks for "+Json.Serialize(q));requests.Add(Json.Serialize(q));}
   // Unless another profile was chosen, or it is gone.
   pause(work,600000);Remember("Travel");picked=true;press("Connect");want(S(Asked1(),"profile")=="Travel","A profile chosen during a pause: "+Json.Serialize(Asked1()));picked=false;
   pause(work.Replace("Work","Gone"),600000);Remember("Travel");press("Connect");want(S(Asked1(),"profile")=="Travel","A profile deleted during a pause: "+Json.Serialize(Asked1()));
   pause("",600000);Remember("Travel");press("Connect");want(S(Asked1(),"profile")=="Travel","A pause without a way back: "+Json.Serialize(Asked1()));
   foreach(var go in new Action[]{()=>Pick(pauseGo,StayOffTitle),()=>trayPress(StayOffTitle),()=>find(StayOffTitle)}){pause(work,600000);go();UpdateOverview();want(Value("VpnPause")=="" && !File.Exists(F("request.json")) && link.Text=="VPN is off" && !Shows(pauseGo),"Staying disconnected: "+Value("VpnPause")+" "+link.Text);}
   // Opening the app does not connect before the time, and quitting says what that means.
   foreach(bool paused in new[]{true,false}){Fresh(0,0);state["network"]="Home";if(paused)state["pausedUntil"]=Now+600000;want(StartStep(true,false,false,state)==(paused?"stop":"connect"),"Connecting when Hopscura starts, paused "+paused);
    Fake.Answer=-1;Fake.Log.Clear();want(MayQuit()==!paused && Fake.Log.Any(l=>l.StartsWith("ask Quit during the pause"))==paused,"Quitting, paused "+paused+": "+string.Join("; ",Fake.Log));}
   Fresh(0,0);state["pausedUntil"]=Now+600000;Fake.Answer=0;want(MayQuit(),"Quit does not quit during a pause");Fake.Answer=-1;
   state["state"]="connecting";want(!Paused,"Paused while Obscura connects");
   want(ProblemOf(Parse("{\"state\":\"disconnected\",\"pauseFailed\":true}"),false,"")=="pause","Nobody hears that the pause could not end");
  }
  string[] told=Tell(Parse("{\"k\":\"disconnected\",\"why\":\"app\",\"minutes\":15}")),back=Tell(Parse("{\"k\":\"connected\",\"why\":\"pause\",\"city\":\"Oslo\"}")),slow=Tell(Parse("{\"k\":\"connected\",\"why\":\"slow\",\"city\":\"Oslo\"}"));
  want(told[1]=="Paused for 15 minutes" && Tell(Parse("{\"k\":\"disconnected\"}"))[1]=="Disconnected" && back[2]=="A pause ended" && slow[2]=="The connection stayed slow","The timeline: "+told[1]+", "+back[2]+", "+slow[2]);
  // ---- Cities and servers
  Action lists=SomeExits;
  Func<List<Hit>,string,string> titles=(all,typed)=>string.Join("|",Match(all,typed,100).Select(h=>h.Title));
  Fresh(0,0);if(Directory.Exists(Path.Combine(dir,"catalog")))Directory.Delete(Path.Combine(dir,"catalog"),true);
  want(PlaceHits(true).Count==0 && !Everything().Any(h=>h.Title==PlaceTitle),"Cities without a list");
  lists();var here=PlaceHits(false);
  want(titles(here,"")=="Dublin|Amsterdam|Birmingham|Birmingham|Los Angeles","All cities, by country: "+titles(here,""));
  want(titles(here,"ams")=="Amsterdam|nl-ams-wg-006|nl-ams-wg-101" && titles(here,"nl-ams-wg-1")=="nl-ams-wg-101" && titles(here,"united king")=="Birmingham|gb-bir-wg-001" && titles(here,"los an").StartsWith("Los Angeles"),"Searching: "+titles(here,"ams")+" / "+titles(here,"nl-ams-wg-1")+" / "+titles(here,"united king"));
  want(CityName("us-bir")=="Birmingham ("+CountryName("US")+")" && CityName("nl-ams")=="Amsterdam" && CityName("xx-yyy")=="xx-yyy" && Lands("NL,ie-dub","or")==CountryName("NL")+" or Dublin","The names of cities: "+CityName("us-bir")+", "+Lands("NL,ie-dub","or"));
  TextBox field;var card=SearchCard(h=>{},out field,here);var root=Find<Grid>("Root");card.Width=608;card.VerticalAlignment=VerticalAlignment.Top;Grid.SetColumnSpan(card,9);root.Children.Add(card);field.Text="dublin";Pump();Lay();
  var said=Under(card).OfType<TextBlock>().ToList();Func<string,Point> spot=t=>said.First(x=>x.Text==t).TranslatePoint(new Point(0,0),card);
  want(spot(PlaceTitle).Y<field.TranslatePoint(new Point(0,0),card).Y && spot("Dublin").Y>field.TranslatePoint(new Point(0,0),card).Y+20 && spot("Dublin").X<80,"The list of places is laid out wrong: "+spot(PlaceTitle)+", "+field.TranslatePoint(new Point(0,0),card)+", "+spot("Dublin"));root.Children.Remove(card);
  Fresh(0,0);lists();var whole=Everything();want(whole.Any(h=>h.Title=="Connect to nl-ams-wg-006") && !whole.Any(h=>h.Title=="Connect to ie-dub-wg-101") && Match(whole,"").All(h=>!h.Last) && Match(whole,"nl")[0].Title=="Connect to "+CountryName("NL"),"The search of the app: "+string.Join("|",Match(whole,"nl").Select(h=>h.Title)));
  if(!busy && ready){
   lists();find("Connect to Amsterdam");var q=Asked1();want(S(q,"action")=="connect" && S(q,"cities")=="nl-ams" && S(q,"countries")=="" && goingTo=="Amsterdam","A city asks for "+Json.Serialize(q));requests.Add(Json.Serialize(q));
   Fresh(0,0);Safe(PlaceHits(false).First(h=>h.Title=="nl-ams-wg-101").Go);q=Asked1();want(S(q,"action")=="connectExit" && S(q,"exit")=="mullvad-nl-ams-wg-101","A server asks for "+Json.Serialize(q));
   Fresh(0,0);Safe(()=>Connect("Travel",false,false));want(goingTo=="","The city of before stays: "+goingTo);
  }
  if(scene=="connected" || scene=="disconnected"){Fresh(0,0);lists();Fake.Log.Clear();Pick(cityB,PlaceTitle+"…");want(Fake.Log.Contains("search"),"The exit on Overview does not open the list: "+string.Join("; ",Fake.Log));}
  // In a profile, beside countries or without them.
  foreach(string towns in new[]{"nl-ams","nl-ams,us-bir"})foreach(string lands in new[]{"","DE"}){
   Fresh(1,0);lists();Fake.SetValue(hk+"\\Profiles","Trip","{\"where\":\"Countries\",\"countries\":\""+lands+"\",\"cities\":\""+towns+"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}");
   Open(1);EditProfile("Trip");Lay();want(!editor.Changed(),"A profile with cities opens as changed");editor.Save();var p=Profile("Trip");
   want(S(p,"cities")==towns && S(p,"countries")==lands && RouteLine(p)=="Exits in "+Lands(ExitsOf(p)) && Planned(p)[3]=="In "+Lands(ExitsOf(p),"or"),"A profile with cities after saving: "+Json.Serialize(p)+", "+RouteLine(p));
   var copy=CleanProfile(p);want(copy!=null && S(copy,"cities")==towns,"A backup loses the cities");
  }
  Fresh(1,0);lists();var trip=Profile("Trip");trip["cities"]="nl-ams;x";want(CleanProfile(trip)==null,"A backup with a wrong city");trip["cities"]="";trip["countries"]="";want(CleanProfile(trip)==null,"A backup without a place to exit");
  Open(1);EditProfile("",4);Lay();Under(content).OfType<TextBox>().First().Text="Town";string no="";try{editor.Save();}catch(Exception e){no=e.Message;}want(no=="Choose at least one country or city.","Without a place: "+no);
  var box=Under(content).OfType<TextBox>().First(t=>(AutomationProperties.GetName(t)??"").StartsWith("Or in one of these cities"));box.Text="Birmingham";no="";try{editor.Save();}catch(Exception e){no=e.Message;}want(no.Contains("Choose a city from the list"),"A name in two countries: "+no);
  box.Text="amsterdam";editor.Save();want(S(Profile("Town"),"cities")=="nl-ams","A typed city: "+Json.Serialize(Profile("Town")));editor=null;
  // Another route leaves no cities behind.
  Open(1);EditProfile("Town");Under(content).OfType<ComboBox>().First(c=>AutomationProperties.GetName(c)=="Route").SelectedIndex=2;editor.Save();want(S(Profile("Town"),"cities")=="","Cities stay with another route");editor=null;
  var rows=new List<string[]>{new[]{"NL","M247","","nl-ams"},new[]{"NL","xtom","","nl-rtm"}};want(HostGap(rows,new[]{"nl-ams"},"M247").StartsWith("Amsterdam only has exits at M247") && HostGap(rows,new[]{"NL"},"M247")=="" && HostGap(rows,new[]{"nl-ams","NL"},"M247").Contains("other choices"),"A company in the only city: "+HostGap(rows,new[]{"nl-ams"},"M247"));
  Directory.Delete(Path.Combine(dir,"catalog"),true);cities=null;relayCity.Clear();Fake.SetValue(hk+"\\Profiles","Trip","");
  // ---- Slow
  Func<CheckBox> move=()=>Under(content).OfType<CheckBox>().FirstOrDefault(c=>SlowTitle.Equals(c.Content) && Shows(c));
  Fresh(AutoPage,0);want(move()!=null && move().IsChecked==false,"Moving away from a slow exit is not off at first");if(move()!=null){move().IsChecked=true;Pump();want(Value("SlowSwitch")=="1","Moving away from a slow exit is not saved");move().IsChecked=false;Pump();want(Value("SlowSwitch")=="0","It cannot be turned off");}
  want(Switches.Contains("SlowSwitch") && Everything().Any(h=>h.Title==SlowTitle),"Moving away from a slow exit is not in backups or search");editor=null;Fake.Answer=-1;
 }
}
