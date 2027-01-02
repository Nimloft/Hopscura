using System;
using System.Collections.Generic;
using System.Linq;

// What keeps a page short: explanations behind an "i", groups that fold, and forms that open when asked for.
// Anything about leaks or losing the connection stays in plain sight instead.
partial class Desktop {
 // Something hidden has a way to show itself in its Tag, so search can go to a setting inside it.
 static void Unfold(DependencyObject inside){
  for(var x=inside;x!=null;x=VisualTreeHelper.GetParent(x)){var e=x as FrameworkElement;var show=e==null?null:e.Tag as Action;if(show!=null)show();}
 }
 // Shows its explanation when pointed at, and keeps it on the page when pressed.
 static Button Info(string of,TextBlock about){
  var glyph=Glyph("\U000F0288");glyph.FontSize=13;
  var b=Named(new Button{Content=glyph,Background=Brushes.Transparent,MinHeight=0,Padding=new Thickness(5,3,5,4),Margin=new Thickness(5,0,0,0),VerticalAlignment=VerticalAlignment.Center,ToolTip=about.Text},"About "+of);
  ToolTipService.SetShowOnDisabled(b,true);            // A switch that cannot be used yet can still be read about.
  b.Click+=(o,e)=>about.Visibility=about.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
  b.Click+=(o,e)=>{if(about.Visibility==Visibility.Visible)Reveal(about);};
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

 // What has just opened comes into view, with the page moved as little as possible. When it is taller than the page, its top is at the top.
 static void Reveal(Control what){
  Dispatcher.UIThread.Post(()=>{
   var scroll=Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(what).OfType<Avalonia.Controls.ScrollViewer>().FirstOrDefault();if(scroll==null || !what.IsEffectivelyVisible)return;
   scroll.UpdateLayout();double y=what.TranslatePoint(new Point(0,0),scroll).Y;
   const double edge=12;double top=y-edge,below=y+what.Bounds.Height+edge-scroll.Viewport.Height,move=top<0?top:below>0?Math.Min(below,top):0;
   if(move!=0)scroll.Offset=new Vector(scroll.Offset.X,Math.Max(0,scroll.Offset.Y+move));
  },DispatcherPriority.Background);
 }
 // Fields that belong to a choice. They come into view when someone makes it, not when the page opens with it.
 static void Unveil(Control what,bool on){bool opens=on && !what.IsVisible && what.IsLoaded;what.IsVisible=on;if(opens)Reveal(what);}
 // A card that is closed until its heading is pressed. Closed, it still says what is set.
 sealed class Fold {
  public StackPanel Body;public Border Card;public Button Head;public Action Changed;public Func<string> Says;public TextBlock Words,Mark;
  public bool Shown {get{return Body.Visibility==Visibility.Visible;}}
  public void Show(bool on){
   if(on==Shown)return;
   Body.Visibility=on?Visibility.Visible:Visibility.Collapsed;Update();if(Changed!=null)Changed();
  }
  public void Update(){
   Words.Text=Shown?"":Says();Words.ToolTip=Words.Text==""?null:Words.Text;Mark.Text=Shown?"\U000F0158":"\U000F014C";
   AutomationProperties.SetItemStatus(Head,Shown?"Open":"Closed. "+Words.Text);
  }
 }
 static Fold Group(Panel p,string title,Func<string> says){
  var f=new Fold{Says=says};var box=Box(p);f.Card=(Border)box.Parent;f.Card.VerticalAlignment=VerticalAlignment.Top;f.Card.Padding=new Thickness(10,8,10,8);
  var line=new DockPanel();
  f.Head=Named(Add(box,new Button{Content=line,Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(13,9,13,10)}),title);
  f.Mark=Icon(line,"",Muted,11);f.Mark.Margin=new Thickness(12,0,2,0);DockPanel.SetDock(f.Mark,Dock.Right);
  var name=Text(line,title,17,White,true);name.TextWrapping=TextWrapping.NoWrap;
  f.Words=Text(line,"",13,Muted);f.Words.FontWeight=FontWeights.Normal;f.Words.Margin=new Thickness(16,2,0,0);f.Words.TextAlignment=TextAlignment.Right;f.Words.TextWrapping=TextWrapping.NoWrap;f.Words.TextTrimming=TextTrimming.CharacterEllipsis;
  f.Body=Add(box,new StackPanel{Margin=new Thickness(13,2,13,12),Visibility=Visibility.Collapsed});
  f.Body.Tag=f.Head.Tag=new Action(()=>f.Show(true));f.Head.Click+=(o,e)=>{f.Show(!f.Shown);Reveal(f.Card);};f.Update();return f;
 }

 // A button with a menu under it.
 Button MenuButton(Panel p,string text,string says,string[] items,Action<int> pick){
  var words=new StackPanel{Orientation=Orientation.Horizontal};Text(words,text,14,White,true);Icon(words,"\U000F014C",Muted,10).Margin=new Thickness(9,1,0,0);
  var menu=new ContextMenu{Placement=PlacementMode.Bottom,FontFamily=window.FontFamily,FontSize=14};
  menu.Style=(Style)window.FindResource("Menu");Scale(menu);      // It opens outside the window.
  for(int i=0;i<items.Length;i++){int n=i;var item=new MenuItem{Header=items[i],Style=(Style)window.FindResource("MenuLine")};item.Click+=(o,e)=>Safe(()=>pick(n));menu.Items.Add(item);}
  Button b=null;b=Named(Btn(p,"",()=>Drop(menu,b)),says);b.Content=words;b.DataContext=menu;return b;
 }
 // The same, made when it is pressed. In grey what this is, then what can be done.
 sealed class Act {public string Says,Tip;public Action Do;public bool On=true;public Act(string says,Action act,string tip=null){Says=says;Do=act;Tip=tip;}}
 void Pop(Button b,IEnumerable<string> about,params Act[] does){
  var menu=new ContextMenu{Placement=PlacementMode.Bottom,FontFamily=window.FontFamily,FontSize=14};menu.Style=(Style)window.FindResource("Menu");Scale(menu);
  Func<object,MenuItem> line=says=>{var item=new MenuItem{Header=says,Style=(Style)window.FindResource("MenuLine")};menu.Items.Add(item);return item;};
  var facts=about.Where(x=>x!="").ToArray();
  if(facts.Length>0){var words=new StackPanel{MaxWidth=300};foreach(var f in facts)Text(words,f,13,Muted).Margin=new Thickness(0,0,0,2);line(words).IsEnabled=false;}
  foreach(var item in does){var a=item;var it=line(a.Says);it.IsEnabled=a.On;if(!a.On)it.Foreground=B(Muted);if(a.Tip!=null)it.ToolTip=a.Tip;it.Click+=(o,e)=>Safe(a.Do);}
  b.DataContext=menu;Drop(menu,b);
 }
 static void Drop(ContextMenu menu,Button under){menu.PlacementTarget=under;menu.Open(under);}

 // A form behind a button, for adding to a list. "Cancel" puts the button back.
 // The button is beside the heading of the card, and the form opens under it.
 StackPanel Form(Panel p,string open,out Action close,Panel at){
  var line=Line(at);var form=Add(p,new StackPanel{Margin=new Thickness(0,2,0,12),Visibility=Visibility.Collapsed});
  Button b=null;
  Action<bool> see=on=>{form.Visibility=on?Visibility.Visible:Visibility.Collapsed;line.Visibility=on?Visibility.Collapsed:Visibility.Visible;};
  b=Btn(line,open,()=>{see(true);form.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));Reveal(form);});b.Margin=new Thickness(0);
  form.Tag=new Action(()=>see(true));close=()=>{see(false);b.Focus();};return form;
 }

 // ---- What is set, in short and in full
 sealed class Trait {public string Short,Full;}
 static Border Pill(Panel p,string text,string full){
  var t=new TextBlock{Text=text,FontSize=12,Foreground=B("#CFC9C0"),TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=190};
  return Add(p,new Border{Child=t,CornerRadius=new CornerRadius(6),Background=B("#2A2826"),Padding=new Thickness(8,3,8,4),Margin=new Thickness(0,0,6,6),VerticalAlignment=VerticalAlignment.Center,ToolTip=full});
 }
}
