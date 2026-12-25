// Makes a copy of the Linux app for the test that presses everything in it: node tests/linux-ui.js <out folder> <folder from tools/linux-app.ps1>
// Then, on Linux with the .NET SDK and Xvfb: sh tests/linux-ui.sh <out folder>
// Settings, programs, the internet, questions and the helper are replaced by the stand-ins in tests/ui.cs, which the Windows app's test uses too.
const fs=require('fs'),path=require('path'),out=process.argv[2],older=process.argv[3],app=older;
const changes=[
 [/Microsoft\.Win32\.Registry\.(?=[GSCL])/g,'Fake.'],[/(?<![\w.])Registry\.(?=[GSCL])/g,'Fake.'],
 [/(?<![\w.])Process\.Start\(/g,'Fake.Start('],[/Process\.GetProcessesByName\(/g,'Fake.None('],[/Clipboard\.SetText\(/g,'Fake.Clip('],
 [/\b(dialog|d)\.ShowDialog\(window\)/g,'Fake.File($1)'],[/WebRequest\.Create\(/g,'Fake.Web('],[/new WebClient\(\)/g,'Fake.Client()'],[/System\.Net\.Dns\.GetHostAddresses\(/g,'Fake.Lookup('],
 [/int Choose\(string message,bool danger,params string\[\] actions\)\{/,'$&if(Fake.Folder!="")return Fake.Choose(message,actions);'],
 [/static void Drop\(ContextMenu menu,Button under\)\{/,'$&Fake.Did("menu");if(Fake.Folder!="")return;'],
 [/void Search\(\)\{/,'$&Fake.Did("search");if(Fake.Folder!="")return;'],
 [/void ShowMini\(bool \w+\)\{/,'$&Fake.Did("mini window");if(Fake.Folder!="")return;'],[/void Restore\(\)\{/,'$&Fake.Did("show the window");if(Fake.Folder!="")return;'],
 [/if\(!Os\.Win \|\| preview\)return taken;/,'if(Fake.Folder!="")return taken;'],
 [/void Safe\(Action a\)\{try\{a\(\);\}catch\(Exception e\)\{/,'$&Fake.Caught(e);'],[/try\{a\(\);if\(page==0\)UpdateOverview\(\);\}\s*catch\(Exception e\)\{/,'$&Fake.Caught(e);'],
 [/WindowsRegistry\.StartAtSignIn\(/g,'Fake.AtSignIn('],[/new Desktop\(\)\.Run\(Desktop\.Arguments\.Contains\("--tray"\)\);/,'Environment.Exit(new Desktop().Pressed(Desktop.Arguments[0]));'],
 [/Hopscura\.Import\.Once\(\);/,''],[/public static class Registry \{/,'public static class RealRegistry {'],
];
const used=new Set();fs.mkdirSync(out,{recursive:true});
for(const f of fs.readdirSync(app)){
 const from=path.join(app,f);if(!fs.statSync(from).isFile())continue;
 if(!f.endsWith('.cs')){fs.copyFileSync(from,path.join(out,f));continue;}
 let t=fs.readFileSync(from,'utf8');
 for(const [a,b] of changes){if(f==='Adapter.cs' && !String(a).includes('static class Registry'))continue;const n=t.replace(a,b);if(n!==t)used.add(a);t=n;}
 if(f!=='Adapter.cs' && /(?<!Fake)(?<![\w.])Registry\.|(?<!Fake\.)(?<![\w.])Process\.Start\(|Clipboard\.Set|(?<!Fake\.)WebRequest\.Create/.test(t))throw new Error(f+' still reaches the system');
 fs.writeFileSync(path.join(out,f),t);
}
// What only the new app has
const fresh=/GetProcessesByName|taken;|StartAtSignIn|Import/;
for(const [a] of changes)if(!used.has(a) && !(older && fresh.test(String(a))))throw new Error('The app no longer has: '+a);
let p=fs.readFileSync(path.join(__dirname,'ui.cs'),'utf8').replace(/\r/g,'');
const put=(a,b)=>{if(!(a instanceof RegExp?a.test(p):p.includes(a)))throw new Error('tests/ui.cs no longer has: '+a);p=p.replace(a,b);};
put(/using System\.Windows[.\w]*;\n/g,'');put('new Application();','');put('Build();tray=','Build();window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(-9000,0);window.ShowInTaskbar=window.ShowActivated=false;window.Show();tray=');put(/ \[STAThread\] static int Main\([\s\S]*?\n \}\n/,' int Pressed(string which){try{PressAll(which);return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}\n');
// Raw mouse and keyboard events of Windows' own windows. The list is checked on a real screen instead.
put(/ \/\/ The list under a country field: [\s\S]*?(?= void Finish\()/,'');put('if(scene=="tips")ScrollList();','');
put('static class Fake {','static class Fake {\n public static void AtSignIn(bool on,string exe){Did("start at sign-in "+on);}');
put(/return Process\.Start\(new ProcessStartInfo\(.*?\);/,'return Process.Start(OperatingSystem.IsWindows()?new ProcessStartInfo("cmd.exe","/c exit 0"){UseShellExecute=false,CreateNoWindow=true}:new ProcessStartInfo("/bin/true"){UseShellExecute=false});');
// The names that Avalonia and the app's stand-ins for Windows' own menus have
for(const [a,b] of [[/ButtonBase\.ClickEvent/g,'Button.ClickEvent'],[/System\.Windows\.Automation\./g,''],[/ToolTipService\.GetShowOnDisabled/g,'ToolTip.GetShowOnDisabled'],
 [/Func<Forms\.ContextMenuStrip> menu=[^\n]*?return m;\};/,'Func<Forms.ToolStripItemCollection> menu=()=>{var m=new Forms.ToolStripItemCollection();FillTray(m);return m;};'],
 [/Func<Forms\.ContextMenuStrip,/,'Func<Forms.ToolStripItemCollection,'],[/flat=m=>m\.Items\.Cast/,'flat=m=>m.Cast'],[/\)x\)\.HasDropDownItems/,')x).DropDownItems.Count>0'],[/item\.PerformClick\(\)/,'item.Click(null,null)'],
 [/static void Pump\(\)\{[^\n]*\n/,'static void Pump(){Dispatcher.UIThread.RunJobs();}\n'],[/ void PressAll\(string which\)/,' void PressAll(string which)']])put(a,b);
// Elsewhere the kill switch is Obscura's own. It is never off while connected, and nothing here turns it on.
put('  if(scene=="tips" || scene=="hosts")state.Remove',()=>'  if(!Os.Win && S(state,"killSwitch")=="off")state["killSwitch"]="on";\n  if(scene=="tips" || scene=="hosts")state.Remove');put('state["killSwitch"]="off";','state["killSwitch"]=Os.Win?"off":"on";');
put('want(can("Kill switch") &&','want(can("Kill switch")==Os.Win &&');put('large.LayoutTransform.Value.M11==1.5','large.FontSize==21');
put(/(?<!string name=)AutomationProperties\.GetName\((\w+)\)/g,(a,b)=>'(AutomationProperties.GetName('+b+')??"")');p=p.replace('string name=AutomationProperties.GetName(e);','string name=AutomationProperties.GetName(e)??"";');
// The switch itself is only there on Windows.
put('if(scene=="connected" || scene=="disconnected")foreach(int answer','if(Os.Win && (scene=="connected" || scene=="disconnected"))foreach(int answer');put('if(scene=="connected"){\n   bool? during','if(Os.Win && scene=="connected"){\n   bool? during');
put('if(scene=="blocked"){\n   Fresh(5,0);installing','if(Os.Win && scene=="blocked"){\n   Fresh(5,0);installing');put('if(scene=="setup"){Fresh(5,0)','if(Os.Win && scene=="setup"){Fresh(5,0)');
put('farOff="Turn off: Local networks behind your router"','farOff="Turn off: Local networks "+(Os.Win?"behind your router":"outside the VPN")');
p=p.replace(/(One odd profile breaks the list: "\+)e\.Message/,'$1e');
p=p.replace(' int Pressed(',' internal int Pressed(');
if(older)p=p.replace(/\n  for\(int n=1;n<=ShortcutIds[^\n]*/,'');if(older)p+='static class Os {public static bool Win=false;}\n';
fs.writeFileSync(path.join(out,'PressAll.cs'),p);
