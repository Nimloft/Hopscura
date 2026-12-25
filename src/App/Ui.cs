using System;
using System.Linq;
using Forms=System.Windows.Forms;

// Equal columns with a gap between them, so the first and last line up with the card's edges.
sealed class Cells : Panel {
 public int Across=1;
 public double Gap=12;
 double[] heights=new double[0];
 double Wide(double width){return Math.Max(0,(width-Gap*(Across-1))/Across);}
 UIElement[] Shown(){return Children.Where(c=>c.Visibility!=Visibility.Collapsed).ToArray();}
 protected override Size MeasureOverride(Size room){
  var cell=new Size(double.IsInfinity(room.Width)?room.Width:Wide(room.Width),double.PositiveInfinity);
  foreach(UIElement c in Children)c.Measure(cell);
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
  var card=DialogCard(message,danger,actions,i=>{answer=i;dialog.Close();},out cancelIt);dialog.Content=card;Scale(card);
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


}
