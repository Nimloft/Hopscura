using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// The route on a map: this PC's country, the relay and the exit. Drawn from server lists already on this PC.
// Outlines are a rough sketch in longitude, latitude pairs, only good enough for a map of large cells.
sealed class RouteMap : Drawn {
 public sealed class Place {public string Name,Land="";public double Lat,Lon;}
 const double Closest=50;                              // Pixels for each degree.
 static readonly string[] Outlines={
  "-168,66 -162,70 -156,71 -141,70 -128,70 -115,68 -108,68 -95,69 -94,72 -85,70 -82,67 -87,64 -94,61 -94,58 -88,56.5 -82,55 -80,51.5 -78.5,52 -77,56 -78,60 -75,62.3 -70,61 -67,58.5 -64,60 -61,56 -56,52.5 -60,50 -66,50 -65,48 -61,46 -66,44 -70,43.5 -70.5,41.5 -74,40.5 -76,37 -76,35 -81,31.5 -80,27 -80.5,25.2 -82,27 -83,30 -89,30 -94,29.5 -97,27.5 -97.5,22 -95,18.5 -91,18.7 -90,21 -87,21.3 -88,16 -83.5,15 -83.5,11 -79.5,9.4 -77.5,8.5 -78,7.5 -80,7.3 -83,8.3 -85.8,10.5 -87.6,13 -93.5,15.8 -97,15.8 -101.5,17.7 -105.5,20 -105.5,22.5 -109.2,26 -112.5,30 -114.7,31.6 -112,27.5 -109.6,23 -112,25 -115,28.5 -117,32.5 -120.6,34.6 -122.5,37.5 -124.2,40.5 -124,46 -123,49 -128,51.5 -131,55 -135,58.5 -140,59.8 -146,60.7 -151,59.5 -156,57.5 -163,54.8 -158,58.5 -162,59 -165,61.5 -161,64 -166,64.5",
  "-73,78 -60,76 -55,71 -53,66 -48,61 -43,60 -40,65 -25,70 -20,75 -20,80 -60,82",
  "-80,73.5 -72,71 -62,66.5 -66,62.5 -73,64.5 -73,68 -82,70 -88,72","-117,73 -105,72.5 -102,69.5 -113,68.7 -117,70.5",
  "-77.5,8.5 -75,11 -72,12 -68,11 -62,10.5 -57,6 -51,4.5 -50,0 -44,-2.5 -38,-4 -35,-7 -37,-12 -39,-17 -41,-22 -48,-26 -49,-29 -54,-34.5 -58,-34.5 -57,-38 -62,-39 -65,-42 -66,-46 -69,-51 -68,-54.8 -74,-52 -75,-47 -73,-40 -71.5,-30 -70,-18.5 -76,-14 -79.5,-8 -81,-5 -80,-2 -80,1 -77.5,4",
  "-84.5,22 -80,23 -74.5,20.2 -77.5,20 -82,22.3","-74,19.8 -68.5,18.7 -71,17.8 -74,18.3",
  "-6,35.8 10,37.3 11,33.5 20,31 25,31.7 33,31 35.5,24 37.3,20 43,11.7 51,11.8 48,5 41,-2 39,-7 40.7,-15 35,-20 35.5,-24 32.8,-28 27,-33.8 20,-34.8 18,-32 15,-27 12,-17.5 13.5,-11 9,-1 9.5,4 5,5.5 -2,4.8 -8,4.5 -13,8.5 -17,14.7 -16.5,20 -13,27.8 -9.5,31",
  "49.3,-12 50.4,-16 47,-25 44,-25 44.3,-17",
  "-9.3,43.2 -8.3,43.6 -7,43.7 -5.8,43.6 -3.8,43.5 -1.8,43.4 -1.4,44.2 -1.2,45.4 -1.1,46 -2,46.8 -2.3,47.2 -3.1,47.6 -4.3,47.8 -4.7,48.1 -4.7,48.5 -3.5,48.8 -2.7,48.6 -1.5,48.6 -1.6,49.2 -1.9,49.7 -1.3,49.7 -1.1,49.35 0.1,49.4 0.2,49.7 1.2,50 1.6,50.3 1.6,50.9 2.5,51.1 3.4,51.4 4,51.8 4.3,52.2 4.7,52.9 5.1,52.9 5.1,52.4 5.8,52.5 5.5,53 5.4,53.2 6.9,53.4 7.1,53.7 8,53.7 8.4,53.5 8.6,53.9 8.9,53.9 8.8,54.4 8.6,54.9 8.1,55.5 8.1,56.6 8.6,57.1 9.6,57.2 10.6,57.7 10.5,57.2 10.3,56.7 10.9,56.4 10.3,56.1 9.8,55.7 9.6,55.2 10,54.7 10.9,54.4 10.8,54 11.5,54 12.5,54.4 13.5,54.5 14.2,53.9 16.2,54.3 18.3,54.8 18.7,54.4 19.8,54.5 20,54.9 21,55.2 21,56.9 21.7,57.5 22.6,57.7 23.2,57.1 24.1,57 24.4,57.3 24.3,58.3 23.6,58.7 23.5,59.2 24.8,59.5 26.5,59.6 28,59.5 30,59.9 28.5,60.5 27,60.5 25,60.2 23,59.9 21.5,60.6 21.4,61.5 21.3,62.6 22.8,63.6 25.3,65 24.2,65.8 22.2,65.7 21.3,64.7 19.5,63.4 17.7,62.4 17.2,61 17.4,60.6 18.8,59.9 18.2,59.1 17,58.6 16.6,57.5 16.4,56.6 15.9,56.1 14.6,56.1 14.3,55.5 12.9,55.5 12.6,56.2 12,57.5 11.3,58.4 11,59.1 10.6,59.6 10.3,59.1 9.2,58.7 7.2,58 5.7,58.7 5.3,59.5 5,61 5.2,62 7.5,63.1 9.5,63.8 11,65 15,68.5 25,71 31,70 41,67.5 40,66 35,66.5 38,64 44,66 44,68.5 54,68.5 60,69 68,68.5 68,72 74,72.5 80,72.5 87,75 100,76.5 105,77.5 113,74 130,71 140,72.5 160,70 170,69.5 180,68.8 180,65 177.5,62.5 170,60 163,59.5 163,56 157,51 156,57 163,62 155,59.3 143,59.3 135.5,54.7 141,53 140,48 135,43.5 130.5,42.5 127.5,39.8 129.4,37 129,35.2 126.5,34.5 126.5,37.5 125,39.6 121.5,39 121.5,40.8 118,39 122.4,37 119.3,35 121.8,31.5 121.5,28 117,23.5 110.5,21 106.5,20 106,18 109.3,13 107,10.4 105,8.6 105,10.5 102,12.5 100.5,13.5 99.3,10 103.5,4 104,1.3 101,3 98.3,8 98.6,13 97.5,16.5 94.3,16 94,19 91.5,22.6 87,21.5 82.3,16.5 80,15 80,11 77.5,8 75,12 72.8,19 72.5,21.3 69.5,21.5 67,25 61,25.2 57,26.8 51.5,27.8 48.5,30 50.5,26.5 51.5,25 54.5,24.2 56.3,26 59.8,22.4 55,17.5 45,12.8 43,13 42.5,16.5 39,21.5 35,28 34.3,31.3 36,36.5 30.5,36.6 27,37 26.5,40 29,41.2 35,42 41.5,41.5 37.5,45 39,47.2 35,46.3 33.5,44.5 31,46.6 28,43.5 28.5,41.3 24,40.8 23.9,40 22.7,40.4 22.7,39.5 23.3,39 24,37.7 22.9,37.4 22.5,36.5 21.7,36.8 21.2,37.7 21.1,38.3 20.2,39.6 19.4,40.4 19.4,41.4 19.3,41.9 18.5,42.4 17.2,43 16.2,43.5 15.2,44.2 14.8,45.1 14.2,45.3 13.9,44.8 13.5,45.5 13.8,45.7 12.4,45.4 12.4,44.9 12.3,44.3 13.6,43.5 14.2,42.5 15.1,41.95 16.1,41.9 15.9,41.5 17,41.1 18.5,40.1 18,40 17.2,40.5 16.6,39.8 17.1,39 16.5,38.4 16,37.9 15.7,38 16.1,38.7 15.6,40 14.6,40.6 14,40.9 12.6,41.4 11.9,42.1 10.6,42.9 10.2,43.9 8.9,44.4 7.6,43.8 6.6,43.1 5,43.4 4,43.5 3.1,43 3.2,41.9 2.2,41.4 0.9,41 -0.3,39.5 0.1,38.7 -0.7,37.7 -2,36.8 -4.4,36.7 -5.6,36 -6.4,36.7 -7.5,37.1 -8.9,37 -8.8,38.3 -9.4,38.8 -8.9,40.2 -8.8,41.6 -8.9,42.6",
  "-5.6,50.1 -4.2,50.35 -3.5,50.3 -2.9,50.7 -1.9,50.65 -0.8,50.75 0.3,50.8 1,50.95 1.4,51.3 0.6,51.5 1.2,51.8 1.7,52.6 1.2,52.95 0.3,52.85 0.2,53.2 -0.1,53.7 -0.2,54.1 -1.2,54.65 -1.6,55.4 -2.1,55.9 -3.2,56 -2.7,56.3 -2.1,57.1 -1.8,57.6 -3.5,57.7 -4,57.9 -3.1,58.6 -5,58.6 -5.8,57.5 -5.5,56.3 -4.8,55.9 -4.7,55.4 -5.1,54.8 -3.6,54.85 -3.4,54.4 -2.9,54.1 -3,53.4 -4.3,53.2 -4.5,52.8 -4.1,52.5 -4.9,51.9 -5,51.65 -3.8,51.55 -2.8,51.55 -3.3,51.2 -4.3,51.15 -5,50.4",
  "-10.1,51.7 -8.4,51.8 -6.4,52.2 -6,53.2 -6.2,54 -5.5,54.5 -6.1,55.2 -7.4,55.3 -8.6,54.9 -8.4,54.3 -10,54.2 -9.6,53.4 -9.4,52.9 -10.2,52.2","11.1,55.7 12.5,56.1 12.6,55.6 12.1,55 11.2,55.2","9.8,55.5 10.7,55.5 10.7,55.1 10,55.1","-24,65.5 -22,63.9 -18,63.4 -13.6,65 -16,66.5 -22,66.4",
  "8.3,41 9.7,41 9.5,39 8.4,39","12.5,38 15.5,38.2 15.1,36.7","8.6,42.5 9.5,43 9.4,41.5","23.6,35.6 26.3,35.3 24.8,34.9","32.3,35 34.5,35.6 33,34.6","52,71 56,71 68,76.8 60,76","11,79.5 27,80.3 17,76.6",
  "130.5,31.5 131.8,33.7 135.5,33.6 140,35.2 141.8,39.5 145,43.5 142,45.4 140,42 139.8,39 136.5,37 131,34.5","142,54 143.5,50 142.5,46.2","121.5,25.2 120.8,22 120.1,23.5","120.5,18.5 122,18 122,14 125.5,11 126.5,7 124,6 122,10 120,14",
  "95.3,5.6 100.3,2.5 106,-3 105.5,-5.8 102,-4","105.2,-6.8 110.5,-6.5 114.5,-7.8 114.3,-8.7 108,-7.8","109,1.5 113,3.2 117,7 119,5 117.5,1 116,-4 110.5,-3","119,-5.5 119.5,-3 120,1 125,1.5 121,-1 123,-4.5","131,-0.8 138,-1.6 145,-4.2 150.5,-10.5 143,-9 138,-8.3 133,-4",
  "114,-22 114,-26 115.7,-32 118,-35 124,-33.5 131,-31.5 135.5,-34.7 138,-33.5 140,-38 146,-39 150,-37.3 153,-31 153,-25.5 146.3,-19 145.3,-15 142.5,-10.8 141,-16.5 139,-17.5 136,-15 136.5,-12 131,-11.5 129,-15 125,-14.5 122,-18","144.8,-40.8 148.2,-41 146.8,-43.5",
  "172.7,-34.5 178.3,-37.8 175,-41.5 173.5,-39.3","172.8,-40.6 174,-41.8 170,-46 167,-46 168.5,-44","80,9.7 81.8,7.5 80.5,6"};
 static readonly string[] Seas={"47,45 51,47 53,45 51,42 54,40 53.5,37 49.5,37.5 49,41"};
 static Point[][] land,seas;
 static Point[][] Shapes(string[] text){
  return text.Select(t=>t.Split(' ').Select(p=>{var n=p.Split(',');return new Point(double.Parse(n[0],CultureInfo.InvariantCulture),double.Parse(n[1],CultureInfo.InvariantCulture));}).ToArray()).ToArray();
 }
 // Where a line of latitude crosses land: from and to, in degrees of longitude. Much quicker than asking about every cell.
 static void Cross(Point[] shape,double lat,List<double> at){
  at.Clear();
  for(int i=0,j=shape.Length-1;i<shape.Length;j=i++)
   if(shape[i].Y>lat!=shape[j].Y>lat)at.Add((shape[j].X-shape[i].X)*(lat-shape[i].Y)/(shape[j].Y-shape[i].Y)+shape[i].X);
  at.Sort();
 }
 internal static bool[] Row(double lat,int count,Func<int,double> lon){
  if(land==null){land=Shapes(Outlines);seas=Shapes(Seas);}
  var on=new bool[count];if(lat<-60 || lat>83)return on;
  var where=new double[count];for(int i=0;i<count;i++)where[i]=((lon(i)+180)%360+360)%360-180;
  var at=new List<double>();
  foreach(var (shapes,dry) in new[]{(land,true),(seas,false)})foreach(var s in shapes){
   Cross(s,lat,at);
   for(int k=0;k+1<at.Count;k+=2)for(int i=0;i<count;i++)if(where[i]>at[k] && where[i]<=at[k+1])on[i]=dry;
  }
  return on;
 }

 // ---- Places, from the lists the helper saved last
 static readonly Regex City=new Regex("\"([a-z]{2}-[a-z]{3})\":\\{\"country\":\"[^\"]*\",\"city\":\"((?:[^\"\\\\]|\\\\.)*)\",\"latitude\":(-?[\\d.]+),\"longitude\":(-?[\\d.]+)\\}");
 public static Dictionary<string,Place> Cities(string json){
  var all=new Dictionary<string,Place>();
  foreach(Match m in City.Matches(json)){
   double lat,lon;
   if(double.TryParse(m.Groups[3].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out lat) && double.TryParse(m.Groups[4].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out lon) && Math.Abs(lat)<=90 && Math.Abs(lon)<=180)
    all[m.Groups[1].Value]=new Place{Name=Regex.Unescape(m.Groups[2].Value),Land=m.Groups[1].Value.Substring(0,2).ToUpperInvariant(),Lat=lat,Lon=lon};
  }
  return all;
 }
 // The middle of the country's server cities, as when ranking without pings. This PC's location is never looked up.
 public static Place Country(Dictionary<string,Place> cities,string code){
  var mine=cities.Where(c=>c.Key.StartsWith(code.ToLowerInvariant()+"-")).Select(c=>c.Value).ToList();
  return mine.Count==0?null:new Place{Name="Your country",Land=code.ToUpperInvariant(),Lat=mine.Average(c=>c.Lat),Lon=mine.Average(c=>c.Lon)};
 }

 // ---- Drawing
 Place home,relay,exit;bool lit,leads;int stand,beat=-1;string look="";
 public bool Drawn {get{return home!=null || relay!=null || exit!=null;}}
 // The bunny is on a layer of its own. Only that is drawn again while it moves, not the map under it.
 readonly DrawingVisual hare=new DrawingVisual();
 public RouteMap(){AddVisualChild(hare);ClipToBounds=true;}
 protected override int VisualChildrenCount {get{return 1;}}
 protected override Visual GetVisualChild(int index){return hare;}
 // Drawn without gaps, because it is in use or on its way.
 public bool Whole {get{return lit || leads;}}
 public int Beat {get{return beat;}set{if(value==beat)return;beat=value;if(beat<0)Settle(true);else DrawHare();}}
 // "on": connected through these. "leads": on the way, so the first part is lit. The bunny stands at home (0), the entry (1) or the exit (2).
 public void Show(Place from,Place first,Place second,bool on,bool leads,int stand){
  string now=string.Join("|",new[]{from,first,second}.Select(p=>p==null?"":p.Name+p.Land+p.Lat+","+p.Lon))+on+leads+stand;
  if(now==look)return;
  look=now;home=from;relay=first;exit=second;lit=on;this.leads=leads;this.stand=stand;hops=true;InvalidateVisual();
 }
 // The corner with the state in large letters. Names of places keep off it.
 Rect quiet;
 public void Keep(Rect corner){if(corner==quiet)return;quiet=corner;InvalidateVisual();}
 // Shared brushes, which follow the theme.
 static readonly Brush Ground=Desktop.B("#000000"),Inland=Desktop.B("#2A2827"),Coast=Desktop.B("#6B6660"),Lit=Desktop.B("#FF6A33"),Unlit=Desktop.B("#CFC9C0"),Here=Desktop.B("#FFF4DA"),Label=Desktop.B("#F5F1EA");
 static readonly Typeface Names=new Typeface(new FontFamily("fonts:Hopscura#Pixelify Sans"));
 List<Point> spots=new List<Point>();int standing;
 static DrawingGroup back,mesh;static string backKey="";     // The land and the gaps between its cells. Kept, so Overview opens at once the next time.
 double midLon,midLat,scale,squeeze,cell=6;
 // In the middle of a cell.
 double Snap(double v){return Math.Floor(v/cell)*cell+cell/2;}
 double CentreX {get{return ActualWidth*.6;}}
 double CentreY {get{return ActualHeight*.53+Math.Max(0,200-ActualHeight)*.3;}}
 Point At(Place p){return new Point(Snap(CentreX+(p.Lon-midLon)*scale*squeeze),Snap(CentreY-(p.Lat-midLat)*scale));}
 static double Near(double lon,double to){while(lon-to>180)lon-=360;while(lon-to<-180)lon+=360;return lon;}
 static Point Bend(Point a,Point b,double t){
  double u=1-t,mx=(a.X+b.X)/2+(b.Y-a.Y)*.22,my=(a.Y+b.Y)/2-(b.X-a.X)*.22;
  return new Point(u*u*a.X+2*u*t*mx+t*t*b.X,u*u*a.Y+2*u*t*my+t*t*b.Y);
 }
 // The route, in the map's own cells. Every third one while it is not in use.
 void Path(DrawingContext dc,Point a,Point b,bool on){
  var seen=new HashSet<Point>();int n=0;
  for(int i=0;i<=400;i++){
   var p=Bend(a,b,i/400.0);var at=new Point(Math.Floor(p.X/cell)*cell,Math.Floor(p.Y/cell)*cell);
   if(seen.Add(at) && (n++%3==0 || on))dc.DrawRectangle(on?Lit:Unlit,null,new Rect(at.X,at.Y,cell,cell));
  }
 }
 static Brush Fade(RelativePoint from,RelativePoint to,params (double,double)[] stops){
  var ink=Desktop.Ground();var made=new LinearGradientBrush{StartPoint=from,EndPoint=to};
  foreach(var (at,dark) in stops)made.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255*dark),ink.R,ink.G,ink.B),at));
  return made;
 }
 void DrawLand(){
  back=new DrawingGroup();mesh=new DrawingGroup();int across=(int)Math.Ceiling(ActualWidth/cell),down=(int)Math.Ceiling(ActualHeight/cell);
  Func<int,bool[]> row=r=>Row(midLat-((r+.5)*cell-CentreY)/scale,across+2,c=>midLon+((c-.5)*cell-CentreX)/(scale*squeeze));      // One more at each side, for the coast.
  using(var d=back.Open()){
   var above=row(-1);var now=row(0);
   for(int r=0;r<down;r++){
    var below=row(r+1);
    Func<int,int> kind=c=>!now[c+1]?0:now[c] && now[c+2] && above[c+1] && below[c+1]?1:2;
    for(int c=0;c<across;){int k=kind(c),end=c+1;while(end<across && kind(end)==k)end++;if(k>0)d.DrawRectangle(k==1?Inland:Coast,null,new Rect(c*cell,r*cell,(end-c)*cell,cell));c=end;}
    above=now;now=below;
   }
   var all=new Rect(0,0,ActualWidth,ActualHeight);var start=new RelativePoint(0,0,RelativeUnit.Relative);
   d.DrawRectangle(Fade(start,new RelativePoint(0,1,RelativeUnit.Relative),(0,1),(.16,0),(.72,0),(1,1)),null,all);
   d.DrawRectangle(Fade(start,new RelativePoint(1,0,RelativeUnit.Relative),(0,.35),(.3,0),(.78,0),(1,1)),null,all);
  }
  double gap=cell/3;
  using(var d=mesh.Open()){
   for(int c=0;c<across;c++)d.DrawRectangle(Ground,null,new Rect((c+1)*cell-gap,0,gap,ActualHeight));
   for(int r=0;r<down;r++)d.DrawRectangle(Ground,null,new Rect(0,(r+1)*cell-gap,ActualWidth,gap));
  }
 }
 protected override void OnRender(DrawingContext dc){
  if(ActualWidth<200 || ActualHeight<80){spots.Clear();DrawHare();return;}
  // Cells fall on whole pixels of the screen, so the gaps between them are all the same.
  var top=TopLevel.GetTopLevel(this);double dots=(top==null?1:top.RenderScaling)*Desktop.Larger;cell=Math.Round(2*dots)*3/dots;
  var stops=new List<Place>();standing=0;
  foreach(var (p,role) in new[]{(home,0),(relay,1),(exit,2)})if(p!=null){stops.Add(new Place{Name=p.Name,Land=p.Land,Lat=p.Lat,Lon=p.Lon});if(role<=stand)standing=stops.Count-1;}
  if(stops.Count>0){
   foreach(var p in stops.Skip(1))p.Lon=Near(p.Lon,stops[0].Lon);
   double west=stops.Min(p=>p.Lon),east=stops.Max(p=>p.Lon),south=stops.Min(p=>p.Lat),north=stops.Max(p=>p.Lat);
   midLon=(west+east)/2;midLat=(south+north)/2;squeeze=Math.Max(.4,Math.Cos(midLat*Math.PI/180));
   // Closer than this, the outlines are too rough to recognise. The state has the left of the map.
   scale=Math.Min(Closest,Math.Min(ActualHeight*.5/Math.Max(.1,north-south),ActualWidth*.5/Math.Max(.1,(east-west)*squeeze)));
  }else{midLon=10;midLat=45;squeeze=.7;scale=ActualHeight/50;}
  string key=ActualWidth+"x"+ActualHeight+"@"+midLon+","+midLat+"*"+scale+"/"+cell+Desktop.Ground();
  if(back==null || key!=backKey){backKey=key;DrawLand();}
  dc.DrawDrawing(back);
  // The land is dark behind the large letters, so they can be read wherever the map is.
  if(quiet.Width>0){
   var ink=Desktop.Ground();var shade=new RadialGradientBrush{RadiusX=new RelativeScalar(.5,RelativeUnit.Relative),RadiusY=new RelativeScalar(.5,RelativeUnit.Relative)};
   foreach(var (at,dark) in new[]{(0,1.0),(.72,.96),(1,0)})shade.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255*dark),ink.R,ink.G,ink.B),at));
   dc.DrawRectangle(shade,null,new Rect(quiet.X-quiet.Width*.3,quiet.Y-quiet.Height*.45,quiet.Width*1.6,quiet.Height*1.9));
  }
  spots=stops.Select(At).ToList();
  for(int i=0;i+1<spots.Count;i++)Path(dc,spots[i],spots[i+1],lit || (leads && i==0));
  dc.DrawDrawing(mesh);
  // Labels keep off the lines where they can.
  var line=new List<Point>();for(int i=0;i+1<spots.Count;i++)for(int k=0;k<=24;k++)line.Add(Bend(spots[i],spots[i+1],k/24.0));
  var taken=spots.Select(p=>new Rect(p.X-10,p.Y-10,20,20)).ToList();
  if(spots.Count>0){var feet=spots[standing];taken.Add(new Rect(feet.X-36,feet.Y-62,66,48));}
  if(quiet.Width>0)taken.Add(quiet);
  for(int i=0;i<spots.Count;i++){
   var p=spots[i];dc.DrawRectangle(Ground,null,new Rect(p.X-10,p.Y-10,20,20));
   dc.DrawRectangle(home!=null && i==0?Here:lit || (leads && i==1)?Lit:Unlit,null,new Rect(p.X-7,p.Y-7,14,14));
  }
  // Exit first: if two places are too close to label both, the exit wins.
  for(int i=spots.Count-1;i>=0;i--){
   var text=new FormattedText(stops[i].Name,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,Names,20,Label);bool done=false;
   // The flag, and then the name.
   double flag=stops[i].Land.Length==2?31:0,wide=text.Width+flag;
   var right=new Vector(15,-text.Height/2);var left=new Vector(-15-wide,-text.Height/2);var under=new Vector(-wide/2,13);var over=new Vector(-wide/2,-13-text.Height);
   // Away from the next place first.
   bool west=spots.Count>1 && (i==0?spots[1].X>=spots[0].X:spots[i-1].X>spots[i].X);
   foreach(bool clear in new[]{true,false})foreach(var o in done?new Vector[0]:new[]{west?left:right,west?right:left,under,over,new Vector(15,8),new Vector(-15-wide,8)}){
    var box=new Rect(spots[i]+o,new Size(wide,text.Height));box=box.Inflate(new Thickness(4,0));
    if(box.Left<0 || box.Top<0 || box.Right>ActualWidth || box.Bottom>ActualHeight || taken.Any(r=>r.IntersectsWith(box)) || (clear && line.Any(box.Contains)))continue;
    taken.Add(box);dc.DrawRectangle(Ground,null,box);dc.DrawText(text,new Point(box.X+4+flag,box.Y));if(flag>0){dc.PushTransform(new MatrixTransform(1,0,0,1,Math.Round(box.X+4),Math.Round(box.Y+(box.Height-16)/2)));FlagMark.Draw(dc,stops[i].Land,24,16,0);dc.Pop();}done=true;break;
   }
  }
  Settle(hops);hops=false;
 }
 // ---- The bunny hops to where it belongs, and stays there
 DispatcherTimer hop;Point feet,hopFrom;int hopStep;bool placed,hops;const int HopSteps=18;
 void Settle(bool may){
  if(spots.Count==0){DrawHare();return;}
  var to=spots[Math.Min(standing,spots.Count-1)];
  if(beat>=0){feet=to;placed=true;DrawHare();return;}
  if(hop!=null && hop.IsEnabled && may)hop.Stop();
  if(!may || !placed || Desktop.Still || to==feet){if(hop!=null)hop.Stop();feet=to;placed=true;DrawHare();return;}
  hopFrom=feet;feet=to;hopStep=0;
  if(hop==null){hop=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};hop.Tick+=(o,e)=>{if(++hopStep>=HopSteps || !IsEffectivelyVisible)hop.Stop();DrawHare();};}
  hop.Start();DrawHare();
 }
 protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){base.OnDetachedFromVisualTree(e);if(hop!=null)hop.Stop();}
 void DrawHare(){using(var dc=hare.RenderOpen()){
  if(spots.Count==0)return;
  if(beat<0){
   if(hop==null || !hop.IsEnabled){Hare.Standing(dc,feet.X,feet.Y-11,3,Here);return;}
   double t=hopStep/(double)HopSteps;Hare.Hopping(dc,hopStep/3,Math.Round(hopFrom.X+(feet.X-hopFrom.X)*t),Math.Round(hopFrom.Y+(feet.Y-hopFrom.Y)*t-11-160*t*(1-t)),3,Here);return;
  }
  if(spots.Count>1){
   int legs=spots.Count-1,b=beat%(legs*Hare.HopBeats),leg=b/Hare.HopBeats,step=b%Hare.HopBeats;double t=step/(double)Hare.HopBeats;
   var p=Bend(spots[leg],spots[leg+1],t);Hare.Hopping(dc,step,Math.Round(p.X),Math.Round(p.Y-11-100*t*(1-t)),3,Here);
  }
  else{                   // No exit chosen yet: it hops on the spot.
   int step=beat%Hare.HopBeats;double t=step/(double)Hare.HopBeats;
   Hare.Hopping(dc,step,spots[0].X,Math.Round(spots[0].Y-11-100*t*(1-t)),3,Here);
  }
 }}
}
