using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.VisualTree;

// What the pages expect of Windows' interface library, made from Avalonia.
namespace Hopscura {

public enum Visibility {Visible,Hidden,Collapsed}
public enum WindowStyle {None,SingleBorderWindow}
public enum ResizeMode {NoResize,CanResize}
public enum FocusNavigationDirection {First,Next}
public sealed class TraversalRequest {public TraversalRequest(FocusNavigationDirection to){}}
public static class FontWeights {public static readonly FontWeight Normal=FontWeight.Normal,SemiBold=FontWeight.SemiBold,Bold=FontWeight.Bold;}
public static class NoBrushes {public static readonly SolidColorBrush Transparent=new SolidColorBrush(Colors.Transparent);}
public static class Cursors {public static readonly Cursor Hand=new Cursor(StandardCursorType.Hand),IBeam=new Cursor(StandardCursorType.Ibeam);}
public sealed class BrushConverter {public object ConvertFromString(string c){return new SolidColorBrush(Color.Parse(c));}}
public static class ColorConverter {public static object ConvertFromString(string c){return Color.Parse(c);}}
public static class ToolTipService {public static void SetShowOnDisabled(Control c,bool on){ToolTip.SetShowOnDisabled(c,on);}}
// Set by the window for each key it sees.
public static class LogicalTreeHelper {public static StyledElement GetParent(StyledElement x){return x.Parent;}}
public static class Keyboard {public static KeyModifiers Modifiers;}

public static class VisualTreeHelper {
 public static StyledElement GetParent(StyledElement x){return (x as Visual)?.GetVisualParent();}
 public static int GetChildrenCount(StyledElement x){return x is Visual v?v.GetVisualChildren().Count():0;}
 public static StyledElement GetChild(StyledElement x,int i){return ((Visual)x).GetVisualChildren().ElementAt(i);}
}

public static class SystemParameters {
 public static bool ClientAreaAnimation=true,HighContrast=false;
 static PixelRect Screens(bool work){
  var w=PlainWindow.Main;if(w==null || w.Screens.All.Count==0)return new PixelRect(0,0,1920,1080);
  if(work){var s=w.Screens.Primary??w.Screens.All[0];return s.WorkingArea;}
  return w.Screens.All.Select(s=>s.Bounds).Aggregate((a,b)=>a.Union(b));
 }
 static Rect Logical(PixelRect r){double by=PlainWindow.Main==null?1:PlainWindow.Main.DesktopScaling;return new Rect(r.X/by,r.Y/by,r.Width/by,r.Height/by);}
 public static Rect WorkArea {get{return Logical(Screens(true));}}
 public static double VirtualScreenLeft {get{return Logical(Screens(false)).X;}}
 public static double VirtualScreenTop {get{return Logical(Screens(false)).Y;}}
 public static double VirtualScreenWidth {get{return Logical(Screens(false)).Width;}}
 public static double VirtualScreenHeight {get{return Logical(Screens(false)).Height;}}
}

// ---- Events. "x.MouseEnter+=handler" reads the hook, adds the handler and writes the hook back, which does nothing.
public sealed class Hook<T> {
 readonly Action<EventHandler<T>> add,remove;
 public Hook(Action<EventHandler<T>> add,Action<EventHandler<T>> remove=null){this.add=add;this.remove=remove;}
 public static Hook<T> operator +(Hook<T> h,EventHandler<T> a){h.add(a);return h;}
 public static Hook<T> operator -(Hook<T> h,EventHandler<T> a){if(h.remove!=null)h.remove(a);return h;}
}

public static class Extras {
 static Hook<T> Routed<T>(Interactive x,RoutedEvent<T> e,RoutingStrategies way) where T:RoutedEventArgs{return new Hook<T>(a=>x.AddHandler(e,a,way),a=>x.RemoveHandler(e,a));}
 const RoutingStrategies Up=RoutingStrategies.Bubble|RoutingStrategies.Direct,Down=RoutingStrategies.Tunnel;

 extension(Visual x){
  public Visibility Visibility {get{return x.IsVisible?Visibility.Visible:Visibility.Collapsed;}set{x.IsVisible=value==Visibility.Visible;}}
  public double ActualWidth {get{return x.Bounds.Width;}}
  public double ActualHeight {get{return x.Bounds.Height;}}
 }
 public static Point TranslatePoint(this Control x,Point p,Control to){return Avalonia.VisualExtensions.TranslatePoint(x,p,to)??p;}

 extension(StyledElement x){
  public Style Style {get{return x.Theme;}set{x.Theme=value??(Style)x.FindResource("Bare");}}
  public object FindResource(string key){
   object found;if(Application.Current.TryGetResource(key,null,out found))return found;
   throw new Exception("Missing style: "+key);
  }
 }

 extension(Control x){
  public object ToolTip {get{return Avalonia.Controls.ToolTip.GetTip(x);}set{Avalonia.Controls.ToolTip.SetTip(x,value);}}
  public ITransform LayoutTransform {get{return (x.Parent as LayoutTransformControl)?.LayoutTransform;}set{Stretch(x,value);}}
  public bool IsKeyboardFocused {get{return x.IsFocused;}}
  public bool IsKeyboardFocusWithin {get{return x.IsKeyboardFocusWithin;}}
  public Hook<PointerEventArgs> MouseEnter {get{return new Hook<PointerEventArgs>(a=>x.PointerEntered+=a,a=>x.PointerEntered-=a);}set{}}
  public Hook<PointerEventArgs> MouseLeave {get{return new Hook<PointerEventArgs>(a=>x.PointerExited+=a,a=>x.PointerExited-=a);}set{}}
  public Hook<PointerEventArgs> MouseMove {get{return new Hook<PointerEventArgs>(a=>x.PointerMoved+=a,a=>x.PointerMoved-=a);}set{}}
  public Hook<PointerPressedEventArgs> MouseLeftButtonDown {get{return Routed(x,InputElement.PointerPressedEvent,Up);}set{}}
  public Hook<PointerReleasedEventArgs> MouseLeftButtonUp {get{return Routed(x,InputElement.PointerReleasedEvent,Up);}set{}}
  public Hook<PointerPressedEventArgs> PreviewMouseLeftButtonDown {get{return Routed(x,InputElement.PointerPressedEvent,Down);}set{}}
  public Hook<PointerPressedEventArgs> PreviewMouseDown {get{return Routed(x,InputElement.PointerPressedEvent,Down);}set{}}
  public Hook<KeyEventArgs> PreviewKeyDown {get{return Routed(x,InputElement.KeyDownEvent,Down);}set{}}
  public Hook<RoutedEventArgs> GotKeyboardFocus {get{return new Hook<RoutedEventArgs>(a=>x.GotFocus+=(o,e)=>a(o,e));}set{}}
  public Hook<RoutedEventArgs> LostKeyboardFocus {get{return new Hook<RoutedEventArgs>(a=>x.LostFocus+=(o,e)=>a(o,e));}set{}}
  public Hook<EventArgs> IsVisibleChanged {get{return Changed(x,Visual.IsVisibleProperty);}set{}}
  public void SetBinding(AvaloniaProperty to,Avalonia.Data.Binding from){x.Bind(to,from);}
  public void MoveFocus(TraversalRequest to){
   var first=x.GetVisualDescendants().OfType<Control>().FirstOrDefault(c=>c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
   if(first!=null)first.Focus(PlainWindow.KeyLast?NavigationMethod.Tab:NavigationMethod.Pointer);else Dispatcher.UIThread.Post(()=>{var c=x.GetVisualDescendants().OfType<Control>().FirstOrDefault(n=>n.Focusable && n.IsEffectivelyEnabled);if(c!=null)c.Focus(PlainWindow.KeyLast?NavigationMethod.Tab:NavigationMethod.Pointer);},DispatcherPriority.Loaded);
  }
  // Only the width of a bar is ever animated.
  public void BeginAnimation(AvaloniaProperty what,DoubleAnimation how){
   x.Transitions=null;if(how==null)return;
   x.Width=how.From;x.Transitions=new Transitions{new DoubleTransition{Property=Layoutable.WidthProperty,Duration=how.Time,Easing=new CubicEaseOut()}};x.Width=how.To;
  }
 }
 extension(ToggleButton x){
  public Hook<RoutedEventArgs> Checked {get{return Turned(x,true);}set{}}
  public Hook<RoutedEventArgs> Unchecked {get{return Turned(x,false);}set{}}
 }
 extension(ScrollViewer x){
  public double VerticalOffset {get{return x.Offset.Y;}}
  public void ScrollToTop(){x.Offset=new Vector(x.Offset.X,0);}
  public void ScrollToVerticalOffset(double y){x.Offset=new Vector(x.Offset.X,y);}
 }
 extension(Popup x){
  public bool AllowsTransparency {get{return true;}set{}}
  public bool StaysOpen {get{return !x.IsLightDismissEnabled;}set{x.IsLightDismissEnabled=!value;}}
 }
 extension(RoutedEventArgs x){public object OriginalSource {get{return x.Source;}}}
 extension(ScrollChangedEventArgs x){public double VerticalChange {get{return x.OffsetDelta.Y;}}}
 extension(Avalonia.Controls.TextBox x){
  public void ScrollToHome(){x.CaretIndex=0;}
  public ScrollBarVisibility VerticalScrollBarVisibility {get{return ScrollViewer.GetVerticalScrollBarVisibility(x);}set{ScrollViewer.SetVerticalScrollBarVisibility(x,value);}}
 }
 extension(DropShadowEffect x){public double ShadowDepth {get{return x.OffsetY;}set{x.OffsetX=0;x.OffsetY=value;}}}
 extension(Rect x){
  public bool IntersectsWith(Rect other){return x.Intersects(other);}
  public bool IsEmpty {get{return x.Width<=0;}}
 }
 public static void Freeze(this Brush b){}
 public static void BeginInvoke(this Dispatcher d,Delegate a){d.Post(()=>a.DynamicInvoke());}
 public static void BeginInvoke(this Dispatcher d,Delegate a,DispatcherPriority when){d.Post(()=>a.DynamicInvoke(),when);}

 internal static Hook<EventArgs> Changed(AvaloniaObject x,AvaloniaProperty what){return new Hook<EventArgs>(a=>x.PropertyChanged+=(o,e)=>{if(e.Property==what)a(o,EventArgs.Empty);});}
 // By what it changed to, not by what it is now: an answer of no turns a switch back while the others are still being told.
 internal static Hook<RoutedEventArgs> Turned(ToggleButton x,bool on){return new Hook<RoutedEventArgs>(a=>x.PropertyChanged+=(o,e)=>{if(e.Property==ToggleButton.IsCheckedProperty && ((bool?)e.NewValue==true)==on)a(o,new RoutedEventArgs());});}
 // Avalonia scales a control through a parent made for it.
 static void Stretch(Control x,ITransform by){
  // A menu has a window of its own and no parent, so its text is made larger instead.
  if(x is ContextMenu menu){menu.FontSize=14*(by==null?1:by.Value.M11);return;}
  var around=x.Parent as LayoutTransformControl;
  if(around==null){
   if(by==null)return;
   var holder=x.Parent as ContentControl;if(holder==null)throw new Exception("Set the content first.");
   holder.Content=null;around=new LayoutTransformControl{Child=x};holder.Content=around;
  }
  around.LayoutTransform=by;
 }
}
public static class Transform {public static readonly ITransform Identity=null;}

public sealed class CubicEase {public EasingMode EasingMode;}
public enum EasingMode {EaseOut}
public sealed class DoubleAnimation {
 public readonly double From,To;public readonly TimeSpan Time;public CubicEase EasingFunction;
 public DoubleAnimation(double from,double to,TimeSpan time){From=from;To=to;Time=time;}
}

// ---- Controls
// Empty rather than null, as the pages expect.
public class Field:Avalonia.Controls.TextBox {
 public Field(){Text="";}
 // At once, as in Windows. Avalonia's own comes later, and then also tells about the text a page was opened with.
 public new event EventHandler TextChanged;
 protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e){base.OnPropertyChanged(e);if(e.Property==TextProperty && TextChanged!=null)TextChanged(this,EventArgs.Empty);}
 protected override Type StyleKeyOverride {get{return typeof(Avalonia.Controls.TextBox);}}
}
public sealed class PasswordBox:Field {
 public PasswordBox(){PasswordChar='●';}
 public string Password {get{return Text??"";}set{Text=value;}}
}

public class PlainWindow:Avalonia.Controls.Window {
 public static PlainWindow Main;
 protected override Type StyleKeyOverride {get{return typeof(Avalonia.Controls.Window);}}
 public new PlainWindow Owner;
 PointerPressedEventArgs pressed;
 // The ring around what has the keyboard is only for people who use it.
 internal static bool KeyLast;
 public PlainWindow(){
  AddHandler(KeyDownEvent,(o,e)=>{Keyboard.Modifiers=e.KeyModifiers;KeyLast=true;},RoutingStrategies.Tunnel,true);
  AddHandler(PointerPressedEvent,(o,e)=>{pressed=e;KeyLast=false;},RoutingStrategies.Tunnel,true);
  PositionChanged+=(o,e)=>{if(LocationChanged!=null)LocationChanged(o,EventArgs.Empty);Moved();};
  Resized+=(o,e)=>Moved();
 }
 public WindowStyle WindowStyle {set{if(value==WindowStyle.None)WindowDecorations=Avalonia.Controls.WindowDecorations.None;}}
 public bool AllowsTransparency {set{if(value)TransparencyLevelHint=new[]{WindowTransparencyLevel.Transparent};}}
 public ResizeMode ResizeMode {set{CanResize=value!=ResizeMode.NoResize;}}
 public double Left {get{return Position.X/DesktopScaling;}set{Position=new PixelPoint((int)(value*DesktopScaling),Position.Y);}}
 public double Top {get{return Position.Y/DesktopScaling;}set{Position=new PixelPoint(Position.X,(int)(value*DesktopScaling));}}
 // Avalonia only tells where the window is now, also while it is maximised or minimised. So the last normal place is remembered.
 Rect normal;Rect Here {get{return new Rect(Left,Top,Bounds.Width,Bounds.Height);}}
 public Rect RestoreBounds {get{return WindowState==WindowState.Normal || normal.IsEmpty?Here:normal;}set{normal=value;}}
 // A little later: the size changes before the window says that it is maximised.
 void Moved(){Dispatcher.UIThread.Post(()=>{if(IsVisible && WindowState==WindowState.Normal)normal=Here;},DispatcherPriority.Background);}
 public Hook<EventArgs> StateChanged {get{return Extras.Changed(this,WindowStateProperty);}set{}}
 public Hook<EventArgs> ContentRendered {get{return new Hook<EventArgs>(a=>Opened+=(o,e)=>a(o,e));}set{}}
 public event EventHandler LocationChanged;
 public void DragMove(){if(pressed!=null)BeginMoveDrag(pressed);}
 public object FindName(string name){return this.FindControl<Control>(name);}
 // The pages wait for the answer. The rest of the app goes on meanwhile.
 public void ShowDialog(){
  var wait=new DispatcherFrame();Closed+=(o,e)=>wait.Continue=false;
  var over=Owner??(Main!=null && Main.IsVisible?Main:null);
  // Not every desktop gives a new window the keyboard, and Enter and Escape belong to the question.
  Focusable=true;Opened+=(o,e)=>{Activate();if(FocusManager!=null && FocusManager.GetFocusedElement()==null)Focus();};
  if(over!=null){_=ShowDialog(over);}else Show();
  Dispatcher.UIThread.PushFrame(wait);
 }
}

// ---- Drawing. Avalonia gives back each clip or transform as something to dispose. The pages say Pop instead.
public sealed class Sketch:IDisposable {
 readonly Avalonia.Media.DrawingContext to;readonly bool own;
 readonly Stack<Avalonia.Media.DrawingContext.PushedState> pushed=new Stack<Avalonia.Media.DrawingContext.PushedState>();
 readonly Action after;
 public Sketch(Avalonia.Media.DrawingContext to,bool own=false,Action after=null){this.to=to;this.own=own;this.after=after;}
 public void DrawRectangle(IBrush fill,IPen pen,Rect r){to.DrawRectangle(fill,pen,r);}
 public void DrawRoundedRectangle(IBrush fill,IPen pen,Rect r,double x,double y){to.DrawRectangle(fill,pen,r,x,y);}
 public void DrawEllipse(IBrush fill,IPen pen,Point at,double x,double y){to.DrawEllipse(fill,pen,at,x,y);}
 public void DrawGeometry(IBrush fill,IPen pen,Outline shape){to.DrawGeometry(fill,pen,shape.Shape);}
 public void DrawText(FormattedText text,Point at){to.DrawText(text,at);}
 public void DrawDrawing(SketchGroup group){group.Drawing.Draw(to);}
 public void PushClip(Geometry shape){pushed.Push(to.PushGeometryClip(shape));}
 public void PushTransform(MatrixTransform by){pushed.Push(to.PushTransform(by.Value));}
 public void PushOpacityMask(IBrush mask,Rect over){pushed.Push(to.PushOpacityMask(mask,over));}
 public void Pop(){pushed.Pop().Dispose();}
 public void Dispose(){while(pushed.Count>0)Pop();if(own)to.Dispose();if(after!=null)after();}
}
public sealed class SketchGroup {
 public readonly Avalonia.Media.DrawingGroup Drawing=new Avalonia.Media.DrawingGroup();
 public Sketch Open(){return new Sketch(Drawing.Open(),true);}
}
public sealed class MatrixTransform {public readonly Matrix Value;public MatrixTransform(double a,double b,double c,double d,double x,double y){Value=new Matrix(a,b,c,d,x,y);}}
public sealed class Outline {
 public readonly Avalonia.Media.StreamGeometry Shape=new Avalonia.Media.StreamGeometry();
 public Nib Open(){return new Nib(Shape.Open());}
 public sealed class Nib:IDisposable {
  readonly StreamGeometryContext to;bool open;
  public Nib(StreamGeometryContext to){this.to=to;}
  public void BeginFigure(Point at,bool filled,bool closed){End();to.BeginFigure(at,filled);open=true;}
  public void LineTo(Point p,bool stroked,bool smooth){to.LineTo(p);}
  void End(){if(open)to.EndFigure(false);open=false;}
  public void Dispose(){End();to.Dispose();}
 }
}
// A control that draws itself in OnRender.
public abstract class Drawn:Control {
 protected double ActualWidth {get{return Bounds.Width;}}
 protected double ActualHeight {get{return Bounds.Height;}}
 protected virtual void OnRender(Sketch dc){}
 public sealed override void Render(Avalonia.Media.DrawingContext to){using(var dc=new Sketch(to))OnRender(dc);}
 protected virtual int VisualChildrenCount {get{return 0;}}
 protected virtual Visual GetVisualChild(int index){return null;}
 protected void AddVisualChild(Control c){VisualChildren.Add(c);}
 protected override Size ArrangeOverride(Size size){foreach(var c in VisualChildren.OfType<Control>())c.Arrange(new Rect(size));return size;}
 protected override void OnSizeChanged(SizeChangedEventArgs e){base.OnSizeChanged(e);InvalidateVisual();}
}
// A layer that keeps what was drawn on it last.
public sealed class DrawingVisual:Control {
 Avalonia.Media.DrawingGroup drawing;
 public DrawingVisual(){IsHitTestVisible=false;}
 public Sketch RenderOpen(){var next=new Avalonia.Media.DrawingGroup();return new Sketch(next.Open(),true,()=>{drawing=next;Dispatcher.UIThread.Post(InvalidateVisual);});}
 public override void Render(Avalonia.Media.DrawingContext to){if(drawing!=null)drawing.Draw(to);}
}

// ---- JSON, with the types the pages know from Windows: int, long or decimal, object[] and Map
public sealed class JavaScriptSerializer {
 static readonly JsonSerializerOptions Loose=new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,IncludeFields=true};
 public string Serialize(object o){return JsonSerializer.Serialize(o,Loose);}
 static object Plain(JsonElement e){
  switch(e.ValueKind){
   case JsonValueKind.Object:var m=new Dictionary<string,object>();foreach(var p in e.EnumerateObject())m[p.Name]=Plain(p.Value);return m;
   case JsonValueKind.Array:return e.EnumerateArray().Select(Plain).ToArray();
   case JsonValueKind.String:return e.GetString();
   case JsonValueKind.True:return true;
   case JsonValueKind.False:return false;
   // A whole number can come as 32.0. The pages expect whole numbers without a point.
   case JsonValueKind.Number:int i;long l;decimal d;
    if(e.TryGetInt32(out i))return i;if(e.TryGetInt64(out l))return l;if(!e.TryGetDecimal(out d))return e.GetDouble();
    if(d!=Math.Truncate(d) || Math.Abs(d)>long.MaxValue)return d;
    return Math.Abs(d)<=int.MaxValue?(object)(int)d:(long)d;
  }
  return null;
 }
 public T Deserialize<T>(string raw){
  if(string.IsNullOrEmpty(raw))return default(T);
  object o;using(var doc=JsonDocument.Parse(raw))o=Plain(doc.RootElement);
  if(o==null)return default(T);
  if(o is T)return (T)o;
  if(typeof(T)==typeof(List<Dictionary<string,object>>))return (T)(object)((object[])o).Cast<Dictionary<string,object>>().ToList();
  if(typeof(T)==typeof(string[]))return (T)(object)((object[])o).Cast<string>().ToArray();
  if(typeof(T)==typeof(List<string>))return (T)(object)((object[])o).Cast<string>().ToList();
  return JsonSerializer.Deserialize<T>(raw,Loose);
 }
 public object DeserializeObject(string raw){return Deserialize<object>(raw);}
}

public static class MessageBox {public static void Show(string text,string title){Console.Error.WriteLine(title+": "+text);}}
}

// ---- Saved values: a file per value, in the folders the engine uses (Places in the engine)
namespace Microsoft.Win32 {
public enum RegistryValueOptions {DoNotExpandEnvironmentNames}
public enum RegistryValueKind {String}
public sealed class RegistryKey:IDisposable {
 readonly string at,folder;
 internal RegistryKey(string at){this.at=at;folder=Folder(at);}
 static string Settings {get{return Places.Settings;}}
 static string Folder(string at){
  switch(at.ToLowerInvariant()){
   case @"hkey_current_user\software\hopscura":return Settings;
   case @"hkey_current_user\software\hopscura\profiles":return Places.Profiles;
   case @"hkey_local_machine\software\hopscura":return Places.Machine;
  }
  return null;
 }
 string FileOf(string name){
  if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[A-Za-z0-9_-]{1,64}\z"))throw new Exception("Not a setting: "+name);
  return Files().FirstOrDefault(f=>Path.GetFileNameWithoutExtension(f).Equals(name,StringComparison.OrdinalIgnoreCase))??Path.Combine(folder,name+".json");
 }
 IEnumerable<string> Files(){return folder==null || !Directory.Exists(folder)?new string[0]:Directory.EnumerateFiles(folder,"*.json");}
 public string[] GetValueNames(){return Files().Select(Path.GetFileNameWithoutExtension).ToArray();}
 public object GetValue(string name){return GetValue(name,null);}
 public object GetValue(string name,object fallback){
  if(folder==null || string.IsNullOrEmpty(name))return fallback;
  try{return File.ReadAllText(FileOf(name));}catch(FileNotFoundException){return fallback;}catch(DirectoryNotFoundException){return fallback;}
 }
 public void SetValue(string name,object value){
  if(folder==null)throw new Exception("This cannot be saved here.");
  Hold(folder);string to=FileOf(name),next=to+"."+Environment.ProcessId+".tmp";
  try{File.WriteAllText(next,value.ToString());File.Move(next,to,true);}finally{File.Delete(next);}
 }
 public void DeleteValue(string name){if(folder!=null)File.Delete(FileOf(name));}
 public void DeleteValue(string name,bool complain){DeleteValue(name);}
 public RegistryKey OpenSubKey(string name,bool write=false){var k=new RegistryKey(at+@"\"+name);return k.folder!=null && Directory.Exists(k.folder)?k:null;}
 public RegistryKey CreateSubKey(string name){var k=new RegistryKey(at+@"\"+name);if(k.folder==null)throw new Exception("This cannot be saved on Linux.");Hold(k.folder);return k;}
 public void DeleteSubKeyTree(string name,bool complain){
  var k=new RegistryKey(at+@"\"+name);if(k.folder==null)return;
  foreach(var f in k.Files().ToList())File.Delete(f);
  if(k.folder==Settings)DeleteSubKeyTree(name+@"\Profiles",false);
 }
 // Only this user can look inside.
 public static void Hold(string folder){Hopscura.Files.Hold(folder);}
 public void Dispose(){}
}
public static class Registry {
 public static readonly RegistryKey CurrentUser=new RegistryKey("HKEY_CURRENT_USER"),LocalMachine=new RegistryKey("HKEY_LOCAL_MACHINE");
 // The few things the pages ask of Windows itself have an answer here too.
 public static object GetValue(string key,string name,object fallback){
  if(name=="AppsUseLightTheme")return Application.Current!=null && Application.Current.PlatformSettings!=null && Application.Current.PlatformSettings.GetColorValues().ThemeVariant==Avalonia.Platform.PlatformThemeVariant.Light?1:0;
  if(key.EndsWith(@"\Geo"))return Home.Country();
  if(name=="TextScaleFactor")return Os.Win?WindowsRegistry.TextScale():fallback;
  return new RegistryKey(key).GetValue(name,fallback);
 }
 public static void SetValue(string key,string name,object value){new RegistryKey(key).SetValue(name,value);}
}
static class Home {
 public static void Forget(){Countries.Forget();}
 // "" when the time zone has none, so that a guess from the language never decides which servers are left out.
 public static string Country(){bool guessed;string code=Countries.Home(out guessed);return guessed?"":code;}
}
}

// ---- The tray icon and its menu, as the pages fill them
namespace System.Windows.Forms {
public enum ToolTipIcon {None,Info,Warning}
public class ToolStripItem {public string Text="",ToolTipText;public bool Enabled=true;public EventHandler Click;}
public sealed class ToolStripSeparator:ToolStripItem {}
public sealed class ToolStripMenuItem:ToolStripItem {
 public bool Checked;public readonly ToolStripItemCollection DropDownItems=new ToolStripItemCollection();
 public ToolStripMenuItem(string text){Text=text;}
}
public sealed class ToolStripItemCollection:List<ToolStripItem> {
 public new ToolStripItem Add(ToolStripItem item){base.Add(item);return item;}
 public ToolStripItem Add(string text,object image,EventHandler click){return Add(new ToolStripMenuItem(text){Click=click});}
 public void Into(NativeMenu menu){
  menu.Items.Clear();
  foreach(var i in this){
   var item=i as ToolStripMenuItem;if(item==null){menu.Items.Add(new NativeMenuItemSeparator());continue;}
   var made=new NativeMenuItem(item.Text.Replace("&&","&")){IsEnabled=item.Enabled};
   if(item.Checked){made.ToggleType=MenuItemToggleType.Radio;made.IsChecked=true;}
   made.Click+=(o,e)=>{if(item.Click!=null)item.Click(o,e);};
   if(item.DropDownItems.Count>0){made.Menu=new NativeMenu();item.DropDownItems.Into(made.Menu);}
   menu.Items.Add(made);
  }
 }
}
public sealed class NotifyIcon:IDisposable {
 readonly TrayIcon icon=new TrayIcon{Menu=new NativeMenu()};
 public NotifyIcon(){TrayIcon.SetIcons(Application.Current,new TrayIcons{icon});icon.Clicked+=(o,e)=>{if(Click!=null)Click();};}
 public Action Click,BalloonTipClicked;
 public string Text {set{icon.ToolTipText=value;}}
 public WindowIcon Icon {set{icon.Icon=value;}}
 public bool Visible {set{icon.IsVisible=value;}}
 public void Fill(ToolStripItemCollection items){items.Into(icon.Menu);}
 // The desktop's own notifications, over its message bus. Without them it says nothing, as the footer has it too.
 const string Bubbles="org.freedesktop.Notifications",BubblesAt="/org/freedesktop/Notifications";
 System.Threading.Tasks.Task<Tmds.DBus.Protocol.DBusConnection> bus;uint last;
 async System.Threading.Tasks.Task<Tmds.DBus.Protocol.DBusConnection> Connect(){
  var to=new Tmds.DBus.Protocol.DBusConnection(Tmds.DBus.Protocol.DBusAddress.Session);await to.ConnectAsync();
  await to.AddMatchAsync(new Tmds.DBus.Protocol.MatchRule{Type=Tmds.DBus.Protocol.MessageType.Signal,Interface=Bubbles,Path=BubblesAt,Member="ActionInvoked"},
   (m,o)=>m.GetBodyReader().ReadUInt32(),
   (Exception e,uint id,object o,object x)=>{if(e==null)Dispatcher.UIThread.Post(()=>{if(id==last && BalloonTipClicked!=null){last=0;BalloonTipClicked();}});},
   Tmds.DBus.Protocol.ObserverFlags.None,null,null,false);
  return to;
 }
 static Tmds.DBus.Protocol.MessageBuffer Bubble(Tmds.DBus.Protocol.DBusConnection to,int time,string title,string text){
  using var w=to.GetMessageWriter();
  w.WriteMethodCallHeader(Bubbles,BubblesAt,Bubbles,"Notify","susssasa{sv}i",Tmds.DBus.Protocol.MessageFlags.None);
  w.WriteString("Hopscura");w.WriteUInt32(0);w.WriteString("hopscura");w.WriteString(title);
  w.WriteString(text.Replace("&","&amp;").Replace("<","&lt;"));               // Some desktops read it as markup.
  w.WriteArray(new[]{"default","Open"});w.WriteDictionary(new Dictionary<string,Tmds.DBus.Protocol.VariantValue>{{"desktop-entry","hopscura"}});w.WriteInt32(time);
  return w.CreateMessage();
 }
 public async void ShowBalloonTip(int time,string title,string text,ToolTipIcon kind){
  if(!Os.Linux){Toast.Show(time,title,text,()=>{if(BalloonTipClicked!=null)BalloonTipClicked();});return;}
  try{
   if(bus==null || bus.IsFaulted)bus=Connect();
   var to=await bus;last=await to.CallMethodAsync(Bubble(to,time,title,text),(m,o)=>m.GetBodyReader().ReadUInt32(),null);
  }catch(Exception e){Console.Error.WriteLine("No notification: "+e.GetType().Name);bus=null;}
 }
 public void Dispose(){icon.Dispose();}
}
}
namespace Hopscura {
// ---- Files and the clipboard. These wait for the answer, as on Windows.
public static class Wait {
 public static T For<T>(System.Threading.Tasks.Task<T> t){
  var frame=new DispatcherFrame();t.ContinueWith(x=>Dispatcher.UIThread.Post(()=>frame.Continue=false));
  if(!t.IsCompleted)Dispatcher.UIThread.PushFrame(frame);
  return t.GetAwaiter().GetResult();
 }
}
public abstract class FileDialog {
 public string FileName="",Filter="";public bool AddExtension;
 protected Avalonia.Platform.Storage.FilePickerFileType[] Types {get{var p=Filter.Split('|');return new[]{new Avalonia.Platform.Storage.FilePickerFileType(p[0]){Patterns=p[1].Split(';')}};}}
 protected bool? Got(Avalonia.Platform.Storage.IStorageFile f){if(f==null)return false;FileName=Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f);return FileName!=null;}
}
public sealed class SaveFileDialog:FileDialog {public bool? ShowDialog(PlainWindow over){return Got(Wait.For(over.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions{SuggestedFileName=FileName,FileTypeChoices=Types})));}}
public sealed class OpenFileDialog:FileDialog {public bool? ShowDialog(PlainWindow over){return Got(Wait.For(over.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions{FileTypeFilter=Types})).FirstOrDefault());}}
public static class Clipboard {public static void SetText(string text){_=Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(PlainWindow.Main.Clipboard,text);}}
}

namespace Hopscura {
// A message in the corner of the screen, where the system has none of its own for a program like this.
public static class Toast {
 static PlainWindow open;
 public static void Show(int ms,string title,string text,Action pressed){
  if(open!=null)open.Close();
  Func<string,string,IBrush> shade=(dark,light)=>new SolidColorBrush(Color.Parse(Application.Current.ActualThemeVariant==Avalonia.Styling.ThemeVariant.Light?light:dark));
  var words=new StackPanel{Spacing=4};words.Children.Add(new TextBlock{Text=title,FontWeight=FontWeight.SemiBold,FontSize=14,Foreground=shade("#F8F7F6","#1E1B1A")});words.Children.Add(new TextBlock{Text=text,FontSize=13,TextWrapping=TextWrapping.Wrap,Foreground=shade("#B5B2B4","#5F5A57")});
  var w=open=new PlainWindow{Title="Hopscura",WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,ShowActivated=false,Topmost=true,Background=Brushes.Transparent,SizeToContent=SizeToContent.Height,Width=360,
   Content=new Border{Margin=new Thickness(8),Padding=new Thickness(16,12,16,14),CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1),Background=shade("#242426","#FFFFFF"),BorderBrush=shade("#454447","#C9C3BE"),Child=words}};
  w.PointerPressed+=(o,e)=>{w.Close();if(pressed!=null)pressed();};w.Closed+=(o,e)=>{if(open==w)open=null;};
  w.Opened+=(o,e)=>{var room=SystemParameters.WorkArea;w.Left=room.Right-w.Bounds.Width-8;w.Top=room.Bottom-w.Bounds.Height-8;};
  w.Show();DispatcherTimer.RunOnce(()=>{if(open==w)w.Close();},TimeSpan.FromMilliseconds(ms));
 }
}
}
