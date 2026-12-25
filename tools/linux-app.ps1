# Makes the source of the Linux desktop app from gui/ (the pages, shared with Windows) and linux/app/, into backup/linux-app.
# gui/ itself is not changed. Fails when something listed here is no longer there. Then, on Linux: dotnet build -c Release
param([string]$Out)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if (!$Out) { $Out=Join-Path $root 'backup/linux-app' }
$files=@{}
foreach ($f in Get-ChildItem -LiteralPath (Join-Path $root 'gui') -Filter *.cs) { if ($f.Name -ne 'Preview.cs') { $files[$f.Name]=[IO.File]::ReadAllText($f.FullName).Replace("`r`n","`n") } }

# Everywhere: Windows' own namespaces go, and full names lose theirs.
$gone='using System\.(Windows(\.[A-Za-z.]+)?|Drawing(\.Drawing2D)?|Web\.Script\.Serialization);\n'
foreach ($name in @($files.Keys)) {
    $t=[regex]::Replace($files[$name],$gone,'')
    $t=[regex]::Replace($t,'System\.Windows\.(Media\.Imaging|Media\.Effects|Media|Input|Controls\.Primitives|Controls|Documents|Data|Threading|Shapes|Automation)\.(?=[A-Z])','')
    $t=[regex]::Replace($t,'[A-Za-z.]+\.Resources\.MergedDictionaries\.Add\(window\.Resources\);','')          # Here the styles belong to the whole app.
    $files[$name]=$t.Replace(': FrameworkElement {',': Drawn {')
}
# Windows' icons may not go to another system. The same ones in Fluent System Icons, by the code each has there.
$signs=@{
    E701='F0544'; E70D='F014C'; E70E='F0158'; E711='F01C0'; E713='F0404'; E721='F03F4'; E72A='F0054'; E72B='F0048'
    E72E='F10E0'; E73E='F0144'; E73F='F14D0'; E74A='F0554'; E74B='F0040'; E76C='F0154'; E774='F0254'; E787='F00C4'
    E7BA='F04E8'; E80F='F0274'; E81C='F0270'; E823='F0168'; E8A7='F032C'; E8F1='F02A4'; E946='F0288'; E95E='F0E2C'
    E968='F15E0'; E9D5='F16C8'; E9D9='F0EC4'; EA18='F041C'; EA3A='F0A68' }
$sign={ param($m) $c=$signs[$m.Groups[1].Value]; if (!$c) { throw "No Linux icon for $($m.Value). Add it to tools/linux-app.ps1." }; $c }
foreach ($name in @($files.Keys)) { $files[$name]=[regex]::Replace($files[$name],'\\u(E[0-9A-F]{3})',{ param($m) '\U000'+(& $sign $m) }) }
function Set-Text([string]$File,[string]$Old,[string]$New) {
    if (!$files[$File].Contains($Old)) { throw "$File no longer has: $Old" }
    $files[$File]=$files[$File].Replace($Old,$New)
}
# Takes out a member, from the text it starts with to its closing brace.
function Remove-Member([string]$File,[string]$Start) {
    $t=$files[$File]; $from=$t.IndexOf("`n $Start")
    if ($from -lt 0) { throw "$File no longer has: $Start" }
    $depth=0; $i=$t.IndexOf('{',$from); $quote=[char]0; $raw=$false
    for (; $i -lt $t.Length; $i++) {
        $c=$t[$i]
        if ($quote) {
            if ($c -eq '\' -and !$raw) { $i++ } elseif ($c -eq $quote) { if ($raw -and $t[$i+1] -eq '"') { $i++ } else { $quote=[char]0 } }
        } elseif ($c -eq '"') { $quote=$c; $raw=$t[$i-1] -eq '@' } elseif ($c -eq "'") { $quote=$c; $raw=$false }
        elseif ($c -eq '/' -and $t[$i+1] -eq '/') { $i=$t.IndexOf("`n",$i) }
        elseif ($c -eq '{') { $depth++ } elseif ($c -eq '}') { $depth--; if (!$depth) { break } }
    }
    $files[$File]=$t.Remove($from,$i+1-$from)
}
function Remove-Between([string]$File,[string]$From,[string]$To) {
    $a=$files[$File].IndexOf($From); $b=$files[$File].IndexOf($To,[math]::Max(0,$a))
    if ($a -lt 0 -or $b -lt 0) { throw "$File no longer has: $From ... $To" }
    $files[$File]=$files[$File].Remove($a,$b-$a)
}

# ---- What linux/app/Linux.cs has instead
foreach ($m in 'void Build(){','void Run(bool hidden){') { Remove-Member 'App.cs' $m }
Remove-Between 'App.cs' ' static EventWaitHandle show;' "`n}`n"
Remove-Between 'App.cs' ' readonly string dir=' ' static readonly JavaScriptSerializer'
Remove-Between 'App.cs' ' [System.Runtime.InteropServices.DllImport("dwmapi.dll")]' "`n`n"
foreach ($m in 'static Window ReadWindow(','void TitleBar(){','void WatchLook(') { Remove-Member 'Look.cs' $m }
foreach ($m in 'bool Current(){','static Process Hidden(','void Install(){','void Elevate(','bool Running(){') { Remove-Member 'Jobs.cs' $m }
foreach ($m in 'static List<Process> OfficialApps(){','bool OfficialOpen ','void OpenOfficial(){','static void AskToClose(','void CloseOfficial(){') { Remove-Member 'Obscura.cs' $m }
foreach ($m in 'static uint[] Keys(','List<string> ApplyShortcuts(){','IntPtr OnShortcut(','void ShortcutCard(){') { Remove-Member 'Automation.cs' $m }
Remove-Between 'Ui.cs' ' // ---- Tray menu' "`n}`n"
Remove-Between 'Tray.cs' ' const string RunKey' ' string TrayStatus(){'
Remove-Member 'Tray.cs' 'void UpdateTray(){'
Remove-Member 'Welcome.cs' 'static bool HasObscura(){'
foreach ($m in 'void KillOn(','void KillCard(){','void UpdateKill(){','void KillOff(){') { Remove-Member 'Automation.cs' $m }
Remove-Member 'Tools.cs' 'void Uninstall(){'
foreach ($m in 'static void CopyKey(','void MoveOldData(){') { Remove-Member 'Data.cs' $m }     # From versions Linux never had

Set-Text 'Ui.cs' "using Paint=System.Drawing.Color;`n" ''
# What only the code above called in Windows
foreach ($name in @($files.Keys)) { $files[$name]=[regex]::Replace($files[$name],'(?m)^ \[DllImport\(.*\n','') }
# ---- Small differences
Set-Text 'Automation.cs' 'ModifierKeys.Windows' 'ModifierKeys.Meta'
Set-Text 'Folds.cs' 'menu.PlacementTarget=under;menu.IsOpen=true;' 'menu.PlacementTarget=under;menu.Open(under);'
Set-Text 'Overview.cs' 'X1=0,X2=72,Y1=0,Y2=0,' 'StartPoint=new Point(0,0),EndPoint=new Point(72,0),'
Set-Text 'Overview.cs' 'new DoubleCollection{2,3}' 'new Avalonia.Collections.AvaloniaList<double>{2,3}'
Set-Text 'Ui.cs' 'InternalChildren' 'Children'
Set-Text 'Ui.cs' '.Cast<UIElement>()' ''
# The kill switch is Obscura's own, and always on.
Set-Text 'Overview.cs' '"Turn off kill switch",KillOff' '"Disconnect",KillOff'
Set-Text 'Overview.cs' 'If it cannot, turn the kill switch off.' 'If it cannot, disconnect to use your normal connection.'
Set-Text 'Tray.cs' '"Turn off kill switch"' '"Disconnect"'
# Hidden() in Linux.cs starts the helper itself.
Set-Text 'App.cs' 'Hidden("schtasks.exe","/Run /TN \""+Job+" Monitor\"")' 'Hidden("","Monitor")'
Set-Text 'Jobs.cs' 'Hidden("schtasks.exe","/Run /TN \""+Job+"\"")' 'Hidden("","")'
# The ring around what has the keyboard only shows for this way of moving there.
Set-Text 'Quick.cs' 'if((int)b.DataContext==next)b.Focus();' 'if((int)b.DataContext==next)b.Focus(NavigationMethod.Tab);'
Set-Text 'Quick.cs' 'places[place].Focus();' 'places[place].Focus(NavigationMethod.Tab);'
Set-Text 'Quick.cs' 'foreach(var p in Places)' 'foreach(var p in Places.Where(x=>!x.StartsWith("Keyboard") && !x.StartsWith("Remove")))'
Set-Text 'Automation.cs' 'Connects with a profile or changes DNS at a set time.' 'Connects with a profile or changes DNS at a set time. Changing DNS asks for your password.'
Set-Text 'Welcome.cs' '"Choose a route","Choose your DNS","If the VPN drops","Set up and test"' '"Choose a route","Choose your DNS","Set up and test"'
Remove-Between 'Welcome.cs' '  }else if(step==3){' "  }else{`n   Hint(box,`"This connects"
Set-Text 'Welcome.cs' '     Found("info",wantKill?"Kill switch on":"Kill switch off","Change it any time under "+PathOf(5)+".")' '     Found("info","Kill switch on","Obscura has its own, and it is always on while connected.")'
Set-Text 'Welcome.cs' 'It connects, checks and changes DNS for you.' 'It connects, checks and changes DNS for you. Changing DNS asks for your password.'
Set-Text 'Welcome.cs' 'Value("Welcomed")=="" && !ready && ' 'Value("Welcomed")=="" && '          # The installer has set the helper up already.
# Programs have no .exe here.
Set-Text 'Automation.cs' '{1,100}\.exe\z",NamePattern' '{1,100}\z",NamePattern'
Set-Text 'Automation.cs' 'if(app!="" && !app.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))app+=".exe";' ''
Set-Text 'Automation.cs' 'Programs|*.exe' 'Programs|*'
Set-Text 'Automation.cs' 'such as game.exe' 'such as firefox'
# Words
Set-Text 'Welcome.cs' ' It needs a background helper, which Windows asks you to approve once.' ''
Set-Text 'Welcome.cs' 'installing?"Waiting for Windows…":"Windows will ask for administrator approval.","Set up helper",Install' '"Run sudo ./install.sh in the Hopscura folder, then come back."'
Set-Text 'Welcome.cs' 'Your country comes from Windows settings.' 'Your country comes from your time zone.'
Set-Text 'Welcome.cs' 'Windows did not start it. Try again.' 'It did not start. Try again.'
Set-Text 'Mine.cs' 'your country in Windows' 'your country'
Set-Text 'Profiles.cs' 'The country set in Windows' 'Your own country'
Set-Text 'Profiles.cs' '"Current Windows network"' '"Current network"'
Set-Text 'Profiles.cs' ', also on Stream Deck keys.' '.'
Set-Text 'Profiles.cs' 'a program, a schedule or a Stream Deck key.' 'a program or a schedule.'
Set-Text 'Profiles.cs' 'while this app or Stream Deck is running' 'while this app is running, also in the tray'
Set-Text 'Automation.cs' 'while this app, including in the tray, or Stream Deck is open' 'while this app is open, also in the tray'
Set-Text 'Insights.cs' 'while this app or Stream Deck was open' 'while this app was open'
Set-Text 'Measurements.cs' 'Keep Stream Deck or the app open' 'Keep the app open'
Set-Text 'Overview.cs' 'Approve the helper when you’’re ready","Windows will ask for administrator approval to install the background tasks.' 'Install the helper","Run sudo ./install.sh in the Hopscura folder.'
Set-Text 'Overview.cs' 'Connect from the app or Stream Deck","The keys keep working when you close this window.' 'Connect","From here, the tray or a terminal.'
Set-Text 'Firewall.cs' 'Windows Firewall stops Obscura from using entry servers you have ruled out. This also affects the official Obscura app, and stays' 'A firewall rule stops Obscura from using entry servers you have ruled out. It also counts for Obscura''s own command, and stays'
Set-Text 'Obscura.cs' '"Connect when the Obscura app opens","Only works when the official app opens. For Hopscura, use Connect when Hopscura starts, under Settings → App."' '"Connect when Obscura starts","Also when the computer starts, before you sign in."'
Set-Text 'Obscura.cs' 'Reach local networks behind your router","Devices on your own network already work. This adds others, such as a second router, a guest network or an office range. That traffic' 'Reach local networks outside the VPN","Printers, routers and other devices near you. That traffic'
# Without a country from the time zone, Home() guesses from the language. That must not decide which servers are left out.
Set-Text 'Private.cs' ' void NewPrivate(){' ' void NewPrivate(){Microsoft.Win32.Home.Forget();if(HomeCode()=="")throw new Exception("Your time zone does not say which country you are in. Set it to a city in your country, then try again.");'
Set-Text 'Private.cs' 'near="Local networks behind your router"' 'near="Local networks outside the VPN"'
Set-Text 'Private.cs' 'Devices on your own network work without it.' 'Printers and other devices on your network need it.'
Set-Text 'Quick.cs' 'Reach local networks behind your router|12' 'Reach local networks outside the VPN|12'
Set-Text 'Obscura.cs' 'The same settings as in the official app.' 'Obscura''s own settings.'
Set-Text 'Obscura.cs' '"Official Obscura app"' '"Your Obscura account"'
Set-Text 'Quick.cs' 'Official Obscura app|12|close quit hide tray subscription' 'Your Obscura account|12|subscription'
Set-Text 'Obscura.cs' 'officialButton.Content=closing' 'officialButton.IsVisible=false;officialButton.Content=closing'
Set-Text 'Obscura.cs' '"It is closed, and Hopscura does not need it. Open it to sign in, manage your subscription or update Obscura."' '"To sign in or see your account, run obscura --help in a terminal."'
Set-Text 'Tools.cs' 'Goes through the helper, route, DNS and kill switch again.' 'Goes through the helper, your route and DNS again.'
Set-Text 'Tools.cs' 'Turns the kill switch off, restores Obscura''s own DNS, unblocks every entry server and removes the background helper. Obscura itself is not changed.' 'Run sudo ./install.sh remove in the Hopscura folder. It goes back to Obscura''s own DNS, unblocks every entry server and removes the app. Your settings and Obscura itself stay.'
Set-Text 'Tools.cs' 'Btn(line,"Remove from this PC…",Uninstall).IsEnabled=!busy;' ''
Set-Text 'Tools.cs' '+"Windows build "+win("CurrentBuildNumber")+"."+win("UBR")+" "+win("DisplayVersion")+' '+System.Runtime.InteropServices.RuntimeInformation.OSDescription+'
Remove-Between 'Tools.cs' '  Func<string,string> win=n=>' '  Version helper=null;'
Set-Text 'Checks.cs' 'Turn on the kill switch, which blocks it, or turn IPv6 off for your network adapter in Windows.","Firewall",firewall' 'Obscura should block that. Reconnect, then check again.","Reconnect",Reconnect'
Set-Text 'Tools.cs' 'Rules, schedules and shortcuts are included.' 'Rules and schedules are included.'
# ---- DNS. Obscura blocks lookups outside the VPN here, so the network's own DNS is not offered.
Remove-Between 'Dns.cs' ",`n  new Preset(`"network`"" "`n };`n static string BrandOf"
Set-Text 'Dns.cs' 'current,"DNS provider",true);' 'current,"DNS provider",false);'
Remove-Between 'Dns.cs' '  if(id=="network" && !Ask(' '  var req=new Map{{"action","dns"},{"mode","set"},{"provider",id}};'
Set-Text 'Dns.cs' 'Any DNS servers. Windows asks for administrator approval when you change them.' 'Any DNS servers on the internet. For encryption, add their DNS over TLS name, such as dns.quad9.net.'
Set-Text 'Dns.cs' '"DNS over HTTPS address (blank for unencrypted)"' '"DNS over TLS name (blank for unencrypted)"'
Set-Text 'Dns.cs' '"DNS over HTTPS";' '"DNS over TLS";'
Set-Text 'Dns.cs' 'so Windows uses your normal DNS.' 'so your computer uses its normal DNS.'
Set-Text 'Dns.cs' 'The background DNS task stopped.' 'The DNS service stopped.'
Set-Text 'Dns.cs' 'dnsTemplate.Text=S(c,"template");' 'Uri named;dnsTemplate.Text=Uri.TryCreate(S(c,"template"),UriKind.Absolute,out named)?named.Host:"";'
Set-Text 'Dns.cs' '// The helper only accepts custom servers an administrator approved, so other programs cannot redirect this PC''s DNS.' '// Changing DNS always asks for a password here, so the helper takes these like any other provider.'
Remove-Between 'Dns.cs' '  if(!ready)throw new Exception("Set up the background helper first.");' '  var ips=dnsIps.Text.Split('
Set-Text 'Dns.cs' 'if(template!="" && !Regex.IsMatch(template,@"\Ahttps://[A-Za-z0-9.-]+(:[0-9]{1,5})?/"))throw new Exception("The DNS over HTTPS address must start with https:// and include a path, such as https://host/dns-query.");' 'if(template!="" && !Regex.IsMatch(template,@"\A(https://)?[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+(/[^\s]*)?\z"))throw new Exception("The DNS over TLS name must look like dns.example.com.");'
Remove-Between 'Dns.cs' '  var spec=Convert.ToBase64String(' "`n }`n void UpdateDns(){"
Set-Text 'Dns.cs' 'Lookups to public servers still travel inside the VPN to your exit.","Use them"))return;' 'Lookups to public servers still travel inside the VPN to your exit.","Use them"))return;Send(new Map{{"action","dns"},{"mode","custom"},{"servers",ips},{"template",template}});'
# There is no account of the desktop that encrypts for it, so the key is kept the way ssh and git keep theirs.
Set-Text 'Dns.cs' 'Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Value(KeyName(provider))),Salt,DataProtectionScope.CurrentUser))' 'Encoding.UTF8.GetString(Convert.FromBase64String(Value(KeyName(provider))))'
Set-Text 'Dns.cs' 'Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key),Salt,DataProtectionScope.CurrentUser))' 'Convert.ToBase64String(Encoding.UTF8.GetBytes(key))'
Set-Text 'Dns.cs' '"Your key is saved, encrypted for your Windows account.":"The key is encrypted for your Windows account and stays on this PC."' '"Your key is saved in a file only your user can read. It is not encrypted.":"The key is saved on this computer, in a file only your user can read. It is not encrypted."'
Set-Text 'Look.cs' 'color=c;BindingOperations.SetBinding(Brush,SolidColorBrush.ColorProperty,new Binding("Color"){Source=this});' 'Color=c;'
Set-Text 'Look.cs' 'set{color=value;' 'set{color=value;Brush.Color=value;'
Set-Text 'Look.cs' '"Match Windows"' '"Match the desktop"'
Set-Text 'Look.cs' 'if animation is turned off in Windows. Stream Deck has its own setting.' 'if animation is turned off.'
Set-Text 'Skyline.cs' 'new Point(0,0); fade.EndPoint=new Point(1,0);' 'new RelativePoint(0,0,RelativeUnit.Relative); fade.EndPoint=new RelativePoint(1,0,RelativeUnit.Relative);'
Set-Text 'Skyline.cs' 'dc.PushOpacityMask(fade)' 'dc.PushOpacityMask(fade,new Rect(0,0,146,64))'
Set-Text 'RouteMap.cs' 'box.Inflate(4,1);' 'box=box.Inflate(new Thickness(4,1));'
Set-Text 'RouteMap.cs' 'new Typeface("Segoe UI Semibold")' 'new Typeface("fonts:Inter#Inter",FontStyle.Normal,FontWeight.SemiBold)'
Set-Text 'RouteMap.cs' '(b-a).Length' '((Vector)(b-a)).Length'
Set-Text 'Controls.cs' 'new FontFamily("Segoe UI Variable Display, Segoe UI")' 'Inter'
Set-Text 'Controls.cs' 'new FontFamily("Segoe UI Variable Small, Segoe UI")' 'Inter'
Set-Text 'Controls.cs' 'new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")' 'Signs'
Set-Text 'Controls.cs' 'new FontFamily("Cascadia Mono, Consolas")' 'new FontFamily("monospace")'
Set-Text 'App.cs' 'Windows did not start the VPN task. Try again, or restart the PC if it keeps happening.' 'The VPN task did not start. Try again.'
Set-Text 'Tray.cs' 'exiting=true;Application.Current.Shutdown();' 'exiting=true;Leave1();'
# Obscura's own kill switch is always on while connected, so the app never has to ask.
Set-Text 'Settings.cs' '  Setting(app,"Ask before a new entry server","Finding one disconnects you for a few seconds. Only asks while the kill switch is off.",Value("EntryWarning")!="0",on=>Save("EntryWarning",on?1:0));' ''
Set-Text 'Quick.cs' '"Ask before a new entry server|6|warning first hop relay confirm",' ''
Set-Text 'Settings.cs' '"Start with Windows"' '"Start when you sign in"'
Set-Text 'Settings.cs' '"Opens in the tray when you sign in."' '"Opens in the tray."'
Set-Text 'Settings.cs' ' Also applies to the Stream Deck plugin.' ''
Set-Text 'Settings.cs' ', here and on Stream Deck keys. Saves' '. Saves'
Set-Text 'Quick.cs' '"Start with Windows|6|startup boot"' '"Start when you sign in|6|startup boot"'
Set-Text 'Quick.cs' 'var from=PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice;spot=from.Transform(spot);' 'spot=new Point(at.X/window.DesktopScaling,at.Y/window.DesktopScaling);'
Set-Text 'Quick.cs' 'var spot=window.PointToScreen(new Point(window.ActualWidth/2,74*zoom));' 'var at=window.PointToScreen(new Point(window.ActualWidth/2,74*zoom));var spot=new Point();'

# The colours the window's files name
$shades=@('App.axaml','MainWindow.axaml' | ForEach-Object { [regex]::Matches([IO.File]::ReadAllText((Join-Path $root "linux/app/$_")),'c_([0-9A-F]{6})\}') } | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
foreach ($c in $shades) { if (!$files['Look.cs'].Contains("`"#$c ")) { throw "Look.cs has no light colour for #$c" } }
$files['Shades.cs']='partial class Desktop {static readonly string[] Shades={"'+($shades -join '","')+"`"};}`n"

$null=New-Item -ItemType Directory -Force -Path $Out
Get-ChildItem -LiteralPath $Out -File | Remove-Item
foreach ($name in $files.Keys) { [IO.File]::WriteAllText((Join-Path $Out "gui-$name"),$files[$name]) }
Get-ChildItem -LiteralPath (Join-Path $root 'linux/app') -File | Copy-Item -Destination $Out
foreach ($f in 'App.axaml','MainWindow.axaml') {
    $t=[IO.File]::ReadAllText((Join-Path $Out $f)); [IO.File]::WriteAllText((Join-Path $Out $f),[regex]::Replace($t,'&#x(E[0-9A-F]{3});',{ param($m) '&#x'+(& $sign $m)+';' }))
}
Copy-Item -LiteralPath (Join-Path $root 'com.nimloft.obscura.sdPlugin/imgs/plugin.png') -Destination (Join-Path $Out 'brand.png')
"Linux app: $($files.Count) shared files."
