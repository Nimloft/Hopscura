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

// The small building blocks every page is made of.
partial class Desktop {
 // Resources for controls made by the static helpers.
 static Window shared;
 static string Stamp(Map m,string k){var d=DateTimeOffset.FromUnixTimeMilliseconds(Num(m,k)).LocalDateTime;return d.ToString(d.Year==DateTime.Now.Year?"d MMM, HH:mm":"d MMM yyyy, HH:mm");}
 T Find<T>(string n) where T:class{return (T)window.FindName(n);}
 static T Add<T>(Panel p,T t) where T:UIElement{p.Children.Add(t);return t;}
 static TextBlock Text(Panel p,string s,double sz=14,string color=White,bool bold=false){
  return Add(p,new TextBlock{Text=s,FontSize=sz,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center});
 }
 static StackPanel Box(Panel p,string color="#202022"){
  var inner=new StackPanel();
  Add(p,new Border{Background=B(color),CornerRadius=new CornerRadius(12),BorderBrush=B("#333335"),BorderThickness=new Thickness(1),Padding=new Thickness(23,18,23,19),Margin=new Thickness(0,0,0,14),Child=inner});
  return inner;
 }
 static StackPanel Line(Panel p){return Add(p,new StackPanel{Orientation=Orientation.Horizontal});}
 static Cells Columns(Panel p,int n){return Add(p,new Cells{Across=n});}
 // Space for a button docked beside the field.
 static Thickness Beside(Panel p){return new Thickness(0,0,p is DockPanel?12:0,0);}
 // One saved entry in a list inside a card.
 static DockPanel Item(Panel p){
  var line=new DockPanel();
  Add(p,new Border{Background=B("#19191B"),CornerRadius=new CornerRadius(8),Padding=new Thickness(14,9,9,9),Margin=new Thickness(0,8,0,0),MinHeight=58,Child=line});return line;
 }
 static void Gap(Panel p,int h=12){Add(p,new Border{Height=h});}
 static void Hint(Panel p,string message){Text(p,message,13,Muted).Margin=new Thickness(0,6,0,4);}
 static void Label(Panel p,string s){Text(p,s,12,Muted,true).Margin=new Thickness(0,9,0,6);}
 static ComboBox Choice(Panel p,IEnumerable<string> options,int i=0){
  var c=Add(p,new ComboBox{Margin=Beside(p)});
  foreach(var o in options)c.Items.Add(o); if(i>=0 && i<c.Items.Count)c.SelectedIndex=i;return c;
 }
 static TextBox Input(Panel p,string label,string value=""){Label(p,label);return Named(Add(p,new TextBox{Text=value,Margin=Beside(p),MaxLength=180}),label);}
 // What a screen reader calls a control that has no text of its own.
 static T Named<T>(T c,string name) where T:DependencyObject{System.Windows.Automation.AutomationProperties.SetName(c,name);return c;}
 static CheckBox Check(Panel p,string caption,bool value){return Add(p,new CheckBox{Content=caption,IsChecked=value});}
 Button Btn(Panel p,string title,Action a,bool primary=false){
  var b=Add(p,new Button{Content=title,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center});
  if(primary){b.Background=B("#FF6025");b.Foreground=B("#180E0B");}
  b.Click+=(o,e)=>Safe(a);return b;
 }
 // Two borders: the default progress bar cannot be drawn in the app's colours without a template.
 static Border Bar(Panel p,double width,out Border fill){
  fill=new Border{Background=B(Accent),CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Left,Width=0};
  return Add(p,new Border{Background=B("#4A3A35"),CornerRadius=new CornerRadius(2),Height=4,Width=width,HorizontalAlignment=HorizontalAlignment.Left,Child=fill,Visibility=Visibility.Hidden});
 }
 static TextBlock Mono(Panel p,string name,string color=Muted,double size=13){
  var line=Text(p,name,size,color);line.FontFamily=new FontFamily("Consolas");return line;
 }
 static TextBlock Icon(Panel p,string glyph,string color=Accent,double size=16){
  var t=Text(p,glyph,size,color);t.FontFamily=new FontFamily("Segoe MDL2 Assets");return t;
 }
 static TextBlock Metric(Panel p,string glyph,string name){
  var col=Add(p,new StackPanel());
  var line=Line(col);Icon(line,glyph,Peach,14).Margin=new Thickness(0,0,8,0);
  Text(line,name,13,Muted);Gap(col,6);return Text(col,"—",18,White,true);
 }
 static TextBlock Endpoint(Panel p,string number,string title,out TextBlock code,out TextBlock id){
  var hdr=Line(p); Mono(hdr,number,Accent).Margin=new Thickness(0,0,9,0);
  Text(hdr,title,13,Muted,true);
  Gap(p,6);
  var place=Add(p,new DockPanel{LastChildFill=false});
  var badge=Add(place,new Border{CornerRadius=new CornerRadius(5),Padding=new Thickness(7,3,7,3),Background=B("#373031"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
  var panel=new StackPanel();badge.Child=panel;
  code=Mono(panel,"—",Peach,14);
  var name=Text(place,"",23,White,true);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
  Gap(p,5);id=Mono(p,"");return name;
 }
 static TextBlock Flag(Panel p,string glyph,string title){
  var line=Line(p);Icon(line,glyph,Muted,15).Margin=new Thickness(0,0,8,0);
  Text(line,title,13,Muted);var t=Text(line,"",13,White,true);t.Margin=new Thickness(7,0,0,0);return t;
 }
 static void Empty(Panel p,string glyph,string title,string hint){
  var box=Box(p);
  Gap(box,17);
  Icon(box,glyph,Accent,27).HorizontalAlignment=HorizontalAlignment.Center;Gap(box);
  Text(box,title,17,White,true).TextAlignment=TextAlignment.Center;
  Gap(box,4);Text(box,hint,13,Muted).TextAlignment=TextAlignment.Center;Gap(box,17);
 }
 static string Rate(Map m,string k,bool unit){return m==null || Val(m,k)==null?"—":S(m,k)+(unit?" Mbps":"");}
 static string Ms(Map m,string k){return Val(m,k)==null?"—":S(m,k)+" ms";}
 static void Header(Panel p,string[] cells,bool heading=true){
  var g=Add(p,new Grid{Margin=new Thickness(0,7,0,7)});
  for(int i=0;i<cells.Length;i++){
   g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==1?2.6:i==0?1.45:1,GridUnitType.Star)});
   var t=Text(g,cells[i],heading?12:13,heading || cells[i]=="—"?Muted:White,heading);
   t.Margin=new Thickness(0,0,5,0);Grid.SetColumn(t,i);
  }
  Add(p,new Border{Height=1,Background=B("#333335")});
 }
}
