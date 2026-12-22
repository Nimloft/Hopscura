using System;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Forms=System.Windows.Forms;
using Paint=System.Drawing.Color;

// Equal columns with a gap between them, so the first and last line up with the card's edges.
sealed class Cells : Panel {
 public int Across=1;
 public double Gap=12;
 double[] heights=new double[0];
 double Wide(double width){return Math.Max(0,(width-Gap*(Across-1))/Across);}
 UIElement[] Shown(){return InternalChildren.Cast<UIElement>().Where(c=>c.Visibility!=Visibility.Collapsed).ToArray();}
 protected override Size MeasureOverride(Size room){
  var cell=new Size(double.IsInfinity(room.Width)?room.Width:Wide(room.Width),double.PositiveInfinity);
  foreach(UIElement c in InternalChildren)c.Measure(cell);
  var shown=Shown();
  heights=Enumerable.Range(0,(shown.Length+Across-1)/Across).Select(r=>shown.Skip(r*Across).Take(Across).Max(c=>c.DesiredSize.Height)).ToArray();
  double natural=shown.Length==0?0:shown.Max(c=>c.DesiredSize.Width)*Across+Gap*(Across-1);
  return new Size(double.IsInfinity(room.Width)?natural:room.Width,heights.Sum());
 }
 protected override Size ArrangeOverride(Size size){
  var shown=Shown();double wide=Wide(size.Width),top=0;
  for(int r=0;r<heights.Length;r++){
   double high=heights.Length==1?Math.Max(size.Height,heights[0]):heights[r];
   for(int i=0;i<Across && r*Across+i<shown.Length;i++)shown[r*Across+i].Arrange(new Rect(i*(wide+Gap),top,wide,high));
   top+=high;
  }
  return size;
 }
}

partial class Desktop {
 // ---- Questions, in the app's own style. Returns the chosen action, or -1 for Cancel.
 // Text up to a blank line, or up to the first question mark, is the heading.
 int Choose(string message,bool danger,params string[] actions){
  int answer=-1;Button cancelIt;
  var dialog=Plain(508);
  bool over=window.IsVisible && window.WindowState!=WindowState.Minimized;
  if(over)dialog.Owner=window;else{dialog.Topmost=true;dialog.ShowInTaskbar=true;}
  dialog.WindowStartupLocation=over?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen;
  var card=DialogCard(message,danger,actions,i=>{answer=i;dialog.Close();},out cancelIt);dialog.Content=card;Scale(dialog,card);
  if(danger)dialog.ContentRendered+=(o,e)=>cancelIt.Focus();
  dialog.MouseLeftButtonDown+=(o,e)=>dialog.DragMove();
  dialog.ShowDialog();return answer;
 }
 static string[] Heading(string message){
  int blank=message.IndexOf("\n\n"),question=message.IndexOf('?');
  if(question>0 && (blank<0 || question<blank))return new[]{message.Substring(0,question+1),message.Substring(question+1).Trim()};
  return blank<0?new[]{message,""}:new[]{message.Substring(0,blank),message.Substring(blank).Trim()};
 }
 static Border DialogCard(string message,bool danger,string[] actions,Action<int> done,out Button cancelIt){
  var body=new StackPanel();var words=Heading(message);
  Text(body,words[0],18,White,true);
  if(words[1]!="")Text(body,words[1],14,"#C9C5C2").Margin=new Thickness(0,10,0,0);
  var row=Line(body);row.HorizontalAlignment=HorizontalAlignment.Right;row.Margin=new Thickness(0,22,0,0);
  cancelIt=Add(row,new Button{Content="Cancel",IsCancel=true,MinWidth=88});cancelIt.Click+=(o,e)=>done(-1);
  for(int i=actions.Length-1;i>=0;i--){
   int n=i;var b=Add(row,new Button{Content=actions[i],MinWidth=88,Margin=new Thickness(9,0,0,0),IsDefault=i==0 && !danger});
   if(i==0){b.Background=B(danger?"#FF7A6B":"#FF6025");b.Foreground=B("#180E0B");}
   b.Click+=(o,e)=>done(n);
  }
  return new Border{Margin=new Thickness(24),Padding=new Thickness(26,22,26,22),CornerRadius=new CornerRadius(14),Background=B("#242426"),BorderBrush=B("#454447"),BorderThickness=new Thickness(1),Child=body,
   Effect=new DropShadowEffect{BlurRadius=24,ShadowDepth=4,Opacity=.55}};
 }

 // ---- Tray menu
 sealed class MenuColors : Forms.ProfessionalColorTable {
  static Paint Back {get{return light?Paint.White:Paint.FromArgb(36,36,38);}}
  static Paint Edge {get{return light?Paint.FromArgb(201,195,190):Paint.FromArgb(69,68,71);}}
  static Paint Pick {get{return light?Paint.FromArgb(255,227,216):Paint.FromArgb(80,48,37);}}
  public MenuColors(){UseSystemColors=false;}
  public override Paint ToolStripDropDownBackground {get{return Back;}}
  public override Paint ImageMarginGradientBegin {get{return Back;}}
  public override Paint ImageMarginGradientMiddle {get{return Back;}}
  public override Paint ImageMarginGradientEnd {get{return Back;}}
  public override Paint MenuBorder {get{return Edge;}}
  public override Paint MenuItemBorder {get{return Pick;}}
  public override Paint MenuItemSelected {get{return Pick;}}
  public override Paint MenuItemSelectedGradientBegin {get{return Pick;}}
  public override Paint MenuItemSelectedGradientEnd {get{return Pick;}}
  public override Paint SeparatorDark {get{return Edge;}}
  public override Paint SeparatorLight {get{return Back;}}
 }
 sealed class MenuLook : Forms.ToolStripProfessionalRenderer {
  static Paint Ink {get{return light?Paint.FromArgb(30,27,26):Paint.FromArgb(248,247,246);}}
  static Paint Quiet {get{return light?Paint.FromArgb(111,105,100):Paint.FromArgb(150,146,144);}}
  static Paint Mark {get{return light?Paint.FromArgb(194,65,12):Paint.FromArgb(255,119,69);}}
  public MenuLook():base(new MenuColors()){RoundedEdges=false;}
  protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e){
   // Windows draws disabled text its own way, too dark to read here.
   Forms.TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,e.Item.Enabled?Ink:Quiet,e.TextFormat);
  }
  protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e){e.ArrowColor=e.Item.Enabled?Ink:Quiet;base.OnRenderArrow(e);}
  protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e){if(e.Item.Enabled)base.OnRenderMenuItemBackground(e);}
  protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e){
   var r=e.ImageRectangle;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
   using(var pen=new System.Drawing.Pen(Mark,2))e.Graphics.DrawLines(pen,new[]{new System.Drawing.Point(r.Left+3,r.Top+r.Height/2),new System.Drawing.Point(r.Left+r.Width/2-1,r.Bottom-4),new System.Drawing.Point(r.Right-3,r.Top+4)});
  }
 }
}
