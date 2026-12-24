using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// What keeps a page short: explanations behind an "i", groups that fold, and forms that open when asked for.
// Anything about leaks or losing the connection stays in plain sight instead.
partial class Desktop {
 // Something hidden has a way to show itself in its Tag, so search can go to a setting inside it.
 static void Unfold(DependencyObject inside){
  for(var x=inside;x!=null;x=VisualTreeHelper.GetParent(x)){var e=x as FrameworkElement;var show=e==null?null:e.Tag as Action;if(show!=null)show();}
 }
 // Shows its explanation when pointed at, and keeps it on the page when pressed.
 static Button Info(string of,TextBlock about){
  var glyph=Glyph("\uE946");glyph.FontSize=13;
  var b=Named(new Button{Content=glyph,Background=Brushes.Transparent,MinHeight=0,Padding=new Thickness(5,3,5,4),Margin=new Thickness(5,0,0,0),VerticalAlignment=VerticalAlignment.Center,ToolTip=about.Text},"About "+of);
  ToolTipService.SetShowOnDisabled(b,true);            // A switch that cannot be used yet can still be read about.
  b.Click+=(o,e)=>about.Visibility=about.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
  return b;
 }
 static TextBlock Tucked(string about){return new TextBlock{Text=about,FontSize=13,Foreground=B(Muted),Margin=new Thickness(0,6,0,4),Visibility=Visibility.Collapsed};}
 // The heading of a card, with an "i". The explanation opens under the heading.
 static void Title(Panel row,Panel below,string title,string about){
  var line=Line(row);line.VerticalAlignment=VerticalAlignment.Center;Text(line,title,17,White,true);var t=Tucked(about);Add(line,Info(title,t));Add(below,t);
 }
 static void Label(Panel p,string s,string about){
  var line=Line(p);line.Margin=new Thickness(0,9,0,6);Text(line,s,12,Muted,true);var t=Tucked(about);Add(line,Info(s,t));t.Margin=new Thickness(0,0,0,8);Add(p,t);
 }
 // The switch has room for it after its name (see its style).
 static CheckBox Explain(CheckBox box,Panel p,string about){var t=Tucked(about);t.Margin=new Thickness(0,0,60,6);box.Tag=Info(box.Content as string,t);Add(p,t);return box;}

 // A card that is closed until its heading is pressed. Closed, it still says what is set.
 sealed class Fold {
  public StackPanel Body;public Button Head;public Action Changed;public Func<string> Says;public TextBlock Words,Mark;
  public bool Shown {get{return Body.Visibility==Visibility.Visible;}}
  public void Show(bool on){
   if(on==Shown)return;
   Body.Visibility=on?Visibility.Visible:Visibility.Collapsed;Update();if(Changed!=null)Changed();
  }
  public void Update(){
   Words.Text=Shown?"":Says();Words.ToolTip=Words.Text==""?null:Words.Text;Mark.Text=Shown?"\uE70E":"\uE70D";
   System.Windows.Automation.AutomationProperties.SetItemStatus(Head,Shown?"Open":"Closed. "+Words.Text);
  }
 }
 static Fold Group(Panel p,string title,Func<string> says){
  var f=new Fold{Says=says};var box=Box(p);((Border)box.Parent).Padding=new Thickness(10,8,10,8);
  var line=new DockPanel();
  f.Head=Named(Add(box,new Button{Content=line,Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(13,9,13,10)}),title);
  f.Mark=Icon(line,"",Muted,11);f.Mark.Margin=new Thickness(12,0,2,0);DockPanel.SetDock(f.Mark,Dock.Right);
  var name=Text(line,title,17,White,true);name.TextWrapping=TextWrapping.NoWrap;
  f.Words=Text(line,"",13,Muted);f.Words.FontWeight=FontWeights.Normal;f.Words.Margin=new Thickness(16,2,0,0);f.Words.TextAlignment=TextAlignment.Right;f.Words.TextWrapping=TextWrapping.NoWrap;f.Words.TextTrimming=TextTrimming.CharacterEllipsis;
  f.Body=Add(box,new StackPanel{Margin=new Thickness(13,2,13,12),Visibility=Visibility.Collapsed});
  f.Body.Tag=f.Head.Tag=new Action(()=>f.Show(true));f.Head.Click+=(o,e)=>f.Show(!f.Shown);f.Update();return f;
 }

 // A button with a menu under it.
 Button MenuButton(Panel p,string text,string says,string[] items,Action<int> pick){
  var words=new StackPanel{Orientation=Orientation.Horizontal};Text(words,text,14,White,true);Icon(words,"\uE70D",Muted,10).Margin=new Thickness(9,1,0,0);
  var menu=new ContextMenu{Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,FontFamily=window.FontFamily,FontSize=14};
  menu.Resources.MergedDictionaries.Add(window.Resources);menu.Style=(Style)window.FindResource("Menu");Scale(menu);      // It opens outside the window.
  for(int i=0;i<items.Length;i++){int n=i;var item=new MenuItem{Header=items[i],Style=(Style)window.FindResource("MenuLine")};item.Click+=(o,e)=>Safe(()=>pick(n));menu.Items.Add(item);}
  Button b=null;b=Named(Btn(p,"",()=>Drop(menu,b)),says);b.Content=words;b.DataContext=menu;return b;
 }
 static void Drop(ContextMenu menu,Button under){menu.PlacementTarget=under;menu.IsOpen=true;}

 // A form behind a button, for adding to a list. "Cancel" puts the button back.
 StackPanel Form(Panel p,string open,out Action close){
  var line=Line(p);line.Margin=new Thickness(0,14,0,0);var form=Add(p,new StackPanel{Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed});
  Button b=null;
  Action<bool> see=on=>{form.Visibility=on?Visibility.Visible:Visibility.Collapsed;line.Visibility=on?Visibility.Collapsed:Visibility.Visible;};
  b=Btn(line,open,()=>{see(true);form.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));});
  form.Tag=new Action(()=>see(true));close=()=>{see(false);b.Focus();};return form;
 }

 // ---- What is set, as a few short tags
 sealed class Trait {public string Short,Full;public bool Late;}
 const int TagsShown=3;
 static Border Pill(Panel p,string text,string full){
  var t=new TextBlock{Text=text,FontSize=12,Foreground=B("#C9C5C2"),TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=190};
  return Add(p,new Border{Child=t,CornerRadius=new CornerRadius(6),Background=B("#373031"),Padding=new Thickness(8,3,8,4),Margin=new Thickness(0,0,6,6),VerticalAlignment=VerticalAlignment.Center,ToolTip=full});
 }
 // The first few, and the rest behind "+2 more". With "open" the full wording can take their place.
 static void Tags(Panel p,List<Trait> all,bool canOpen){
  if(all.Count==0)return;
  var host=Add(p,new StackPanel{Margin=new Thickness(0,8,0,-4)});Action<bool,bool> fill=null;
  fill=(open,pressed)=>{
   host.Children.Clear();Button more=null;
   if(open)foreach(var t in all)Text(host,t.Full,13,Muted).Margin=new Thickness(0,0,0,5);
   var row=Add(host,new WrapPanel());
   var shown=all.Where(t=>!t.Late).Take(TagsShown).ToList();
   if(!open)foreach(var t in shown)Pill(row,t.Short,t.Full);
   int left=all.Count-shown.Count;string says=open?"Show less":"+"+left+" more";
   if(!canOpen){if(left>0)Pill(row,says,string.Join("\n",all.Except(shown).Select(t=>t.Full)));return;}
   if(left==0)return;
   more=Add(row,Soft(new Button{Content=says},open?"Show less":left+" more options that are set"));more.MinHeight=0;more.Padding=new Thickness(7,2,7,3);more.Margin=new Thickness(-7,0,0,6);
   more.ToolTip=open?null:string.Join("\n",all.Except(shown).Select(t=>t.Full));
   more.Click+=(o,e)=>fill(!open,true);if(pressed)more.Focus();
  };
  fill(false,false);
 }
}
