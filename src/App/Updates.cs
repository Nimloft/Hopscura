using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Hopscura;

// Downloading a newer version: only when asked, and checked before it is shown. Hopscura does not install it itself.
partial class Desktop {
 Release newer;CancellationTokenSource getting;string gotten="";
 Button UpdateButton {get{return Find<Button>("Update");}}
 // What is being downloaded keeps its own name. A version that came out meanwhile is offered after that.
 Release later;
 void Offer1(Release found){
  if(getting!=null){later=found;return;}
  if(newer!=null && newer.Version==found.Version && gotten!="")return;      // Downloaded already
  newer=found;gotten="";UpdateButton.Content="Get version "+found.Version;UpdateButton.Visibility=Visibility.Visible;
 }
 static string Downloads(){
  string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),to=Path.Combine(home,"Downloads");return Directory.Exists(to)?to:home;
 }
 static string HowToUpdate(){
  return Os.Win?"Close Hopscura, also in the tray. Then unpack the ZIP and open Hopscura.exe in the new folder. Your settings stay."
   :"Unpack it, close Hopscura, and run sudo ./install.sh in the new folder. Your settings stay.";
 }
 void GetUpdate(){
  if(getting!=null){if(Ask("Stop the download?","Stop"))getting?.Cancel();return;}
  if(newer==null || !newer.Complete){Browse("https://github.com/"+Releases);return;}
  if(gotten!="" && File.Exists(gotten)){ShowUpdate();return;}
  int answer=Choose("Download Hopscura "+newer.Version+"? It comes from GitHub, "+newer.Size/1000000+" MB, into "+Downloads()+". Hopscura checks that it arrived undamaged and unchanged. You install it yourself.",false,"Download","Open the release page");
  if(answer==1)Browse("https://github.com/"+Releases);if(answer!=0)return;
  var what=newer;var stop=getting=new CancellationTokenSource();UpdateButton.Content="Downloading 0%";Note("Downloading version "+what.Version+"…");
  Task.Run(()=>{
   string file=null,problem=null;
   try{file=Pull(what,Downloads(),p=>window.Dispatcher.BeginInvoke(new Action(()=>{if(getting==stop)UpdateButton.Content="Downloading "+p+"%";})),stop.Token);}
   catch(OperationCanceledException){problem="The download was stopped.";}catch(Exception e){problem=e.Message;}
   window.Dispatcher.BeginInvoke(new Action(()=>Safe(()=>Pulled(stop,file,problem))));
  });
 }
 void Pulled(CancellationTokenSource of,string file,string problem){
  if(getting!=of)return;
  getting=null;gotten=file??"";UpdateButton.Content=(file==null?"Get version ":"Install version ")+newer.Version;
  var next=later;later=null;if(next!=null && next.Version==newer.Version)next=null;
  if(problem!=null){Note(problem,true);if(next!=null)Offer1(next);return;}
  Note("Version "+newer.Version+" is downloaded and checked.");ShowUpdate();
  if(next!=null){Note("Version "+next.Version+" came out meanwhile.");Offer1(next);}
 }
 static string Pull(Release what,string folder,Action<int> percent,CancellationToken stop){return what.Get(folder,percent,stop);}
 void ShowUpdate(){
  if(!Ask("Version "+newer.Version+" is ready\n\nIt is in "+Path.GetDirectoryName(gotten)+" and matches the checksum on GitHub. "+HowToUpdate(),"Show the file"))return;
  if(Os.Win)using(Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,\""+gotten+"\""){UseShellExecute=false})){}
  else Browse(Path.GetDirectoryName(gotten));
 }
}
