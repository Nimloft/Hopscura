using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.VisualTree;
using Forms=System.Windows.Forms;

// "usual-views=folder", and the same with small or large, presses everything in a real window, at the sizes people use, and looks at what they would see.
// What opens must be in view, the page must keep its place, and nothing may be covered or cut short without a way to read it.
partial class Desktop {
 int Viewed(string which,string to1){
  Directory.CreateDirectory(to1);asShown=true;scene="connected";Directory.CreateDirectory(dir);Build();tray=new Forms.NotifyIcon();ApplyLook();
  window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(-9000,0);window.ShowInTaskbar=window.ShowActivated=false;window.Show();
  var bad=new List<string>();int pressed=0;var scroll=(Avalonia.Controls.ScrollViewer)window.FindControl<Avalonia.Controls.ScrollViewer>("Scroll");
  Action settle=()=>{Pump();window.UpdateLayout();Pump();window.UpdateLayout();};
  foreach(var (size,wide,high,large) in new[]{("usual",1117.0,752.0,1.0),("small",920.0,720.0,1.0),("large",1117.0,752.0,1.3)}.Where(s=>s.Item1==which)){
   // A press can change the size of the text or the window, so both are put back.
   Action<int[]> again=v=>{Fresh(v[0],v[1]);if(zoom!=large){zoom=large;Scale(Find<Grid>("Root"));}window.MinWidth=window.MinHeight=0;window.Width=wide;window.Height=high;scroll.Offset=default(Vector);settle();if(Math.Abs(window.Bounds.Height-high)>2)throw new Exception("The window is "+window.Bounds.Size);};
   again(new[]{0,0});for(var w=Stopwatch.StartNew();w.ElapsedMilliseconds<1500;Pump())System.Threading.Thread.Sleep(15);      // The first frame.
   var views=NavOrder.Select(p=>new[]{p,0}).Concat(new[]{1,2,3,4}.Select(i=>new[]{1,i})).ToList();views.AddRange(views.Where(v=>v[0]!=0 && v[0]!=WelcomePage).Select(v=>new[]{v[0],v[1]+100}).ToList());
   foreach(var v in views){
    string where=size+", "+Pages[v[0]]+(v[1]%100>0?" form "+v[1]%100:"")+(v[1]>=100?" unfolded":"");
    again(v);
    foreach(var t in Under(Find<Grid>("Root")).OfType<TextBlock>().Where(t=>Shows(t) && !string.IsNullOrEmpty(t.Text) && t.TextTrimming!=TextTrimming.None && t.TextLayout.TextLines.Any(l=>l.HasCollapsed)))
     if(!t.GetSelfAndVisualAncestors().OfType<Control>().Any(c=>Avalonia.Controls.ToolTip.GetTip(c)!=null))bad.Add(where+"\tCut short: "+t.Text);
    // A screenful at a time, once it is drawn: pressing the middle of each key must reach that key.
    var left=Targets();bool over=v[1]%100==0 || v[1]>=100;
    for(double y=0;over && left.Count>0;y+=scroll.Viewport.Height-120){
     scroll.Offset=new Vector(0,y);settle();for(var w=Stopwatch.StartNew();w.ElapsedMilliseconds<90;Pump())System.Threading.Thread.Sleep(10);
     foreach(var x in left.ToList()){
      var mid=x.TranslatePoint(new Point(x.Bounds.Width/2,x.Bounds.Height/2),window);if(x.GetVisualAncestors().Contains(content)){double at1=x.TranslatePoint(new Point(0,x.Bounds.Height/2),scroll).Y;if(at1<2 || at1>scroll.Viewport.Height-2)continue;}
      left.Remove(x);var hit=window.InputHitTest(mid) as Visual;if(hit==null || !hit.GetSelfAndVisualAncestors().Contains(x))bad.Add(where+"\tCovered: "+Words(x)+" by "+(hit==null?"nothing":hit.GetType().Name+" "+(hit as Control)?.Name));
     }
     if(y>=scroll.Extent.Height)break;
    }
    if(over)foreach(var x in left)bad.Add(where+"\tOut of reach: "+Words(x));
    int count=Targets().Count;
    for(int i=0;i<count;i++){
     again(v);var all=Targets();if(i>=all.Count)break;var x=all[i];string what=Words(x);bool inside=x.GetVisualAncestors().Contains(content);
     if(inside){x.BringIntoView();settle();}
     if(!inside)continue;
     double offset=scroll.Offset.Y;var before1=new HashSet<Visual>(Under(content).OfType<Visual>().Where(c=>c.IsEffectivelyVisible));int at=page;var form=editor;pressed++;
     try{
      if(x is ComboBox c1){if(c1.Items.Count<2)continue;c1.SelectedIndex=c1.Items.Count-1;}
      else{if(x is ToggleButton t1)t1.IsChecked=t1.IsChecked!=true;x.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
     }catch(Exception e){bad.Add(where+"\t"+what+" fails: "+e.Message);continue;}
     settle();x.ContextMenu?.Close();(x.DataContext as ContextMenu)?.Close();
     if(page!=at || (form==null)!=(editor==null))continue;
     var now=Under(content).OfType<Control>().Where(c=>c.IsEffectivelyVisible && c.Bounds.Height>0).ToList();
     if(!now.Any(before1.Contains) || !now.Contains(x)){if(offset>1 && Math.Abs(scroll.Offset.Y-Math.Min(offset,Math.Max(0,scroll.Extent.Height-scroll.Viewport.Height)))>60)bad.Add(where+"\tLoses its place ("+Math.Round(offset)+" to "+Math.Round(scroll.Offset.Y)+"): "+what);continue;}
     // Only the outermost of what is new.
     var fresh=now.Where(c=>!before1.Contains(c) && !(c.GetVisualParent() is Visual p && !before1.Contains(p))).ToList();if(fresh.Count==0)continue;
     var tops=fresh.Select(c=>c.TranslatePoint(new Point(0,0),scroll).Y).ToList();double top=tops.Min(),end=fresh.Select((c,n)=>tops[n]+c.Bounds.Height).Max(),room=scroll.Viewport.Height;
     // A long form may go on below, but at least half a screen of it is there.
     if(top<-2 || (end>room+2 && room-top<room*.5))bad.Add(where+"\tOpens out of view ("+Math.Round(top)+" to "+Math.Round(end)+" of "+Math.Round(room)+"): "+what);
    }
   }
   // One group of a profile is open, and another is pressed. The one that opens takes a whole row, so it moves.
   foreach(var first in new[]{"Entry server","Exit servers","DNS","Advanced"})foreach(var then in new[]{"Entry server","Exit servers","DNS","Advanced"}.Where(t=>t!=first)){
    Func<string,Button> head=t=>Under(content).OfType<Button>().First(b=>b.Tag is Action && Avalonia.Automation.AutomationProperties.GetName(b)==t);
    again(new[]{1,2});foreach(var t in new[]{first,then}){var b=head(t);b.BringIntoView();settle();b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));settle();pressed++;}
    var card=(Control)head(then).GetVisualAncestors().OfType<Border>().First(b=>b.CornerRadius.TopLeft>=12 && b.Child is StackPanel);double top=card.TranslatePoint(new Point(0,0),scroll).Y,end=top+card.Bounds.Height,room=scroll.Viewport.Height;
    if(top<-2 || (end>room+2 && top>20))bad.Add(which+"\tWith "+first+" open, "+then+" opens out of view ("+Math.Round(top)+" to "+Math.Round(end)+" of "+Math.Round(room)+")");
    if(first=="Entry server" && then=="DNS")using(var pic=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)wide,(int)high))){pic.Render(window);pic.Save(Path.Combine(to1,which+".png"));}
   }
  }
  File.WriteAllLines(Path.Combine(to1,which+".txt"),bad);Console.WriteLine("Looked at "+pressed+" presses");foreach(var b in bad.Distinct())Console.WriteLine("BUG view: "+b.Replace("\t",": "));window.Hide();return bad.Count==0?0:1;
 }
}
