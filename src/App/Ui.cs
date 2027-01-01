using System;
using System.Collections.Generic;
using System.Linq;
using Forms=System.Windows.Forms;

// Equal columns with a gap between them, so the first and last line up with the card's edges.
sealed class Cells : Panel {
 public int Across=1;
 public double Gap=12,Down=0,Least=0;                  // Down is between the rows. With less than Least for each, there are fewer columns.
 public Func<UIElement,bool> Whole;                    // What needs a row of its own.
 readonly List<UIElement[]> rows=new List<UIElement[]>();readonly List<double> heights=new List<double>();int now=1;
 double Wide(double width){return Math.Max(0,(width-Gap*(now-1))/now);}
 bool Alone(UIElement c){return Whole!=null && Whole(c);}
 protected override Size MeasureOverride(Size room){
  bool any=double.IsInfinity(room.Width);
  now=any || Least<=0?Across:Math.Max(1,Math.Min(Across,(int)((room.Width+Gap)/(Least+Gap))));
  rows.Clear();heights.Clear();var row=new List<UIElement>();
  foreach(UIElement c in Children){
   bool alone=Alone(c);c.Measure(new Size(any || alone?room.Width:Wide(room.Width),double.PositiveInfinity));
   if(c.Visibility==Visibility.Collapsed)continue;
   if(alone && row.Count>0){rows.Add(row.ToArray());row.Clear();}
   row.Add(c);
   if(alone || row.Count==now){rows.Add(row.ToArray());row.Clear();}
  }
  if(row.Count>0)rows.Add(row.ToArray());
  heights.AddRange(rows.Select(r=>r.Max(c=>c.DesiredSize.Height)));
  double natural=rows.Count==0?0:rows.SelectMany(r=>r).Max(c=>c.DesiredSize.Width)*now+Gap*(now-1);
  return new Size(any?natural:room.Width,heights.Sum()+Down*Math.Max(0,rows.Count-1));
 }
 protected override Size ArrangeOverride(Size size){
  double wide=Wide(size.Width),top=0;
  for(int r=0;r<rows.Count;r++){
   double high=rows.Count==1?Math.Max(size.Height,heights[0]):heights[r];
   for(int i=0;i<rows[r].Length;i++)rows[r][i].Arrange(new Rect(i*(wide+Gap),top,Alone(rows[r][i])?size.Width:wide,high));
   top+=high+Down;
  }
  return size;
 }
}

partial class Desktop {
 // ---- Questions, in the app's own style. Returns the chosen action, or -1 for Cancel.
 // Text up to a blank line, or up to the first question mark, is the heading.
 int Choose(string message,bool danger,params string[] actions){
  int answer=-1;Button cancelIt;
  var dialog=Plain(508);Centre(dialog);
  var card=DialogCard(message,danger,actions,i=>{answer=i;dialog.Close();},out cancelIt);dialog.Content=card;Scale(card);
  if(danger)dialog.ContentRendered+=(o,e)=>cancelIt.Focus();
  dialog.MouseLeftButtonDown+=(o,e)=>dialog.DragMove();
  dialog.ShowDialog();return answer;
 }
 void Centre(Window dialog){
  bool over=window.IsVisible && window.WindowState!=WindowState.Minimized;
  if(over)dialog.Owner=window;else{dialog.Topmost=true;dialog.ShowInTaskbar=true;}
  dialog.WindowStartupLocation=over?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen;
 }
 // One line to type, or null for Cancel. "check" throws when it cannot be used, and then the question stays open.
 string AskText(string title,string about,string value,string action,Action<string> check,string example=""){
  string typed=null;var dialog=Plain(440);Centre(dialog);TextBox field;
  var card=TypeCard(title,about,value,action,check,t=>{typed=t;dialog.Close();},out field,example);dialog.Content=card;Scale(card);
  dialog.ContentRendered+=(o,e)=>{field.Focus();field.SelectAll();};dialog.ShowDialog();return typed;
 }
 static Border TypeCard(string title,string about,string value,string action,Action<string> check,Action<string> done,out TextBox typed,string example=""){
  var body=new StackPanel();Text(body,title,18,White,true);Text(body,about,14,"#C9C5C2").Margin=new Thickness(0,10,0,12);
  // The example is in the field until something is typed.
  var place=Add(body,new Grid());var field=typed=Named(Add(place,new TextBox{Text=value,MaxLength=60}),title);
  var hint=Text(place,example,14,Muted);hint.Margin=new Thickness(13,0,12,0);hint.VerticalAlignment=VerticalAlignment.Center;hint.IsHitTestVisible=false;
  Action show=()=>hint.Visibility=field.Text=="" && example!=""?Visibility.Visible:Visibility.Collapsed;show();field.TextChanged+=(o,e)=>show();
  var wrong=Text(body,"",13,Amber);wrong.Margin=new Thickness(0,8,0,0);wrong.Visibility=Visibility.Collapsed;
  var row=Line(body);row.HorizontalAlignment=HorizontalAlignment.Right;row.Margin=new Thickness(0,20,0,0);
  var cancel=Add(row,new Button{Content="Cancel",IsCancel=true,MinWidth=88});cancel.Click+=(o,e)=>done(null);
  var go=Add(row,new Button{Content=action,MinWidth=88,Margin=new Thickness(9,0,0,0),IsDefault=true,Background=B("#FF6025"),Foreground=B("#180E0B")});
  go.Click+=(o,e)=>{string t=field.Text.Trim();try{check(t);}catch(Exception x){wrong.Text=x.Message;wrong.Visibility=Visibility.Visible;field.Focus();return;}done(t);};
  return new Border{Margin=new Thickness(24),Padding=new Thickness(24,22,24,20),CornerRadius=new CornerRadius(14),Background=B("#242426"),BorderBrush=B("#454447"),BorderThickness=new Thickness(1),Child=body,Effect=new DropShadowEffect{BlurRadius=24,ShadowDepth=4,Opacity=.55}};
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
