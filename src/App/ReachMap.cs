using System;
using System.Collections.Generic;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The cities where a profile can exit, on a small map like the one on Overview.
sealed class ReachMap : Drawn {
 static readonly Brush Inland=Desktop.B("#2A2827"),Coast=Desktop.B("#6B6660"),Lit=Desktop.B("#FF6A33");
 RouteMap.Place[] places=new RouteMap.Place[0];const double Cell=5;
 public void Show(IEnumerable<RouteMap.Place> all){places=all.ToArray();InvalidateVisual();}
 protected override void OnRender(DrawingContext dc){
  double w=ActualWidth,h=ActualHeight;if(w<100 || h<60 || places.Length==0)return;
  double west=places.Min(p=>p.Lon),east=places.Max(p=>p.Lon),south=places.Min(p=>p.Lat),north=places.Max(p=>p.Lat);
  double midLon=(west+east)/2,midLat=(south+north)/2,squeeze=Math.Max(.55,Math.Cos(midLat*Math.PI/180));
  // All of them fit, with land around them. Closer than this, the outlines are too rough to recognise.
  double scale=Math.Min(9,Math.Min(h*.72/Math.Max(1,north-south),w*.86/Math.Max(1,(east-west)*squeeze)));
  int across=(int)Math.Ceiling(w/Cell),down=(int)Math.Ceiling(h/Cell);
  Func<int,bool[]> row=r=>RouteMap.Row(midLat-((r+.5)*Cell-h/2)/scale,across+2,c=>midLon+((c-.5)*Cell-w/2)/(scale*squeeze));      // One more at each side, for the coast.
  var above=row(-1);var now=row(0);
  for(int r=0;r<down;r++){
   var below=row(r+1);
   for(int c=0;c<across;c++)if(now[c+1])dc.DrawRectangle(now[c] && now[c+2] && above[c+1] && below[c+1]?Inland:Coast,null,new Rect(c*Cell,r*Cell,Cell-1,Cell-1));
   above=now;now=below;
  }
  // A few are larger, so they are easy to find.
  double size=places.Length>12?Cell:Cell*2;
  foreach(var p in places){double x=Math.Floor((w/2+(p.Lon-midLon)*scale*squeeze)/Cell)*Cell,y=Math.Floor((h/2-(p.Lat-midLat)*scale)/Cell)*Cell;dc.DrawRectangle(Lit,null,new Rect(x,y,size-1,size-1));}
 }
}
partial class Desktop {
 // The cities where a profile can exit, as the helper chooses them. None until it has saved the lists once.
 List<string> ReachOf(Map p){
  string where=S(p,"where"),home=Home();bool owned=Yes(p,"owned");var avoid=HostList(S(p,"hosts"));var rows=HostExits();
  if(rows.Count==0 && !owned && avoid.Length==0)rows=ExitServers().Select(x=>new[]{x.Code.ToUpperInvariant(),"","",x.Key}).ToList();
  // A city where every server is one you never use.
  var refused=new HashSet<string>(Blocked().Select(f=>S(f,"id")));var shut=new HashSet<string>(ExitServers().GroupBy(x=>x.Key).Where(g=>g.All(x=>refused.Contains(x.Id))).Select(g=>g.Key));
  var never=S(p,"exclude").Split(',');var only=where=="Countries"?ExitsOf(p).Split(',').Where(c=>c!="").ToArray():new string[0];
  return rows.Where(x=>!never.Contains(x[0]) && (!owned || x[2]!="") && (avoid.Length==0 || (x[1]!="" && !avoid.Contains(x[1],StringComparer.OrdinalIgnoreCase)))
   && (only.Length>0?only.Contains(x[0]) || only.Contains(x[3]):where=="Exclude" || (x[0]==home)==(where=="Local"))).Select(x=>x[3]).Where(k=>k!="" && !shut.Contains(k)).Distinct().ToList();
 }
 static string Count(int n,string one,string many){return n+" "+(n==1?one:many);}
 readonly List<Grid> reachMaps=new List<Grid>();
 const int FewFlags=5;
 // At the top of a profile's card, from edge to edge.
 void ReachCard(DockPanel card,Map p){
  LoadPlaces();var at=ReachOf(p).Where(k=>cities!=null && cities.ContainsKey(k)).ToList();if(at.Count==0)return;
  var box=new Grid{Height=0,IsVisible=false,ClipToBounds=true,Margin=new Thickness(-21,-15,-21,14)};Add(card,box);DockPanel.SetDock(box,Dock.Top);reachMaps.Add(box);
  var map=Add(box,new ReachMap{IsHitTestVisible=false});RenderOptions.SetEdgeMode(map,EdgeMode.Aliased);map.Show(at.Select(k=>cities[k]));
  var lands=at.Select(k=>k.Substring(0,2).ToUpperInvariant()).Distinct().OrderBy(CountryName).ToList();
  string says=Count(at.Count,"city","cities")+" in "+Count(lands.Count,"country","countries");Named(map,"Map of where it can exit: "+says);
  var line=new StackPanel{Orientation=Orientation.Horizontal};if(lands.Count<=FewFlags)foreach(var l in lands)Add(line,new FlagMark(21){Code=l,Margin=new Thickness(0,0,6,0)});
  Text(line,says,13,"#CFC9C0").Margin=new Thickness(lands.Count<=FewFlags?4:0,0,0,0);
  Add(box,new Border{Child=line,Background=B("#000000"),CornerRadius=new CornerRadius(6),Padding=new Thickness(9,4,9,5),Margin=new Thickness(21,0,0,8),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom});
 }
 const double LeastReach=110,MostReach=420;
 // The maps share the room that the cards leave. Without enough of it there are none, so nobody has to scroll for them.
 void FillReach(){
  if(page!=1 || editor!=null || reachMaps.Count==0 || !content.IsVisible)return;
  var cards=useCards.Values.ToList();int lines=cards.Select(c=>Math.Round(c.Bounds.Y)).Distinct().Count();if(lines==0 || cards[0].Bounds.Width<1)return;
  double now=reachMaps[0].IsVisible?reachMaps[0].Height+14:0,rest=content.DesiredSize.Height-now*lines,room=Find<ScrollViewer>("Scroll").Viewport.Height-15-rest;
  double high=Math.Min(Math.Min(MostReach,cards[0].Bounds.Width*.6),Math.Floor(room/lines)-14);bool fits=high>=LeastReach;
  foreach(var m in reachMaps)if(m.IsVisible!=fits || (fits && Math.Abs(m.Height-high)>=1)){m.IsVisible=fits;m.Height=fits?high:0;}
 }
}
