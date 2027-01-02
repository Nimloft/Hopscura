using System;
using System.IO;
using System.Globalization;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Found in the review of 1.8.0. Each failed before its fault was fixed.
partial class Desktop {
 void Hunt(Action<bool,string> want,Action<string> press){
  // Servers of your own that nobody set up: the helper refuses them every time, so nothing may keep them.
  Func<string,ComboBox> pick=n=>Under(content).OfType<ComboBox>().First(c=>Avalonia.Automation.AutomationProperties.GetName(c)==n);
  Fresh(AutoPage,0);string was=Value("Schedules");press("Add to schedule");pick("Scheduled action").SelectedIndex=1;Pump();pick("Scheduled DNS provider").SelectedItem="Custom servers";Pump();press("Save schedule");
  want(Value("Schedules")==was,"A schedule with servers that were never set up: "+Value("Schedules"));
  string said="";try{DnsPicker(new StackPanel(),new Map{{"provider","custom"}}).Read();}catch(Exception e){said=e.Message;}want(said!="","A profile with servers that were never set up");
  // The app is in English, whatever language Windows is in.
  var mine=CultureInfo.CurrentCulture;
  try{
   CultureInfo.CurrentCulture=new CultureInfo("de-DE");
   string day=DayName(new DateTime(2026,10,14)),at=Stamp(new Map{{"t",new DateTimeOffset(2025,12,24,8,5,0,TimeSpan.Zero).ToUnixTimeMilliseconds()}},"t");want(day=="Wednesday 14 October" && at.StartsWith("24 Dec 2025"),"Dates in two languages: "+day+", "+at);
  }finally{CultureInfo.CurrentCulture=mine;}
  Fresh(0,0);
 }
 // What is on, off, next and wrong can be told apart at a glance.
 void Glance(Action<bool,string> want){
  bool can=scene=="connected" || scene=="disconnected";Func<Control,bool> lined=c=>Under(c).OfType<Border>().Any(b=>b.Name=="next" && Shows(b));
  // The route on the map: whole only when it is there, or on its way. Not while the internet is blocked.
  Fresh(0,0);if(map!=null)want(map.Whole==(scene!="blocked" && scene!="disconnected" && scene!="setup"),"The route on the map is "+(map.Whole?"whole":"broken")+" in "+scene);
  // The key that Connect will use has an outline, and no other. During a pause that is the profile to go back to, or none when it goes back to an exit.
  if(can){
   Func<string> marked=()=>string.Join("|",placeList.Children.OfType<Grid>().Where(lined).Select(g=>Under(g).OfType<TextBlock>().First().Text));
   Fresh(0,0);want(marked()==(scene=="disconnected"?"My settings":""),"The key that Connect uses: "+marked());
   if(scene=="disconnected"){
    Save("LastProfile","Work");UpdateOverview();Lay();want(marked()=="Work","The key that Connect uses after Work: "+marked());
    Action<Map> pause=job=>{Fresh(0,0);Save("VpnPause",new Map{{"until",Now+600000},{"job",job}});state["pausedUntil"]=Now+600000;UpdateOverview();Lay();};
    pause(new Map{{"action","connect"},{"profile","Travel"}});want(marked()=="Travel","The key that Connect uses during a pause: "+marked());
    pause(new Map{{"action","connectExit"},{"exit","mullvad-ie-dub-wg-101"}});want(marked()=="","Connect goes back to an exit, but a key is marked: "+marked());
   }
  }
  // Pausing, from every page.
  foreach(int p in NavOrder.Where(p=>p!=0)){Fresh(p,0);want(Shows(barPause)==(scene=="connected" || scene=="tips" || scene=="hosts"),"Pause in the bar on "+Pages[p]+": "+Shows(barPause));}
  Fresh(0,0);want(!Shows(barPause),"The bar has a second Pause on Overview");
  if(scene=="connected"){
   Fresh(DnsPage,0);want(Choices(barPause)==Choices(pauseGo) && Choices(barPause).Contains("For 15 minutes"),"The pause menu in the bar: "+Choices(barPause));
   Pick(barPause,"For 15 minutes");want(S(Asked1(),"action")=="disconnect" && S(Asked1(),"minutes")=="15","Pausing from the bar asks for "+Json.Serialize(Asked1()));
  }else if(scene=="disconnected"){
   Fresh(DnsPage,0);state["pausedUntil"]=Now+600000;UpdateBar();Lay();var says=Under(barPause).OfType<TextBlock>().First();
   want(Shows(barPause) && says.Text=="Pause options" && Choices(barPause).Contains(StayOffTitle),"The bar during a pause: "+says.Text+", "+Choices(barPause));
  }
  // A failed check stands out from the others.
  if(can){
   Fresh(0,0);File.WriteAllLines(F("routes.ndjson"),new[]{"30","null"}.Select((ms,i)=>"{\"ms\":"+ms+",\"time\":"+(Now-40000+i*20000)+",\"entry\":\"BE\",\"country\":\"NL\",\"relay\":\"BRU-001\",\"exit\":\"x\"}"));
   state["transport"]="quic";state["port"]=443;Open(ActivityPage);Lay();
   want(ReferenceEquals(latencyBars[58].Background,B("#FFF4D9")) && ReferenceEquals(latencyBars[59].Background,B(Amber)),"The colours of the latency chart: "+latencyBars[58].Background+" "+latencyBars[59].Background);
   if(scene=="connected"){want(historyOver.Text=="Connected over QUIC, port 443.","How it is connected: "+historyOver.Text);state["transport"]="tcpTls";UpdateHistory();want(historyOver.Text=="Connected over TCP/TLS, port 443.","How it is connected: "+historyOver.Text);}
  }
  // The same exit through two entry servers: only one of them is in use.
  if(scene=="connected"){
   Fresh(0,0);string exit1=S(state,"server"),entry=S(state,"relay");
   Save("Benchmarks",new[]{"PAR-002",entry,entry}.Select((r,i)=>new Map{{"time",Now-i},{"relay",r},{"exit",exit1},{"id","mullvad-"+exit1},{"ms",30},{"failed",0},{"attempts",5}}).ToArray());Open(CheckPage);UpdatePage();Lay();
   want(string.Join(" ",speedGo.Select(g=>Shows((Border)g.Value.Tag)))=="False True False" && !speedGo.Any(g=>Shows(g.Value)),"In use: "+string.Join(" ",speedGo.Select(g=>Shows((Border)g.Value.Tag))));
  }
  // No profile is linked to a network until somebody chooses one.
  if(can){
   Func<ComboBox> pick=()=>Under(content).OfType<ComboBox>().First(c=>Avalonia.Automation.AutomationProperties.GetName(c)=="Profile for this network");
   Fresh(0,0);Save("Networks",new[]{new Map{{"network","Cafe"},{"profile","work"}}});Open(2);state["network"]="Home";UpdatePage();Lay();
   want(pick().SelectedIndex==-1 && !linkHere.IsEnabled && Under(pick()).OfType<TextBlock>().Any(t=>t.Text=="Choose a profile" && Shows(t)),"Before choosing, the network has "+pick().SelectedItem);
   pick().SelectedItem="Travel";Pump();Lay();want(linkHere.IsEnabled && !Under(pick()).OfType<TextBlock>().Any(t=>t.Text=="Choose a profile" && Shows(t)),"A chosen profile cannot be linked");
   UpdatePage();want(pick().SelectedItem as string=="Travel","The choice is lost when the page is updated");
   state["network"]="Cafe";UpdatePage();Lay();want(pick().SelectedItem as string=="Work" && !linkHere.IsEnabled,"A network with a profile shows "+pick().SelectedItem);
   Save("Networks",new object[0]);
  }
  Fresh(0,0);
 }
}
