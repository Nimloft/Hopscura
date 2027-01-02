using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// New in 1.8.0: pausing the VPN, choosing a city or server, and moving away from a slow exit.
partial class Desktop {
 // The rest of 1.8.0: pauses of any length, trusted networks, Wi-Fi that wants a sign-in, servers never to use, sites, favourites, keys and updates.
 void Ten(Action<bool,string> want,Action<string> press,Func<string,Button> named){
  string hk="HKEY_CURRENT_USER\\"+HK;bool on,off=scene=="disconnected";string signed=Os.Win?"start redirect":"start xdg-open",site=Os.Win?"start latest":"start xdg-open";Fresh(0,0);on=S(state,"state")=="connected" && ready && !busy;
  Func<Forms.ToolStripItemCollection> trayNow=()=>{var m=new Forms.ToolStripItemCollection();FillTray(m);return m;};
  Action<string> trayPress=n=>{var all=trayNow().OfType<Forms.ToolStripMenuItem>();var it=all.Concat(all.SelectMany(x=>x.DropDownItems.OfType<Forms.ToolStripMenuItem>())).FirstOrDefault(x=>x.Text==n);if(it==null)want(false,"Not in the tray: "+n);else it.Click(null,null);Pump();};
  Action<string> find=n=>{var h=Everything().FirstOrDefault(x=>x.Title==n);if(h==null)want(false,"Search does not find "+n);else Safe(h.Go);Pump();};
  Func<int,bool> shortcut=n=>{bool done=false;OnShortcut(IntPtr.Zero,0x0312,(IntPtr)n,IntPtr.Zero,ref done);Pump();return done;};
  Action<Map> sent=q=>requests.Add(Json.Serialize(q));
  // ---- Lengths
  foreach(var (t,m) in new[]{("45",45),("45 min",45),("2h",120),("1:30",90),("1h 30m",90),("1.5 hours",90),("1,5h",90),("1 hour",60),("24h",1440),("1440",1440),("0:05",5),("2 hours 5 minutes",125)}){int got=0;try{got=PauseLength(t);}catch(Exception){}want(got==m,"A pause of "+t+": "+got);}
  foreach(var t in new[]{"","0","1441","25h","-5","x","1:75","1:3","h","5 days","0h","1:30h","99999999999"}){string no="";try{PauseLength(t);}catch(Exception e){no=e.GetType()==typeof(Exception)?e.Message:e.GetType().Name;}want(no==PauseSays,"A pause of '"+t+"': "+no);}
  foreach(var (m,t) in new[]{(1,"1 minute"),(5,"5 minutes"),(60,"1 hour"),(90,"1 hour 30 minutes"),(121,"2 hours 1 minute"),(1440,"24 hours")})want(PauseTime(m)==t,m+" is "+PauseTime(m));
  if(on){
   foreach(var go in new Action[]{()=>Pick(pauseGo,OwnTitle),()=>trayPress(OwnTitle),()=>find("Pause the VPN for another length")}){Fresh(0,0);Fake.Typed="1:30";go();want(S(Asked1(),"action")=="disconnect" && S(Asked1(),"minutes")=="90","A length of your own: "+Json.Serialize(Asked1()));sent(Asked1());Fresh(0,0);Fake.Typed="x";go();want(!File.Exists(F("request.json")),"Took a wrong length");Fake.Typed=null;go();want(!File.Exists(F("request.json")),"Cancel pauses");}
   Fresh(0,0);shortcut(6);want(S(Asked1(),"minutes")=="15","The shortcut for a pause: "+Json.Serialize(Asked1()));
  }
  want(ShortcutIds.Length==ShortcutNames.Length,"Shortcuts without a name");
  if(off){
   Action<long,bool> pause=(left,sign)=>{Fresh(0,0);state["pausedUntil"]=Now+left;Fake.SetValue(hk,"VpnPause","{\"until\":"+(Now+left)+",\"minutes\":15"+(sign?",\"signin\":true":"")+",\"job\":{\"action\":\"connect\",\"profile\":\"Work\",\"why\":\"pause\"}}");UpdateOverview();Lay();};
   foreach(var go in new Action[]{()=>Pick(pauseGo,AddTitle),()=>trayPress(AddTitle),()=>find(AddTitle)}){pause(600000,false);long was=PausedTill;go();var x=Parse(Value("VpnPause"));want(PausedTill==was+900000 && Num(x,"until")==was+900000 && S(Val(x,"job") as Map,"profile")=="Work" && !File.Exists(F("request.json")),"15 minutes more: "+Value("VpnPause"));}
   pause(600000,false);state["pausedUntil"]=Now-5;Fake.SetValue(hk,"VpnPause","{\"until\":"+(Now-5)+"}");string no="";try{PauseLonger();}catch(Exception e){no=e.Message;}want(no=="The pause is over.","More of a pause that is over: "+no);
   pause(86000000,false);no="";try{PauseLonger();}catch(Exception e){no=e.Message;}want(no.Contains("24 hours"),"More than a day: "+no);
   pause(600000,false);shortcut(6);want(S(Asked1(),"profile")=="Work","The shortcut during a pause: "+Json.Serialize(Asked1()));
   // A minute before the end, once, and not for a pause that is a minute long to begin with.
   Func<int> told=()=>Fake.Log.Count(t=>t.StartsWith("tip The VPN comes back"));
   {pause(61000,false);Fake.Log.Clear();pauseLong=0;PauseSoon();want(told()==0,"Told too early");state["pausedUntil"]=PausedTill-2000;pauseLong=PausedTill;PauseSoon();PauseSoon();want(told()==1,"Told "+told()+" times that the pause ends");pause(50000,false);pauseLong=0;PauseSoon();want(told()==0,"Told at the start of a short pause");}
   // ---- Signing in
   pause(600000,true);want(connectionDetail.Text.StartsWith("Reconnects once you have signed in, or at ") && Choices(pauseGo).Contains("Open the sign-in page"),"A pause to sign in: "+connectionDetail.Text);Fake.Log.Clear();Pick(pauseGo,"Open the sign-in page");want(Fake.Log.Contains(signed),"The page again: "+string.Join("; ",Fake.Log));
   foreach(var word in new[]{"yes","maybe"}){
    Fresh(0,0);state["signIn"]=word;state["network"]="Hotel";UpdateOverview();Lay();want(Shows(signCard) && signText.Text==SignText() && trayNow().OfType<Forms.ToolStripMenuItem>().Any(i=>i.Text==SignTitle+"…"),"No offer to sign in");
    foreach(var go in new Action[]{()=>press("Sign in"),()=>trayPress(SignTitle+"…"),()=>find(SignTitle)}){Fake.Log.Clear();go();want(Fake.Log.Contains(signed) && !File.Exists(F("request.json")),"Signing in while the VPN is off: "+string.Join("; ",Fake.Log));}
    // While Obscura still tries, it pauses first, and the page opens after that.
    state["state"]="connecting";UpdateOverview();Lay();Fake.Log.Clear();press("Sign in");var q=Asked1();want(S(q,"action")=="disconnect" && S(q,"minutes")=="10" && Yes(q,"signin") && !Fake.Log.Contains(signed),"Signing in while Obscura tries: "+Json.Serialize(q));sent(q);
    SignOpen(Parse("{\"stage\":\"start\"}"));want(!Fake.Log.Contains(signed),"Opened too early");SignOpen(Parse("{\"stage\":\"disconnected\"}"));SignOpen(Parse("{\"stage\":\"disconnected\"}"));want(Fake.Log.Count(l=>l==signed)==1,"The page opens "+Fake.Log.Count(l=>l==signed)+" times");
    Fresh(0,0);state["signIn"]=word;state["network"]="Hotel";UpdateOverview();Lay();press("Not now");want(!Shows(signCard),"Not now does nothing");state["network"]="Cafe";UpdateOverview();want(Shows(signCard),"Not now counts for every network");signHidden="";
   }
   Fresh(0,0);UpdateOverview();want(!Shows(signCard),"Offers a sign-in without a reason");
   // One notification for each network, and none when they are off. The same for a trusted network.
   Save("Notifications",1);Fake.Log.Clear();signTold="";state["signIn"]="yes";state["network"]="Hotel";SignTell();SignTell();state["network"]="Cafe";SignTell();want(Fake.Log.Count(l=>l=="tip "+SignTitle)==2,"Sign-in notifications: "+string.Join("; ",Fake.Log));
   Fake.Log.Clear();toldAt=-1;state["told"]="trusted";state["toldAt"]=Now-90000;TellDone();want(Fake.Log.Count==0,"Tells what is from before this start");state["toldAt"]=Now;TellDone();TellDone();want(Fake.Log.Count==1,"Told "+Fake.Log.Count+" times");
   Save("Notifications",0);Fake.Log.Clear();signTold="";state["toldAt"]=Now+1;TellDone();SignTell();want(Fake.Log.Count==0,"Notifications are off: "+string.Join("; ",Fake.Log));
  }
  // ---- Trusted networks
  Func<string,CheckBox> box=t=>Under(content).OfType<CheckBox>().FirstOrDefault(c=>t.Equals(c.Content) && Shows(c));
  Fresh(2,0);want(box(TrustOffTitle)?.IsChecked==false,"Disconnecting on trusted networks is not off at first");
  if(box(TrustOffTitle)!=null){
   Fake.SetValue(hk,"NetworkSeen","Cafe");Fake.Answer=-1;box(TrustOffTitle).IsChecked=true;Pump();want(Value("TrustedOff")!="1","Turned on without an answer");
   Fresh(2,0);Fake.SetValue(hk,"NetworkSeen","Cafe");Fake.Answer=0;Fake.Log.Clear();box(TrustOffTitle).IsChecked=true;Pump();want(Value("TrustedOff")=="1" && Value("NetworkSeen")=="" && Fake.Log.Any(l=>l.Contains("copy a name")),"Turning it on: "+Value("TrustedOff")+" "+Value("NetworkSeen")+" "+string.Join("; ",Fake.Log));
   box(TrustOffTitle).IsChecked=false;Pump();want(Value("TrustedOff")=="0","Turning it off");Fake.Answer=-1;
  }
  want(Switches.Contains("TrustedOff") && Everything().Any(h=>h.Title==TrustOffTitle),"Not in backups or search");want(Tell(Parse("{\"k\":\"disconnected\",\"why\":\"trusted\"}"))[2]=="This PC joined a network you trust","The timeline of a trusted network");
  // ---- Schedules
  string plan(string more)=>"[{\"id\":\"a1\",\"time\":\"08:30\",\"days\":\"1111111\","+more+"}]";
  foreach(var (k,more,line,next) in new[]{(2,"\"kind\":\"disconnect\"","Disconnect","Disconnects"),(3,"\"kind\":\"pause\",\"minutes\":90","Pause for 1 hour 30 minutes","Pauses ")}){
   var kept=SchedulesIn(plan(more));want(kept.Count==1 && S(kept[0],"minutes")==(k==3?"90":""),"A schedule is lost: "+Json.Serialize(kept));Fresh(AutoPage,0);Fake.SetValue(hk,"Schedules",plan(more));Open(AutoPage);Lay();
   want(Under(content).OfType<TextBlock>().Any(x=>(x.Text??"").Contains(line)) && NextRun(SchedulesIn(Value("Schedules")),DateTime.Now).StartsWith(next),"The list of schedules: "+NextRun(SchedulesIn(Value("Schedules")),DateTime.Now));
   press("Add to schedule");var what=Under(content).OfType<ComboBox>().First(c=>AutomationProperties.GetName(c)=="Scheduled action");what.SelectedIndex=k;Pump();Lay();var field=Under(content).OfType<TextBox>().First(t=>AutomationProperties.GetName(t)=="Length of the pause");want(Shows(field)==(k==3),"The length shows at "+k);
   if(k==3)field.Text="2h";press("Save schedule");kept=SchedulesIn(Value("Schedules"));want(kept.Count==2 && S(kept[1],"kind")==ScheduleKinds[k] && S(kept[1],"minutes")==(k==3?"120":""),"Adding a schedule: "+Value("Schedules")+" "+notice.Text);
  }
  foreach(var bad in new[]{"\"kind\":\"pause\"","\"kind\":\"pause\",\"minutes\":0","\"kind\":\"pause\",\"minutes\":1441","\"kind\":\"other\""})want(SchedulesIn(plan(bad)).Count==0,"Took a schedule with "+bad);
  editor=null;
  // ---- Servers never to use, and an exit for a site
  if(on){
   Fresh(0,0);Fake.Answer=-1;Pick(cityB,NeverDo);want(Blocked().Count==0 && !File.Exists(F("request.json")),"Blocked without an answer");
   Fake.Answer=0;foreach(var go in new Action[]{()=>Pick(cityB,NeverDo),()=>find(NeverDo)}){Fresh(0,0);go();var q=Asked1();want(Blocked().Count==1 && S(Blocked()[0],"id")=="mullvad-nl-ams-wg-006" && S(q,"action")=="connect" && Yes(q,"newExit"),"Blocking the exit in use: "+Value("BlockedExits")+" "+Json.Serialize(q));}
   Fresh(0,0);Fake.SetValue(hk,"ActiveProfile","{\"exit\":\"mullvad-nl-ams-wg-006\",\"profile\":\"\",\"chosen\":true}");Pick(cityB,NeverDo);want(Yes(Asked1(),"sameCity") && Yes(Asked1(),"leave"),"One chosen for its city moves elsewhere: "+Json.Serialize(Asked1()));
   Fresh(0,0);Pick(Under(favouriteList).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="More for ie-dub-wg-101"),NeverDo);want(Blocked().Count==1 && Favourites().Count==0 && !File.Exists(F("request.json")),"Blocking a favourite: "+Value("BlockedExits"));
   // Asking for one anyway.
   var dub=new Map{{"id","mullvad-ie-dub-wg-101"},{"server","ie-dub-wg-101"},{"city","Dublin"}};Fake.Answer=-1;Safe(()=>ConnectExit(dub));want(!File.Exists(F("request.json")) && Blocked().Count==1,"Connected to a blocked server");Fake.Answer=0;Safe(()=>ConnectExit(dub));want(S(Asked1(),"exit")=="mullvad-ie-dub-wg-101" && Blocked().Count==0,"Using it again");
   Fresh(CheckPage,0);Fake.Log.Clear();Fake.Answer=-1;Safe(()=>FindSite("example.org"));want(!File.Exists(F("request.json")),"Tries exits without an answer");Fake.Answer=0;Safe(()=>FindSite("example.org"));want(S(Asked1(),"action")=="site" && S(Asked1(),"host")=="example.org","Trying exits for a site: "+Json.Serialize(Asked1()));sent(Asked1());
   foreach(bool stayed in new[]{true,false}){siteAsked="example.org";SiteDone(Parse("{\"stage\":\"connected\",\"site\":true,\"stayed\":"+(stayed?"true":"false")+",\"city\":\"Oslo\",\"server\":\"no-osl-1\"}"));Lay();want(Under(siteRows).OfType<TextBlock>().Any(x=>(x.Text??"").Contains(stayed?"through the exit you have":"through Oslo")) && siteAsked=="","What it found, stayed "+stayed);}
  }
  Fresh(1,0);want(!Under(content).OfType<TextBlock>().Any(x=>x.Text==NeverTitle),"A list without servers");Fake.SetValue(hk,"BlockedExits","[{\"id\":\"mullvad-ie-dub-wg-101\",\"server\":\"ie-dub-wg-101\",\"city\":\"Dublin\",\"country\":\"IE\"},{\"id\":\"../x\"}]");Open(1);Lay();
  want(Under(content).OfType<TextBlock>().Any(x=>x.Text==NeverTitle) && Everything().Any(h=>h.Title==NeverTitle),"The list of blocked servers");press("Use again");want(Blocked().Count==0 && !Under(content).OfType<TextBlock>().Any(x=>x.Text==NeverTitle),"Use again");
  // ---- Favourite cities and names
  const string ams="{\"id\":\"nl-ams\",\"kind\":\"city\",\"city\":\"Amsterdam\",\"country\":\"NL\"}",six="{\"id\":\"mullvad-nl-ams-wg-006\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\",\"country\":\"NL\"}";
  Action<string> favs=j=>{Fresh(0,0);Fake.SetValue(hk,"Favourites",j);Open(0);Lay();};
  if(on){
   Fresh(0,0);Pick(addFavourite,"Any server in Amsterdam");want(Favourites().Any(f=>IsCity(f) && S(f,"id")=="nl-ams") && Choices(addFavourite)=="Add to favourites|This server","Adding a city: "+Value("Favourites"));Pick(addFavourite,"This server");want(!Shows(addFavourite) && Favourites().Count==3,"Both were added, and it still offers them");
   favs("["+ams+"]");want(FavouriteNow(Favourites()[0],Favourites()),"The city in use does not say so");favs("["+ams+","+six+"]");want(Favourites().Count(f=>FavouriteNow(f,Favourites()))==1 && FavouriteTitle(Favourites()[1],Favourites())!=FavouriteTitle(Favourites()[0],Favourites()),"Two rows in one city");
  }
  if(ready && !busy){
   favs("["+ams.Replace("\"country\"","\"name\":\"Streaming\",\"country\"").Replace("nl-ams","ie-dub")+"]");foreach(var go in new Action[]{()=>ConnectExit(Favourites()[0]),()=>find("Connect to Streaming"),()=>trayPress("Streaming  ·  Amsterdam")}){if(File.Exists(F("request.json")))File.Delete(F("request.json"));busy=false;Safe(go);want(S(Asked1(),"action")=="connect" && S(Asked1(),"cities")=="ie-dub","A favourite city asks for "+Json.Serialize(Asked1()));Fresh(0,0);Fake.SetValue(hk,"Favourites","["+ams.Replace("\"country\"","\"name\":\"Streaming\",\"country\"").Replace("nl-ams","ie-dub")+"]");}
  }
  favs("["+ams+"]");Func<Button> dots=()=>Under(favouriteList).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="More for Amsterdam");
  want(Choices(dots())==(S(state,"state")=="connected"?"You are connected to this city.|":"")+CountryName("NL")+"|Any server in Amsterdam|Rename…|Remove from favourites","The menu of a city: "+Choices(dots()));
  foreach(var (t,w) in new[]{("Streaming","Streaming"),(null,"Streaming"),(new string('x',31),"Streaming"),("","")}){Fake.Typed=t;Pick(dots(),"Rename…");Lay();want(S(Favourites()[0],"name")==w && Under(favouriteList).OfType<TextBlock>().Any(x=>x.Text==(w==""?"Amsterdam":w)),"Renaming to '"+t+"': "+Value("Favourites"));}Fake.Typed=null;
  // ---- All of it in a backup, and nothing odd from one.
  Fresh(0,0);Fake.SetValue(hk,"BlockedExits","["+six+"]");Fake.SetValue(hk,"Schedules",plan("\"kind\":\"pause\",\"minutes\":90"));Save("TrustedOff",1);
  var b1=ReadBackup(BackupText(new KeyValuePair<string,Map>[0],FavouritesIn("["+ams.Replace("}",",\"name\":\"TV\"}")+"]"),Value));want(b1.Skipped==0 && IsCity(b1.Favourites[0]) && S(b1.Favourites[0],"name")=="TV" && S(b1.Settings,"BlockedExits").Contains("nl-ams-wg-006") && S(b1.Settings,"Schedules").Contains("90") && S(b1.Settings,"TrustedOff")=="1","A backup loses something: "+Json.Serialize(b1.Settings)+Json.Serialize(b1.Favourites)+b1.Skipped);
  foreach(var bad in new[]{"{\"id\":\"nl-ams\"}","{\"id\":\"mullvad-nl-ams-wg-006\",\"kind\":\"city\"}","{\"id\":\"../x\",\"kind\":\"city\"}"})want(FavouritesIn("["+bad+"]").All(f=>!IsCity(f)) && FavouritesIn("["+bad+"]").All(f=>S(f,"id")=="nl-ams"),"Took "+bad);
  want(S(FavouritesIn("["+ams.Replace("}",",\"name\":\"a\\nb\"}")+"]")[0],"name")=="","A name with a line break");
  // ---- A newer version
  if(scene=="connected"){
   Action<bool> fresh=whole=>{getting=null;gotten="";Offer1(new Hopscura.Release{Version="9.9.9",File="x.zip",Url=whole?"https://x/":"",Hash="a",Size=88000000});Fake.Log.Clear();};
   Action wait=()=>{for(int i=0;i<200 && getting!=null;i++){System.Threading.Thread.Sleep(10);Pump();}};
   Fresh(0,0);fresh(false);want(Shows(UpdateButton) && UpdateButton.Content as string=="Get version 9.9.9","The button: "+UpdateButton.Content);GetUpdate();want(Fake.Log.Contains(site),"Without a checksum: "+string.Join("; ",Fake.Log));
   fresh(true);Fake.Answer=1;GetUpdate();want(Fake.Log.Contains(site) && getting==null,"The release page");fresh(true);Fake.Answer=-1;GetUpdate();want(getting==null && !Fake.Log.Contains(site),"Cancel downloads");
   fresh(true);Fake.Answer=0;Fake.Pulls=null;GetUpdate();wait();want(getting==null && UpdateButton.Content as string=="Get version 9.9.9" && notice.Text.Contains("Offline"),"A failed download: "+UpdateButton.Content+", "+notice.Text);
   string made=F("x.zip");File.WriteAllText(made,"x");fresh(true);Fake.Pulls=made;Fake.Answer=0;GetUpdate();wait();want(UpdateButton.Content as string=="Install version 9.9.9" && Fake.Log.Any(l=>l.Contains("is ready")) && Fake.Log.Any(l=>l=="start explorer.exe" || l=="start xdg-open"),"A finished download: "+UpdateButton.Content+", "+string.Join("; ",Fake.Log));
   Fake.Log.Clear();GetUpdate();want(Fake.Log.Count(l=>l.StartsWith("ask"))==1 && Fake.Log[0].Contains("is ready"),"Pressing it again: "+string.Join("; ",Fake.Log));Fake.Pulls=null;UpdateButton.Visibility=Visibility.Collapsed;newer=null;gotten="";File.Delete(made);
  }
  // ---- The question with room to type: it stays open until the answer is right.
  string typed="none";TextBox line1;var card=TypeCard("Pause for how long?",PauseHint,"","Pause",t=>PauseLength(t),t=>typed=t??"cancel",out line1,PauseExample);var root=Find<Grid>("Root");card.Width=440;card.VerticalAlignment=VerticalAlignment.Top;Grid.SetColumnSpan(card,9);root.Children.Add(card);Pump();Lay();
  Action<string> hit=n=>{Under(card).OfType<Button>().First(b=>n.Equals(b.Content)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();};
  Func<string,bool> reads=s=>Under(card).OfType<TextBlock>().Count(x=>x.Text==s && Shows(x))==1;want(reads(PauseHint) && reads(PauseExample),"The question has no example");
  line1.Text="abc";hit("Pause");want(typed=="none" && reads(PauseSays) && !reads(PauseExample),"A wrong length closes the question, or does not say why");line1.Text=" 45 ";hit("Pause");want(typed=="45","What was typed: "+typed);hit("Cancel");want(typed=="cancel","Cancel: "+typed);root.Children.Remove(card);
  Fake.Answer=-1;Fresh(0,0);
 }
 // Found before 1.8.0 was released.
 void Latest(Action<bool,string> want,Action<string> press,Func<string,Button> named){
  string hk="HKEY_CURRENT_USER\\"+HK;
  foreach(var host in new[]{"a.test","a.invalid","a.example","a.onion","a.local","a.com"}){bool took=true;try{CleanSite(host);}catch(Exception){took=false;}want(took==(host=="a.com") && took==Hopscura.Net.SiteName(host),"The site check takes "+host+": "+took);}
  if(scene=="connected"){
   // A question about a program is only answered by its own notification.
   foreach(bool other in new[]{true,false}){
    Fresh(0,0);state["offer"]=new Map{{"id","q1"},{"app","game.exe"},{"profile","Work"},{"opened",true}};offerShown=answered="";ShowOffer();window.Hide();if(other)FromTray(()=>{throw new Exception("Another message");});
    want(balloonAnswers==!other,"A click answers the question, after another message "+other);window.Show();state.Remove("offer");answered="";balloonAnswers=false;
   }
   // A version that comes out during a download. The file keeps its own name, and the newer one is offered after it.
   foreach(var (file,problem) in new[]{("a.zip",(string)null),(null,"Offline")}){
    newer=new Release{Version="9.9.1"};var job=getting=new System.Threading.CancellationTokenSource();Offer1(new Release{Version="9.9.2"});want(newer.Version=="9.9.1","Renamed during the download");Fake.Answer=-1;Fake.Log.Clear();Safe(()=>Pulled(job,file,problem));
    want(newer.Version=="9.9.2" && UpdateButton.Content as string=="Get version 9.9.2" && later==null && gotten=="" && Fake.Log.Any(l=>l.Contains("Version 9.9.1 is ready"))==(file!=null) && !Fake.Log.Any(l=>l.Contains("9.9.2 is ready")),"After it: "+UpdateButton.Content+", "+string.Join("; ",Fake.Log));
   }
   newer=new Release{Version="9.9.1"};gotten="a.zip";UpdateButton.Content="Install version 9.9.1";Offer1(new Release{Version="9.9.1"});want(gotten=="a.zip" && UpdateButton.Content as string=="Install version 9.9.1","The daily check forgets the download");newer=null;gotten="";getting=null;UpdateButton.Visibility=Visibility.Collapsed;
   // Check now says what it found, also when the daily check is off, and never stays at "Checking".
   Fresh(6,0);Save("CheckUpdates",0);updateSays="";Open(6);Lay();want(Shows(updateNow) && updateNow.IsEnabled && updateText.Text=="The version you have.","Before a check it says "+updateText.Text);
   checkingUpdate=true;UpdateSaid("Checking…");want(!updateNow.IsEnabled && updateText.Text=="Checking…","During a check it says "+updateText.Text);
   Checked1(null,true,true);want(updateNow.IsEnabled && updateText.Text.StartsWith("Up to date. Checked at "),"Up to date says "+updateText.Text);
   Checked1(null,false,true);want(updateNow.IsEnabled && updateText.Text.StartsWith("GitHub did not answer"),"Without an answer it says "+updateText.Text);string before=updateText.Text;Checked1(null,false,false);want(updateText.Text==before,"The daily check reports that it failed: "+updateText.Text);
   Checked1(new Release{Version="9.9.9"},true,true);want(updateText.Text.StartsWith("Version 9.9.9 is out") && Shows(UpdateButton) && UpdateButton.Content as string=="Get version 9.9.9","A newer version says "+updateText.Text);
   updateNow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));want(updateText.Text=="Checking…","Check now does nothing: "+updateText.Text);for(var w=System.Diagnostics.Stopwatch.StartNew();checkingUpdate && w.ElapsedMilliseconds<5000;Pump())System.Threading.Thread.Sleep(20);want(!checkingUpdate,"A check does not end");
   updateSays="";newer=null;UpdateButton.Visibility=Visibility.Collapsed;
   Fresh(DnsPage,0);want(dnsPause.Content as string=="Pause filter for 5 minutes","The DNS page says "+dnsPause.Content);
  }
  // Two bars mean: pause. During a pause the button says that it has options.
  Func<bool> options=()=>Under(pauseGo).OfType<TextBlock>().Any(t=>t.Text=="Pause options" && Shows(t));
  if(scene=="disconnected"){
   Fresh(0,0);state["pausedUntil"]=Now+600000;UpdateOverview();Lay();want(Shows(pauseGo) && options() && pauseGo.Bounds.Width>90,"The button during a pause is "+pauseGo.Bounds.Width+" wide");
   var box=new Func<Control,Rect>(c=>new Rect(c.TranslatePoint(new Point(0,0),hero),c.Bounds.Size));
   want(box(pauseGo).Right<=box(toggle).Left+1 && box(cityB).Right<=box(pauseGo).Left+1,"The button during a pause covers something: "+box(cityB)+" "+box(pauseGo)+" "+box(toggle));
  }else if(scene=="connected"){Fresh(0,0);want(Shows(pauseGo) && !options() && pauseGo.Bounds.Width>90 && Under(pauseGo).OfType<TextBlock>().Any(t=>t.Text=="Pause" && Shows(t)),"The pause button is "+pauseGo.Bounds.Width+" wide");}
  // The length of a planned pause says what it is in.
  Fresh(AutoPage,0);Fake.SetValue(hk,"Schedules","[{\"id\":\"a1\",\"time\":\"08:30\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":1439}]");Open(AutoPage);Lay();
  Func<TextBox> length=()=>Under(content).OfType<TextBox>().First(t=>AutomationProperties.GetName(t)=="Length of the pause");want(length().Text=="30 minutes","A new pause takes "+length().Text);
  var edit=Under(content).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="Edit 08:30");edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Lay();want(length().Text=="23 hours 59 minutes" && Under(content).OfType<TextBlock>().Any(t=>t.Text=="How long" && Shows(t)),"Editing it: "+length().Text);
  press("Save changes");want(S(SchedulesIn(Value("Schedules"))[0],"minutes")=="1439","Saved as "+Value("Schedules"));editor=null;
  // The choice about the local network: with the kill switch on, and at once.
  if(Os.Win && scene=="connected"){
   foreach(bool lan in new[]{true,false})foreach(bool up in new[]{true,false}){
    Fresh(5,0);Fake.SetValue("HKEY_LOCAL_MACHINE\\"+HK,"KillSwitch","{\"on\":"+(up?"true":"false")+",\"lan\":"+(lan?"true":"false")+"}");Open(5);UpdateKill();Lay();want(killLan.IsEnabled && killLan.IsChecked==lan,"The local network, "+lan+", with the kill switch "+up+": "+killLan.IsEnabled+" "+killLan.IsChecked);
    if(!up){
     // With the kill switch off, the choice waits on this PC, and goes along when it is turned on.
     File.Delete(F("request.json"));killLan.IsChecked=!lan;Pump();want(Asked1().Count==0 && KeepLan==!lan && !busy,"A choice with the kill switch off asks the helper for "+Json.Serialize(Asked1()));Open(0);Open(5);Lay();want(killLan.IsChecked==!lan && killLan.IsEnabled,"The choice is gone after leaving the page");
     Fake.Answer=0;FlipKill(true,KeepLan);Fake.Answer=-1;var on1=Asked1();want(S(on1,"action")=="killswitch" && Yes(on1,"lan")==!lan,"Turning it on asks for "+Json.Serialize(on1));busy=false;
     Fake.SetValue("HKEY_LOCAL_MACHINE\\"+HK,"KillSwitch","{\"on\":true,\"lan\":"+(lan?"true":"false")+"}");ForgetKill();want(Value(LanChoice)=="" && KeepLan==lan,"With the kill switch on, an old choice still counts");continue;
    }
    killLan.IsChecked=!lan;Pump();var q=Asked1();want(S(q,"action")=="killswitch" && S(q,"mode")=="on" && Yes(q,"lan")==!lan && killLan.IsChecked==!lan,"Changing it asks for "+Json.Serialize(q));requests.Add(Json.Serialize(q));
    busy=false;UpdateKill();want(killLan.IsChecked==lan,"A change that failed still shows");
   }
   // Both settings are in one card, and the second one works as it did under Settings.
   Fresh(5,0);obscuraHeld=0;state["obscura"]=new Map{{"lan",true}};UpdateKill();Lay();var far=obscuraBoxes["lan"];want(Shows(far) && far.IsEnabled && far.IsChecked==true,"Reaching other networks does not show as on");
   File.Delete(F("request.json"));far.IsChecked=false;Pump();var ask=Asked1();want(S(ask,"action")=="obscura" && S(ask,"name")=="lan" && !Yes(ask,"on"),"Turning it off asks for "+Json.Serialize(ask));busy=false;
   Fresh(ObscuraPage,100);want(!obscuraBoxes.ContainsKey("lan") && obscuraBoxes.ContainsKey("padding"),"The local network is still under Obscura");
  }
  // The flags of the places in use and of favourites. None where no country is certain, and a badge for one without a drawing.
  Fresh(0,0);Lay();
  if(scene=="connected"){
   want(flagA.Code==S(state,"relayCountry").ToUpperInvariant() && flagB.Code=="NL" && Shows(flagA) && Shows(flagB),"The flags of the route: "+flagA.Code+" "+flagB.Code);
   want(string.Join(" ",Under(favouriteList).OfType<FlagMark>().Where(Shows).Select(f=>f.Code))=="IE" && !Under(placeList).OfType<FlagMark>().Any(),"The flags of the favourites: "+string.Join(" ",Under(favouriteList).OfType<FlagMark>().Select(f=>f.Code)));
   foreach(string code in FlagMark.Codes.Concat(new[]{"ZZ"}))using(var pic=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(24,16))){var f=new FlagMark(24){Code=code};f.Measure(new Size(24,16));f.Arrange(new Rect(0,0,24,16));pic.Render(f);}
   state["state"]="disconnected";UpdatePage();Lay();want(!Shows(flagA) && !Shows(flagB),"Flags while disconnected: "+flagA.Code+" "+flagB.Code);
  }else if(scene=="disconnected")want(!Shows(flagA) && !Shows(flagB),"Flags while disconnected: "+flagA.Code+" "+flagB.Code);
  // The cities on the map of a profile are those the engine may choose.
  if(scene=="connected"){
   Fresh(1,0);ManyExits();Func<string,string> reach=x=>string.Join(" ",ReachOf(Parse(x)).OrderBy(k=>k));
   want(reach("{\"where\":\"Countries\",\"countries\":\"CH,PL,FR\",\"cities\":\"nl-ams\",\"exclude\":\"\"}")=="ch-zrh fr-par nl-ams pl-waw","Chosen countries and a city: "+reach("{\"where\":\"Countries\",\"countries\":\"CH,PL,FR\",\"cities\":\"nl-ams\",\"exclude\":\"\"}"));
   want(reach("{\"where\":\"Countries\",\"countries\":\"CH,PL,FR\",\"owned\":true,\"hosts\":\"M247\"}")=="ch-zrh","Owned, without a company: "+reach("{\"where\":\"Countries\",\"countries\":\"CH,PL,FR\",\"owned\":true,\"hosts\":\"M247\"}"));
   want(reach("{\"where\":\"Local\"}")=="gb-lon gb-mnc" && !reach("{\"where\":\"International\"}").Contains("gb-") && !reach("{\"where\":\"Abroad\",\"exclude\":\"FR\"}").Contains("gb-") && !reach("{\"where\":\"Abroad\",\"exclude\":\"FR\"}").Contains("fr-") && reach("{\"where\":\"Exclude\",\"exclude\":\"FR\"}").Contains("gb-lon"),"Home and other countries: "+reach("{\"where\":\"Local\"}"));
   Save("BlockedExits",ExitServers().Where(x=>x.Key=="nl-ams").Select(x=>new Map{{"id",x.Id},{"server",x.Server},{"city",x.City},{"country","NL"}}).ToArray());want(Blocked().Count()>0 && !reach("{\"where\":\"International\"}").Contains("nl-ams"),"A city whose servers are never used is on the map");Save("BlockedExits",new Map[0]);
   Directory.Delete(Path.Combine(dir,"catalog"),true);cities=null;
  }
  // A profile says everything it does, and when it is used.
  if(scene=="connected"){
   var p=Parse("{\"where\":\"Countries\",\"countries\":\"CH,EE,FI,IS,SE\",\"exclude\":\"FR\",\"relay\":{\"only\":\"BE,NL\",\"exclude\":\"\"},\"separate\":true,\"owned\":true,\"strict\":true,\"dns\":{\"provider\":\"quad9\"}}");
   Fresh(1,0);Save("Networks",Json.Deserialize<object>("[{\"network\":\"Cafe\",\"profile\":\"work\"}]"));Save("AppProfiles",Json.Deserialize<object>("[{\"app\":\"a.exe\",\"profile\":\"Work\"},{\"app\":\"b.exe\",\"profile\":\"Work\",\"on\":false}]"));
   var s=Sheet("Work",p).ToDictionary(x=>x.About,x=>x.Says);
   want(s["Route"]=="Exits in Switzerland, Estonia, Finland, Iceland and Sweden. Avoids France" && s["Entry"]=="In Belgium and Netherlands" && s["DNS"]=="Quad9" && s["Options"]=="Different countries, Mullvad-owned, strict mode" && s["Used"]=="On Cafe; with a.exe; at 08:30, weekdays","The card of a profile: "+string.Join(" | ",s.Select(x=>x.Key+"="+x.Value)));
   s=Sheet(Mine,new Map{{"where","International"}}).ToDictionary(x=>x.About,x=>x.Says);want(s["Entry"]=="Fastest" && s["DNS"]=="Not changed" && s["Options"]=="Standard" && s["Used"]=="When no profile is chosen","An empty profile: "+string.Join(" | ",s.Select(x=>x.Key+"="+x.Value)));
  }
  Fake.Answer=-1;Fresh(0,0);
 }
 // Two profiles and the cities that have exits, with their companies and who owns them.
 void ManyExits(){
  Catalog();var all=("gb-lon London 51.5 -0.1,gb-mnc Manchester 53.5 -2.2,nl-ams Amsterdam 52.4 4.9,de-fra Frankfurt 50.1 8.7,fr-par Paris 48.9 2.4,ch-zrh Zurich 47.4 8.5,ee-tll Tallinn 59.4 24.8,fi-hel Helsinki 60.2 24.9,pl-waw Warsaw 52.2 21,se-sto Stockholm 59.3 18.1,no-osl Oslo 59.9 10.8,dk-cph Copenhagen 55.7 12.6,es-mad Madrid 40.4 -3.7,pt-lis Lisbon 38.7 -9.1,"+
   "it-mil Milan 45.5 9.2,at-vie Vienna 48.2 16.4,cz-prg Prague 50.1 14.4,ro-buh Bucharest 44.4 26.1,gr-ath Athens 38 23.7,us-nyc New_York 40.7 -74,us-lax Los_Angeles 34.1 -118.2,us-chi Chicago 41.9 -87.6,us-mia Miami 25.8 -80.2,ca-tor Toronto 43.7 -79.4,br-sao Sao_Paulo -23.6 -46.6,za-jnb Johannesburg -26.2 28,jp-tyo Tokyo 35.7 139.7,sg-sin Singapore 1.3 103.8,au-syd Sydney -33.9 151.2,nz-akl Auckland -36.9 174.8").Split(',').Select(x=>x.Split(' ')).ToList();
  Func<string,double> n=x=>double.Parse(x,System.Globalization.CultureInfo.InvariantCulture);string to=Path.Combine(dir,"catalog");
  File.WriteAllText(Path.Combine(to,"mullvad.json"),Json.Serialize(new Map{{"locations",all.ToDictionary(x=>x[0],x=>(object)new Map{{"country",x[0].Substring(0,2)},{"city",x[1].Replace('_',' ')},{"latitude",n(x[2])},{"longitude",n(x[3])}})},
   {"wireguard",new Map{{"relays",all.Select((x,i)=>new Map{{"hostname",x[0]+"-wg-001"},{"active",true},{"owned",x[0]!="fr-par"},{"provider",x[0]=="pl-waw"?"M247":"31173"}}).ToArray()}}}}));
  File.WriteAllText(Path.Combine(to,"exits.json"),Json.Serialize(new Map{{"exits",all.Select(x=>new Map{{"id","mullvad-"+x[0]+"-wg-001"},{"provider_id",x[0]+"-wg-001"},{"country_code",x[0].Substring(0,2)},{"city_code",x[0].Substring(3)},{"city_name",x[1].Replace('_',' ')}}).ToArray()}}));cities=null;
 }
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
   want(Choices(pauseGo)=="Pause the VPN|"+PauseAbout+"|For 5 minutes|For 15 minutes|For 30 minutes|For 1 hour|Another length…","The pause menu: "+Choices(pauseGo));
   foreach(var go in new Action[]{()=>Pick(pauseGo,"For 15 minutes"),()=>trayPress("For 15 minutes"),()=>find("Pause the VPN for 15 minutes")}){Fresh(0,0);go();var q=Asked1();want(S(q,"action")=="disconnect" && S(q,"minutes")=="15","Pausing asks for "+Json.Serialize(q));requests.Add(Json.Serialize(q));}
  }
  if(scene=="disconnected"){
   Action<string,long> pause=(job,left)=>{Fresh(0,0);state["pausedUntil"]=Now+left;if(job!="")Fake.SetValue(hk,"VpnPause","{\"until\":"+(Now+left)+",\"minutes\":15,\"job\":"+job+"}");picked=false;UpdateOverview();Lay();};
   const string work="{\"action\":\"connect\",\"profile\":\"Work\",\"where\":\"International\",\"privacyMode\":true,\"why\":\"pause\"}",exit1="{\"action\":\"connectExit\",\"exit\":\"mullvad-ie-dub-wg-101\",\"ownRules\":true,\"why\":\"pause\"}";
   pause(work,600000);string at=DateTimeOffset.FromUnixTimeMilliseconds(Num(state,"pausedUntil")).LocalDateTime.ToString("HH:mm");
   want(link.Text=="VPN is paused" && connectionDetail.Text=="Comes back in 10 minutes, at "+at && Shows(connectionDetail) && toggleText.Text=="Connect" && toggle.IsEnabled && Shows(pauseGo),"Overview during a pause: "+link.Text+", "+connectionDetail.Text+", "+toggleText.Text);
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
  TextBox field;var card=SearchCard(h=>{},out field,here);var root=Find<Grid>("Root");card.Width=608;card.VerticalAlignment=VerticalAlignment.Top;Grid.SetColumnSpan(card,9);Grid.SetRowSpan(card,9);root.Children.Add(card);field.Text="dublin";Pump();Lay();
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
