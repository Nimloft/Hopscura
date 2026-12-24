using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Profiles and the networks that use them.
partial class Desktop {
 // The open profile page: whether it differs from what is stored, and how to store it.
 sealed class Editor {public bool Auto,Tried;public string Seen;public Func<string> Look;public string Name;public Func<bool> Changed;public Func<string> Save;}
 bool MayLeave(){
  if(editor==null || !editor.Changed())return true;
  if(editor.Auto){
   string why;try{editor.Save();return true;}catch(Exception e){why=e.Message;}
   return Choose("Leave without saving your last change? "+why,false,"Leave")==0;
  }
  int answer=Choose("Save your changes to "+(editor.Name==""?"the new profile":editor.Name)+"?",false,"Save","Don't save");
  return answer==1 || (answer==0 && editor.Save()!=null);
 }
 // "route" opens it on a route that still needs a country. "seed" fills in a new profile.
 void EditProfile(string name,int route=-1,Map seed=null){
  content.Children.Clear();Find<StackPanel>("PageActions").Children.Clear();
  bool mine=IsMine(name);var p=mine?MineNow():seed??Profile(name);var r=Val(p,"relay") as Map;
  var row=Add(content,new DockPanel());var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  Btn(right,"New profile",()=>{if(MayLeave())EditProfile("");}).Margin=new Thickness(0);
  var names=Named(Choice(row,new[]{"Create a profile",MineTitle}.Concat(Names()),0),"Profile to edit");
  int here=name==""?0:mine?1:names.Items.IndexOf(name);names.SelectedIndex=here;
  bool reverting=false;
  // After the list has closed, so the question is not shown over it.
  names.SelectionChanged+=(o,e)=>{if(!reverting && names.SelectedIndex>=0)window.Dispatcher.BeginInvoke(new Action(()=>{
   string next=names.SelectedIndex==0?"":names.SelectedIndex==1?Mine:names.SelectedItem.ToString();bool leave=false;
   Safe(()=>leave=MayLeave());
   if(leave)EditProfile(next);else{reverting=true;names.SelectedIndex=here;reverting=false;}
  }));};
  Gap(content);var box=Box(content);
  var pair=Columns(box,2);var a=Add(pair,new StackPanel());var b=Add(pair,new StackPanel());
  var title=Input(a,"Profile name",name);
  if(mine){a.Children.Clear();Text(a,MineTitle,17,White,true).Margin=new Thickness(0,9,0,0);Hint(a,"Used when no profile is chosen. Saves as you change it.");}
  else if(seed!=null)title.Loaded+=(o,e)=>title.Focus();
  Label(b,"Route");
  var mode=Choice(b,RouteNames,route>=0?route:Math.Max(0,Array.IndexOf(Modes,S(p,"where"))));Named(mode,"Route");
  var shared=Add(box,new StackPanel());
  var avoid=Countries(shared,"Never use on either hop",S(p,"exclude"),"exits","relays");
  var guidance=Text(shared,"",13,Muted);guidance.Margin=new Thickness(0,6,0,5);
  var individual=Add(box,new StackPanel());
  var countries=Countries(individual,"Exit in one of these countries",S(p,"countries"),"exits");
  var countryGap=Warning(individual);
  var excluded=Countries(individual,"Never exit in",S(p,"exclude"),"exits");
  var cols=Columns(individual,2);
  var only=Countries(Add(cols,new StackPanel()),"Entry server only in (optional)",S(r,"only"),"relays");
  var deny=Countries(Add(cols,new StackPanel()),"Entry server never in (optional)",S(r,"exclude"),"relays");
  Action adjust=()=>{
   bool both=mode.SelectedIndex<2;
   shared.Visibility=both?Visibility.Visible:Visibility.Collapsed;
   individual.Visibility=both?Visibility.Collapsed:Visibility.Visible;
   countries.Root.Visibility=mode.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;
   guidance.Text=mode.SelectedIndex==0?"The country set in Windows is avoided automatically. Adding more is optional.":"Choose at least one country to avoid.";
  };
  // Shown beside what was changed last, because the two are far apart in a small window.
  TextBlock hostGap=null;Func<string> hosts=null;CheckBox owned=null,ram=null;
  Action<bool> gap=byHost=>{
   if(hosts==null)return;
   string words=RouteGap(Modes[mode.SelectedIndex],string.Join(",",countries.Chosen),string.Join(",",excluded.Chosen),hosts(),owned.IsChecked==true,ram.IsChecked==true);
   Warn(countryGap,byHost?"":words);Warn(hostGap,byHost?words:"");
  };
  countries.Changed=excluded.Changed=()=>gap(false);
  mode.SelectionChanged+=(o,e)=>{adjust();gap(false);};adjust();
  var entry=EntryField(box,S(r,"id"));
  Hint(box,"Connecting with a profile replaces the entry server rules under "+PathOf(5)+".");

  var options=Box(content);
  Text(options,"Route preferences",17,White,true);Gap(options,5);
  var split=Check(options,SplitTitle,Yes(p,"separate"));
  var strict=Check(options,"Strict mode: disconnect if a hop ends up in the wrong country",Yes(p,"strict"));
  Hint(options,"Strict mode works while this app or Stream Deck is running. After disconnecting, your traffic can leave outside the VPN.");
  var privacy=Check(options,"Privacy Mode: choose an exit without pinging servers directly",(name=="" && seed==null) || Yes(p,"privacy"));
  var test=Check(options,"Test the best five exits before connecting (takes a few minutes)",Yes(p,"test"));
  owned=OwnedField(options,Yes(p,"owned"),()=>gap(true));
  ram=RamField(options,Yes(p,"ram"),()=>gap(true));
  hosts=HostField(options,S(p,"hosts"),()=>gap(true));hostGap=Warning(options);gap(false);
  var dnsField=DnsPicker(options,Val(p,"dns") as Map);
  var actions=Find<StackPanel>("PageActions");
  string stored="";Func<string> fields=null;
  Func<string> save=()=>{
   string n=mine?Mine:title.Text.Trim();
   if(!Regex.IsMatch(n,@"^[a-zA-Z0-9_-]{1,32}$"))throw new Exception("Use 1–32 letters, digits, hyphens or underscores for the profile name.");
   if(!mine && IsMine(n))throw new Exception("That name is taken by My settings. Choose another.");
   int i=mode.SelectedIndex;
   var include=i==4?countries.Codes():"";
   var skip=i<2?avoid.Codes():excluded.Codes();
   var allow=i<2?"":only.Codes();
   var block=i<2?skip:deny.Codes();
   if((i==4 && include=="") || (i==1 && skip==""))throw new Exception("Choose at least one country.");
   string first=entry.Id();
   if(first!="" && !EntryAllowed(entry.Country(),allow,block))throw new Exception("Entry server "+first+" is in a country this profile does not allow.");
   CheckHome(first,entry.Country(),Modes[i],Home());
   if(allow.Split(',').Intersect(block.Split(',')).Any(x=>x!=""))throw new Exception("The entry server cannot be both only in and never in the same country.");
   if(!mine && !n.Equals(name,StringComparison.OrdinalIgnoreCase) && Names().Contains(n,StringComparer.OrdinalIgnoreCase) && !Ask("Replace profile "+n+"?","Replace"))return null;
   var data=new Map{{"where",Modes[i]},{"countries",include},{"exclude",skip},{"relay",new Map{{"only",allow},{"exclude",block}}},
    {"privacy",privacy.IsChecked==true},{"test",test.IsChecked==true},{"strict",strict.IsChecked==true},{"separate",split.IsChecked==true}};
   if(first!="")((Map)data["relay"])["id"]=first;
   if(hosts()!="")data["hosts"]=hosts();
   if(owned.IsChecked==true)data["owned"]=true;
   if(ram.IsChecked==true)data["ram"]=true;
   var profileDns=dnsField.Read();if(profileDns!=null)data["dns"]=profileDns;
   if(mine){SaveMine(data);stored=fields();return Mine;}
   Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,n,Json.Serialize(data));
   Note("Saved "+n);EditProfile(n);return n;
  };
  fields=()=>string.Join("\n",new object[]{title.Text.Trim(),mode.SelectedIndex,avoid.Raw,countries.Raw,excluded.Raw,only.Raw,deny.Raw,entry.Id(),split.IsChecked,strict.IsChecked,privacy.IsChecked,test.IsChecked,hosts(),owned.IsChecked,ram.IsChecked,dnsField.Raw});
  stored=fields();
  editor=new Editor{Auto=mine,Look=fields,Name=name,Changed=()=>fields()!=stored,Save=save};
  if(mine){
   Btn(actions,"Save as profile",()=>{if(MayLeave())EditProfile("",-1,MineNow());});
   Btn(actions,"Connect",()=>{save();Remember(Mine);Connect(Mine,false,false);},true).Margin=new Thickness(0);
   return;
  }
  Btn(actions,"Save profile",()=>save(),true);
  Btn(actions,"Save & connect",()=>{var n=save();if(n!=null){Remember(n);Connect(n,false,false);}});
  if(name!="")Btn(actions,"Delete",()=>{
   if(!Ask("Delete "+name+"? Networks, programs and schedules that use it no longer will.","Delete",true))return;
   foreach(var rules in new[]{"Networks","AppProfiles","Schedules"})if(Value(rules)!="")Save(rules,Without(Value(rules),name));
   using(var key=Registry.CurrentUser.OpenSubKey(Profiles,true)){key.DeleteValue(name);}
   if(Value("LastProfile").Trim('"')==name)Remember(Own());
   editor=null;EditProfile("");Note("Deleted "+name);
  });
  ((Button)actions.Children[actions.Children.Count-1]).Margin=new Thickness(0);
 }
 // Rules for networks, programs and times, without those that use a profile.
 static List<Map> Without(string rules,string profile){return Rows(rules).Where(x=>!S(x,"profile").Equals(profile,StringComparison.OrdinalIgnoreCase)).ToList();}
 void Networks(){
  var box=Box(content);
  Text(box,"Current Windows network",14,Muted,true);
  networkLabel=Text(box,S(state,"network","Waiting for a network…"),23,White,true);
  Hint(box,"Link a profile to this network and it applies each time this PC joins.");
  Gap(box);
  var row=Add(box,new DockPanel());
  var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  var select=Named(Choice(row,Names()),"Profile for this network");
  var bind=Btn(right,"Link profile",()=>{
   var network=S(state,"network");if(network=="" || select.SelectedIndex<0)throw new Exception("Wait for a network and choose a saved profile.");
   var n=select.SelectedItem.ToString();
   if(!Ask("Link "+n+" to "+network+"? It applies now, and each time this PC joins that network. This can reconnect the VPN.","Link profile"))return;
   var list=Rows(Value("Networks"));list.RemoveAll(x=>S(x,"network")==network);
   list.Add(new Map{{"network",network},{"profile",n}});Save("Networks",list);Open(2);
  },true);bind.Margin=new Thickness(0);
  if(select.Items.Count==0){bind.IsEnabled=false;select.Items.Add("No profiles saved");select.SelectedIndex=0;select.IsEnabled=false;Btn(Line(box),"Create profile",()=>Open(1)).Margin=new Thickness(0,12,0,0);}
  var bindings=Rows(Value("Networks"));
  if(bindings.Count>0)Label(box,"Linked networks");
  foreach(var entry in bindings){
   var item=entry;string network=S(item,"network");
   var forget=Btn(Entry(box,network+"  →  "+S(item,"profile"),network==S(state,"network")?"This network":"Applies when this PC joins"),"Forget",()=>{bindings.Remove(item);Save("Networks",bindings);Open(2);});
   forget.Margin=new Thickness(0);Named(forget,"Forget "+network);
  }
  GuardCard();
 }
}
