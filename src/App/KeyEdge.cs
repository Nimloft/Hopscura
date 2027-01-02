using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace Hopscura {
// The edges of a key, from the colour of its face: "top", "low" or "rim". A button without a face has none.
public sealed class KeyEdge:IValueConverter {
 public object Convert(object face,Type to,object part,CultureInfo culture){
  var plain=face as Avalonia.Media.ISolidColorBrush;if(plain==null || plain.Color.A==0)return null;
  Func<string,bool> has=c=>ReferenceEquals(face,Desktop.B(c));
  // Orange, cream and danger. The one in use looks pressed in, so it is dark along the top. Anything else is an ordinary key.
  string all=has("#FF6A33")?"#FFA27F #C7461A":has("#F5F1EA")?"#FFFFFD #C4BDB2":has("#F2555A")?"!#FF9094 !#A8323A":has("#2C1A12")?"#120804 - #8A4023":"#454240 #121110";
  var parts=all.Split(' ');int at=(string)part=="top"?0:(string)part=="low"?1:2;
  return at>=parts.Length || parts[at]=="-"?null:Desktop.B(parts[at]);
 }
 public object ConvertBack(object value,Type to,object part,CultureInfo culture){throw new NotSupportedException();}
}
}
