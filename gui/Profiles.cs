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

// The Profiles and Networks pages.
partial class Desktop {
 // The open profile page: whether it differs from what is stored, and how to store it.
 sealed class Editor {public string Name;public Func<bool> Changed;public Func<string> Save;}
 bool MayLeave(){
  if(editor==null || !editor.Changed())return true;
  int answer=Choose("Save your changes to "+(editor.Name==""?"the new profile":editor.Name)+"?",false,"Save","Don't save");
  return answer==1 || (answer==0 && editor.Save()!=null);
 }
 void EditProfile(string name){
  content.Children.Clear();Find<StackPanel>("PageActions").Children.Clear();
  var p=Profile(name);var r=Val(p,"relay") as Map;
  var row=Add(content,new DockPanel());var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  Btn(right,"New profile",()=>{if(MayLeave())EditProfile("");}).Margin=new Thickness(0);
  var names=Named(Choice(row,new[]{"Create a profile"}.Concat(Names()),0),"Profile to edit");
  if(name!="")names.SelectedItem=name;
  bool reverting=false;
  // After the list has closed, so the question is not shown over it.
  names.SelectionChanged+=(o,e)=>{if(!reverting && names.SelectedIndex>=0)window.Dispatcher.BeginInvoke(new Action(()=>{
   string next=names.SelectedIndex==0?"":names.SelectedItem.ToString();bool leave=false;
   Safe(()=>leave=MayLeave());
   if(leave)EditProfile(next);else{reverting=true;names.SelectedIndex=name==""?0:names.Items.IndexOf(name);reverting=false;}
  }));};
  Gap(content);var box=Box(content);
  var pair=Columns(box,2);var a=Add(pair,new StackPanel());var b=Add(pair,new StackPanel());
  var title=Input(a,"Profile name",name);
  Label(b,"Route");
  var mode=Choice(b,new[]{"Both hops outside my country","Avoid countries on both hops","Exit outside my country","Exit in my country","Choose exit countries"},Math.Max(0,Array.IndexOf(Modes,S(p,"where"))));Named(mode,"Route");
  var shared=Add(box,new StackPanel());
  var avoid=Countries(shared,"Never use on either hop",S(p,"exclude"),"exits","relays");
  var guidance=Text(shared,"",13,Muted);guidance.Margin=new Thickness(0,6,0,5);
  var individual=Add(box,new StackPanel());
  var countries=Countries(individual,"Exit in one of these countries",S(p,"countries"),"exits");
  var excluded=Countries(individual,"Never exit in",S(p,"exclude"),"exits");
  var cols=Columns(individual,2);
  var only=Countries(Add(cols,new StackPanel()),"First hop only in (optional)",S(r,"only"),"relays");
  var deny=Countries(Add(cols,new StackPanel()),"First hop never in (optional)",S(r,"exclude"),"relays");
  Action adjust=()=>{
   bool both=mode.SelectedIndex<2;
   shared.Visibility=both?Visibility.Visible:Visibility.Collapsed;
   individual.Visibility=both?Visibility.Collapsed:Visibility.Visible;
   countries.Root.Visibility=mode.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;
   guidance.Text=mode.SelectedIndex==0?"The country set in Windows is avoided automatically. Adding more is optional.":"Choose at least one country to avoid.";
  };
  mode.SelectionChanged+=(o,e)=>adjust();adjust();
  var entry=EntryField(box,S(r,"id"));
  Hint(box,"Connecting with a profile replaces the first-hop rules on the Firewall page.");

  var options=Box(content);
  Text(options,"Route preferences",17,White,true);Gap(options,5);
  var split=Check(options,"Use a different country for each hop",Yes(p,"separate"));
  var strict=Check(options,"Disconnect if a hop ends up in the wrong country",Yes(p,"strict"));
  Hint(options,"Works while this app or Stream Deck is running. After disconnecting, your traffic can leave outside the VPN.");
  var privacy=Check(options,"Privacy Mode: choose an exit without pinging servers directly",name=="" || Yes(p,"privacy"));
  var test=Check(options,"Test the best five exits before connecting (takes a few minutes)",Yes(p,"test"));
  var dnsField=DnsPicker(options,Val(p,"dns") as Map);
  var actions=Find<StackPanel>("PageActions");
  Func<string> save=()=>{
   string n=title.Text.Trim();
   if(!Regex.IsMatch(n,@"^[a-zA-Z0-9_-]{1,32}$"))throw new Exception("Use 1–32 letters, digits, hyphens or underscores for the profile name.");
   int i=mode.SelectedIndex;
   var include=i==4?countries.Codes():"";
   var skip=i<2?avoid.Codes():excluded.Codes();
   var allow=i<2?"":only.Codes();
   var block=i<2?skip:deny.Codes();
   if((i==4 && include=="") || (i==1 && skip==""))throw new Exception("Choose at least one country.");
   string first=entry.Id();
   if(first!="" && !EntryAllowed(entry.Country(),allow,block))throw new Exception("Entry server "+first+" is in a country this profile does not allow for the first hop.");
   if(allow.Split(',').Intersect(block.Split(',')).Any(x=>x!=""))throw new Exception("The first hop cannot be both only in and never in the same country.");
   if(!n.Equals(name,StringComparison.OrdinalIgnoreCase) && Names().Contains(n,StringComparer.OrdinalIgnoreCase) && !Ask("Replace profile "+n+"?","Replace"))return null;
   var data=new Map{{"where",Modes[i]},{"countries",include},{"exclude",skip},{"relay",new Map{{"only",allow},{"exclude",block}}},
    {"privacy",privacy.IsChecked==true},{"test",test.IsChecked==true},{"strict",strict.IsChecked==true},{"separate",split.IsChecked==true}};
   if(first!="")((Map)data["relay"])["id"]=first;
   var profileDns=dnsField.Read();if(profileDns!=null)data["dns"]=profileDns;
   Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,n,Json.Serialize(data));
   Note("Saved "+n);EditProfile(n);return n;
  };
  Func<string> fields=()=>string.Join("\n",new object[]{title.Text.Trim(),mode.SelectedIndex,avoid.Raw,countries.Raw,excluded.Raw,only.Raw,deny.Raw,entry.Id(),split.IsChecked,strict.IsChecked,privacy.IsChecked,test.IsChecked,dnsField.Raw});
  string stored=fields();
  editor=new Editor{Name=name,Changed=()=>fields()!=stored,Save=save};
  Btn(actions,"Save profile",()=>save(),true);
  Btn(actions,"Save & connect",()=>{var n=save();if(n!=null){Remember(n);Connect(n,false,false);}});
  if(name!="")Btn(actions,"Delete",()=>{
   if(!Ask("Delete "+name+"? Its network links, program rules and schedules are removed too.","Delete",true))return;
   foreach(var list in new[]{"Networks","AppProfiles","Schedules"}){var rows=Rows(Value(list));if(Unlink(rows,name)>0)Save(list,rows);}
   using(var key=Registry.CurrentUser.OpenSubKey(Profiles,true)){key.DeleteValue(name);}
   editor=null;EditProfile("");Note("Deleted "+name);
  });
  ((Button)actions.Children[actions.Children.Count-1]).Margin=new Thickness(0);
 }
 // Removes what would use a deleted profile. Returns how many entries that was.
 static int Unlink(List<Map> rows,string profile){return rows.RemoveAll(x=>S(x,"profile").Equals(profile,StringComparison.OrdinalIgnoreCase));}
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
