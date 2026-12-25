# Makes the Linux terminal version from linux/ and the shared functions in engine/, into backup/linux.
# Fails when a shared function changed in a way this list does not know, or calls something Linux does not have.
param([string]$Out)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if (!$Out) { $Out=Join-Path $root 'backup\linux' }
function Read-Ast([string]$Text,[string]$Name) {
    $errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseInput($Text,[ref]$null,[ref]$errors)
    # Windows PowerShell does not know the types of .NET on Linux. Only real mistakes in the text count.
    $errors=@($errors | Where-Object { $_.ErrorId -ne 'TypeNotFound' })
    if ($errors.Count) { throw "${Name}: $($errors[0].Message) (line $($errors[0].Extent.StartLineNumber))" }
    return $ast
}
function Read-Source([string]$Path) { [IO.File]::ReadAllText((Join-Path $root $Path)).Replace("`r`n","`n") }
$isFunction={param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Parent -isnot [Management.Automation.Language.FunctionMemberAst]}   # Not the methods of a class

$start=Read-Source 'linux\01-start.ps1'; $platform=Read-Source 'linux\02-platform.ps1'; $main=Read-Source 'linux\03-main.ps1'
$own=@((Read-Ast $platform '02-platform.ps1').FindAll($isFunction,$false) | ForEach-Object Name)

# What is shared. '*' takes everything the platform file does not replace, except what is listed after it.
$shared=[ordered]@{
    '02-general.ps1'=@('*','Copy-RegistryTree','Move-RegistryTree','Move-LegacyState','Clear-OldLogs','Show-NetworkProfiles')
    '04-routes.ps1'=@('*'); '05-lists-and-places.ps1'=@('*'); '06-obscura.ps1'=@('*'); '07-measure.ps1'=@('*'); '08-ranking.ps1'=@('*'); '09-exit-test.ps1'=@('*')
    '10-dns.ps1'=@('*','Get-ObscuraAdapterDns','Remove-MachineState','Register-DnsKeeper','New-DnsKeeperScript','New-DnsKeeperConfig','Restart-DnsRelay','Update-DnsTask','Get-DnsProxyWays','New-DnsProxyConfig')
    '11-obscura-settings.ps1'=@('*','Select-OutsideConnection','Get-OpenConnection','Close-Connection','Initialize-Tcp')
    '12-automation.ps1'=@('*'); '13-summaries.ps1'=@('*'); '14-monitor.ps1'=@('*')
    '15-leak-check.ps1'=@('*'); '16-main.ps1'=@('Invoke-RankAndAct')
}
$skipVariables='$RuleName','$RuleProgram','$ProfileKey','$DnsRelayFile','$DnsProxyCode','$DnsProxyProgram'
$parts=foreach ($file in $shared.Keys) {
    $rule=$shared[$file]; $all=$rule[0] -eq '*'; $found=@()
    $ast=Read-Ast (Read-Source "engine\$file") $file
    foreach ($s in $ast.EndBlock.Statements) {
        if ($s -is [Management.Automation.Language.FunctionDefinitionAst]) {
            $found+=$s.Name
            if ($s.Name -in $own -or ($s.Name -in $rule) -eq $all) { continue }
        } elseif (!$all -or
            ($s -is [Management.Automation.Language.AssignmentStatementAst] -and $s.Left.Extent.Text -in $skipVariables)) { continue }
        $s.Extent.Text+"`n"
    }
    foreach ($name in $rule) { if ($name -ne '*' -and $name -notin $found) { throw "$file no longer has $name. Update tools/linux.ps1." } }
}
$engine=($parts -join "`n")+"`n"

# Words and commands that differ. Each has to be found, so a change in engine/ cannot make one useless unnoticed.
$network=[regex]::Match($engine,"(?s)\n        'network' \{\n.*?\n        \}(?=\n        default)").Value
$ask=[regex]::Match($engine,"(?s)\n                '2' \{\n                    Assert-DnsAllowed 'network'.*?\n                \}").Value
$look=[regex]::Match($engine,'(?s)\n        \$physical = Get-PhysicalAdapter\n        \$lan = [^\n]+(?=\n        Write-Host "`nDNS)').Value
$row=[regex]::Match($engine,'\n        Write-Host "\[2\] My network''s DNS [^\n]+').Value
if (!$network -or !$ask -or !$look -or !$row) { throw 'The parts about the DNS of your own network were not found.' }
$changes=@(
    @($network,"`n        'network' { Assert-DnsAllowed 'network' }"), @($ask,''), @($look,''), @($row,''),
    @("`$DnsRelayAddress = '127.0.0.54'","`$DnsRelayAddress = '127.0.0.55'"),
    @("    `$saved = Get-ItemProperty -LiteralPath `$StateKey -ErrorAction SilentlyContinue`n    `$time =","    `$saved = Get-DnsServiceState`n    `$time ="),
    @("(Get-ScheduledTask -TaskName `$DnsTaskName -ErrorAction SilentlyContinue).State -ne 'Running'",'!$saved.Running'),
    @('if ([Environment]::OSVersion.Version.Build -ge 20348) { 3072 -bor 12288 } else { 3072 }','3072 -bor 12288'),
    @("            if (Test-Path -LiteralPath `$NrptKey) {`n                `$ok = Test-DnsWorks","            if (Test-ObscuraDns) {`n                `$ok = Test-DnsWorks"),
    @('Windows default (Obscura disconnected)','the DNS of your network (Obscura disconnected)'), @('background task stopped, set it again','its service has stopped, set it again'),
    @('[3] Custom servers, optional DNS over HTTPS','[2] Custom servers, optional DNS over TLS'), @("`n                '3' {`n                    `$list = @((Read-Choice 'DNS server","`n                '2' {`n                    `$list = @((Read-Choice 'DNS server"),
    @('[4] Obscura default (Mullvad DNS)','[3] Obscura default (Mullvad DNS)'), @("'4' { Remove-CustomDns;","'3' { Remove-CustomDns;"),
    @("Write-Host '[5] Control D Premium","Write-Host '[4] Control D Premium"), @("{ `$_ -in '1','5' } {`n                    `$provider","{ `$_ -in '1','4' } {`n                    `$provider"),
    @('[6] No account needed','[5] No account needed'), @("'6' { `$key = Read-DnsPreset","'5' { `$key = Read-DnsPreset"),
    @("'[7] Spread: each","'[6] Spread: each"), @("'7' {`n                    `$keys = Get-ListedDns","'6' {`n                    `$keys = Get-ListedDns"),
    @("'[8] Hide my IP","'[7] Hide my IP"), @("'8' { Set-Dns (Resolve-DnsChoice @{provider='oblivious'})","'7' { Set-Dns (Resolve-DnsChoice @{provider='oblivious'})"),
    @('DNS over HTTPS address, e.g. https://dns.quad9.net/dns-query (Enter for plain DNS)','DNS over TLS name, e.g. dns.quad9.net (Enter for plain DNS inside the VPN)'),
    @('Control D IDs on this PC','Control D IDs'),
    @('"$env:SystemRoot\System32\curl.exe"','curl'), @('-o NUL','-o /dev/null'),
    @('& "$env:SystemRoot\System32\ping.exe" -4 -n 1 -w 1200 -S $source 1.1.1.1','& ping -4 -n -c 1 -W 2 -I $source 1.1.1.1'),
    @("(Get-ScheduledTask -TaskName 'Hopscura' -TaskPath '\' -ErrorAction SilentlyContinue).State -eq 'Running'",'Test-JobRunning -Now'),
    @("'Hopscura\run.json'","'run.json'"), @("'Hopscura\events.ndjson'","'events.ndjson'"), @("'Hopscura\sessions.json'","'sessions.json'"),
    @("`$data.service = 'stopped'; `$data.text = `"Its Windows service has stopped. Connect starts it.`"","`$data.text = `"Obscura's service has stopped. Start it with: sudo systemctl start obscura`""),
    @('Obscura app: connect when it opens is','Connect when Obscura starts is'),
    @("        if (`$OriginCode -notmatch '^[a-z]{2}`$') { throw 'No home country available. Check your Windows region.' }","        if (`$HomeGuessed) { throw 'Your time zone does not say which country you are in. Set it to a city in your country, then try again.' }"),
    # A country guessed from the language must not decide which servers "Private" leaves out either.
    @("        `$profile = New-PrivateProfile `$OriginCode","        if (`$HomeGuessed) { throw 'Your time zone does not say which country you are in. Set it to a city in your country and start Hopscura again, or use -CountryCode.' }`n        `$profile = New-PrivateProfile `$OriginCode"),
    @('your Windows region','your time zone'), @('Run as Administrator to connect or test.','Hopscura cannot control Obscura, so it only ranks.'),
    @("restore the defaults under Protection > Firewall",'clear the entry server rules'),
    @('Use Find a new exit to change city.','Choose a ranking to change city.'),
    @('  [A] Connect when the official Obscura app opens     ','  [A] Connect when Obscura starts                     '),
    @('  [L] Reach local networks behind your router        ','  [L] Reach local networks outside the VPN           '),
    @("-notmatch '\(404\)'","-notmatch ': 404 \('"),        # PowerShell 7 words it differently.
    @('Turn IPv6 off for your network adapter, or turn on the kill switch.','Obscura should block that, so reconnect and check again.')
)
foreach ($c in $changes) { if (!$engine.Contains($c[0])) { throw "Not found in engine: $($c[0])" }; $engine=$engine.Replace($c[0],$c[1]) }
# This setting is Obscura's own on Linux.
$lan=[regex]::Match($engine,"(?s)    \} elseif \(\`$Name -eq 'lan'\) \{\n.*?(?=    \} elseif \(\`$Name -eq 'autoConnect'\))").Value
if (!$lan) { throw 'The local network setting was not found.' }
$engine=$engine.Replace($lan,@'
    } elseif ($Name -eq 'lan') {
        $null = Invoke-ObscuraService @{setLocalNetworkAccess=@{enable=$On}}
        $text = if ($On) { 'Local networks can be reached outside the VPN.' } else { 'Local networks are blocked while the VPN is on.' }

'@.Replace("`r`n","`n"))

$text=$start+$platform+"# ============================================================================================`n# Shared with the Windows version (engine/)`n# ============================================================================================`n"+$engine+"`n"+$main
$ast=Read-Ast $text 'hopscura.ps1'

# Every command must be one of ours, a program Linux has, or a command PowerShell has everywhere.
$mine=@($ast.FindAll($isFunction,$true) | ForEach-Object Name)
$twice=@($ast.FindAll($isFunction,$false) | Group-Object Name | Where-Object Count -gt 1 | ForEach-Object Name)
if ($twice.Count) { throw "Defined twice: $($twice -join ', ')" }
$everywhere='ForEach-Object','Where-Object','Sort-Object','Select-Object','Group-Object','Measure-Object','Format-Table','Out-Host','Write-Host','Write-Warning','Write-Verbose','Read-Host',
    'ConvertTo-Json','ConvertFrom-Json','Invoke-WebRequest','Start-Sleep','Get-Date','Get-Random','Get-Process','Join-Path','Test-Path','Get-Item','Get-ChildItem','Get-Command','Remove-Item','New-Item','New-Object','Add-Member'
$programs='resolvectl','timeout','curl','ip','sudo','ping','nmcli','systemctl','setsid'
$unknown=@($ast.FindAll({param($n) $n -is [Management.Automation.Language.CommandAst]},$true) | ForEach-Object { $_.GetCommandName() } |
    Where-Object { $_ -and $_ -notin $mine -and $_ -notin $everywhere -and $_ -notin $programs } | Sort-Object -Unique)
if ($unknown.Count) { throw "Not on Linux: $($unknown -join ', ')" }
# Every call has to fit the function it goes to. One that replaces a Windows command may take less than that did.
$common='Verbose','Debug','ErrorAction','WarningAction','ErrorVariable','OutVariable'
$takes=@{}; foreach ($f in $ast.FindAll($isFunction,$false)) { $takes[$f.Name]=$f }
foreach ($call in $ast.FindAll({param($n) $n -is [Management.Automation.Language.CommandAst]},$true)) {
    $f=$takes[[string]$call.GetCommandName()]; if (!$f) { continue }
    $has=@($(if ($f.Body.ParamBlock) { $f.Body.ParamBlock.Parameters } else { $f.Parameters }) | Where-Object { $_ }); $where="$($call.Extent.Text) (line $($call.Extent.StartLineNumber))"
    for ($i=1; $i -lt $call.CommandElements.Count; $i++) {
        $e=$call.CommandElements[$i]; if ($e -isnot [Management.Automation.Language.CommandParameterAst]) { continue }
        $to=@($has | Where-Object { $_.Name.VariablePath.UserPath -like "$($e.ParameterName)*" })
        $exact=@($to | Where-Object { $_.Name.VariablePath.UserPath -eq $e.ParameterName }); if ($exact.Count) { $to=$exact }
        if (!$to.Count -and $e.ParameterName -in $common -and $f.Body.ParamBlock.Attributes.Count) { continue }
        if ($to.Count -ne 1) { throw "$($f.Name) has no -$($e.ParameterName): $where" }
        $value=if ($e.Argument) { $e.Argument } elseif ($i+1 -lt $call.CommandElements.Count) { $call.CommandElements[$i+1] }
        if ($value -is [Management.Automation.Language.ArrayLiteralAst] -and $to[0].StaticType -ne [object] -and !$to[0].StaticType.IsArray) { throw "-$($e.ParameterName) of $($f.Name) takes one value: $where" }
    }
}
foreach ($word in 'HKCU:','HKLM:','System32','.exe"','NamedPipe','DllImport','Administrator') { if ($text.Contains($word)) { throw "Windows only: $word" } }

# The helper, from the Windows one: the same checks of what the app asks for.
$run=Read-Source 'com.nimloft.obscura.sdPlugin\elevated\run.ps1'
$top=[regex]::Match($run,'(?s)\A.*?(?=# From the same locked file\.)').Value
$version=[regex]::Match($top,'(?m)^# Helper version: .*$').Value
if (!$version) { throw 'The start of run.ps1 was not found.' }
$run=$run.Replace($top,@'
# Hopscura for Linux: does what the app asks, as this user. Made by tools/linux.ps1 from the Windows helper.
#VERSION#
#   run.ps1           one run: reads request.json, accepts only the fixed choices below
#   run.ps1 -Monitor  reports Obscura's state and latency while the app is open
param([switch]$Monitor)
$ErrorActionPreference = 'Stop'
$folder = { param($Name,$Fallback) $v = [Environment]::GetEnvironmentVariable($Name); (@($v,"$([Environment]::GetFolderPath('UserProfile'))/$Fallback")[!($v -and $v.StartsWith('/'))]) + '/hopscura' }
$data = & $folder 'XDG_STATE_HOME' '.local/state'
$settings = & $folder 'XDG_CONFIG_HOME' '.config'
$status = Join-Path $data 'status.json'
$null = [IO.Directory]::CreateDirectory($data)
# One of each at a time. The lock goes when this process ends.
try { $lock = [IO.File]::Open("$data/$(if ($Monitor) { 'monitor' } else { 'run' }).lock",'OpenOrCreate','ReadWrite','None') } catch [IO.IOException] { exit 0 }
$tool = Join-Path $PSScriptRoot 'hopscura.ps1'
$text = [Management.Automation.Language.Parser]::ParseFile($tool,[ref]$null,[ref]$null)
'@.Replace("`r`n","`n").Replace('#VERSION#',$version)+"`n")
foreach ($c in @(
    @('$tool.Ast.Find(','$text.Find('), @('# From the same locked file.','# From the tool itself.'),
    @("(Get-ItemProperty -LiteralPath 'HKCU:\Software\Hopscura' -Name Timeline -ErrorAction SilentlyContinue).Timeline -ne '0'","!([IO.File]::Exists(`"`$settings/Timeline.json`") -and [IO.File]::ReadAllText(`"`$settings/Timeline.json`").Trim('`"') -eq '0')"),
    @("    `$common = @{","    if (`$action -eq 'killswitch') { throw 'The kill switch is Obscura''s own on Linux, and always on.' }`n    `$common = @{"),
    @('            # Hopscura.cmd checks the provider and ids. Custom servers cannot be sent here: they need an administrator prompt.','            # The tool checks the provider, ids and servers. dns-rules asks for a password.'),
    @("`$mode -notin 'set','pause','resume','blocking','speed'","`$mode -notin 'set','custom','pause','resume','blocking','speed'"),
    @("            `$list = [string]`$request.providers","            if (`$mode -eq 'custom') {`n                `$servers = @(`$request.servers | ForEach-Object { [string]`$_ }); `$name = [string]`$request.template`n                if (`$servers.Count -lt 1 -or `$servers.Count -gt 4 -or @(`$servers | Where-Object { `$_ -notmatch '\A[0-9A-Fa-f.:]{2,45}\z' }).Count) { throw 'Enter one to four DNS server IP addresses.' }`n                if (`$name.Length -gt 300) { throw 'Invalid DNS over TLS name.' }`n                `$spec.servers = `$servers; `$spec.template = `$name`n            }`n            `$list = [string]`$request.providers"),
    @('No request from the Stream Deck key.','There is no request.')
)) { if (!$run.Contains($c[0])) { throw "Not found in run.ps1: $($c[0])" }; $run=$run.Replace($c[0],$c[1]) }
$null=Read-Ast $run 'run.ps1'
foreach ($word in 'HKCU:','HKLM:','System32','.cmd'')','ProgramData') { if ($run.Contains($word)) { throw "Windows only in run.ps1: $word" } }

$null=[IO.Directory]::CreateDirectory($Out)
if (!$PSBoundParameters.ContainsKey('Out')) { Get-ChildItem -LiteralPath $Out -File | Remove-Item }     # Nothing left from an earlier build.
[IO.File]::WriteAllText((Join-Path $Out 'run.ps1'),$run)
[IO.File]::WriteAllText((Join-Path $Out 'hopscura.ps1'),$text)
# The DNS relay, from the Windows one. .NET has its own AES-GCM here, and no X25519 yet, so that follows RFC 7748.
$relay=Read-Source 'com.nimloft.obscura.sdPlugin\elevated\DnsRelay.cs'
$from=$relay.IndexOf("    // ---- Windows' own cryptography."); if ($from -lt 0) { throw 'The cryptography in DnsRelay.cs was not found.' }
$relay=$relay.Substring(0,$from)+@'
    // ---- Cryptography
    static class Curve {
        static readonly System.Numerics.BigInteger P = (System.Numerics.BigInteger.One << 255) - 19;
        static System.Numerics.BigInteger Mod(System.Numerics.BigInteger v) { v %= P; return v.Sign < 0 ? v + P : v; }
        public static byte[] Multiply(byte[] scalar, byte[] point) {       // RFC 7748, section 5
            var k = (byte[])scalar.Clone(); k[0] &= 248; k[31] &= 127; k[31] |= 64;
            var u = (byte[])point.Clone(); u[31] &= 127;
            System.Numerics.BigInteger x1 = Mod(new System.Numerics.BigInteger(u, true)), x2 = 1, z2 = 0, x3 = x1, z3 = 1; int swap = 0;
            for (int t = 254; t >= 0; t--) {
                int bit = k[t / 8] >> (t % 8) & 1; swap ^= bit;
                if (swap == 1) { var m = x2; x2 = x3; x3 = m; m = z2; z2 = z3; z3 = m; }
                swap = bit;
                System.Numerics.BigInteger a = x2 + z2, aa = Mod(a * a), b = x2 - z2, bb = Mod(b * b), e = Mod(aa - bb), da = Mod((x3 - z3) * a), cb = Mod((x3 + z3) * b);
                x3 = Mod((da + cb) * (da + cb)); z3 = Mod(x1 * Mod((da - cb) * (da - cb))); x2 = Mod(aa * bb); z2 = Mod(e * (aa + 121665 * e));
            }
            if (swap == 1) { x2 = x3; z2 = z3; }
            var r = Mod(x2 * System.Numerics.BigInteger.ModPow(z2, P - 2, P)).ToByteArray(true); Array.Resize(ref r, 32); return r;
        }
        // The shared secret of their key with a new one of ours, or with the given one (tests).
        public static byte[] Agree(byte[] theirs, byte[] privateKey, byte[] publicKey, out byte[] mine) {
            var secret = privateKey ?? RandomNumberGenerator.GetBytes(32); var nine = new byte[32]; nine[0] = 9;
            mine = publicKey ?? Multiply(secret, nine);
            var o = Multiply(secret, theirs); if (o.All(x => x == 0)) throw new CryptographicException("Bad key.");
            return o;
        }
    }
    static class Gcm {
        // The 16-byte tag is at the end of the encrypted text. A changed text fails here.
        public static byte[] Run(bool seal, byte[] key, byte[] nonce, byte[] aad, byte[] text) {
            int size = seal ? text.Length : text.Length - 16; if (size < 0) throw new CryptographicException("Too short.");
            var o = new byte[size];
            using (var g = new AesGcm(key, 16)) {
                if (!seal) { g.Decrypt(nonce, Cut(text, 0, size), Cut(text, size, 16), o, aad); return o; }
                var tag = new byte[16]; g.Encrypt(nonce, text, o, tag, aad); return Join(o, tag);
            }
        }
    }
}
}
'@.Replace("`r`n","`n")
foreach ($c in @(
    @("        udp.IOControl(unchecked((int)0x9800000C), new byte[4], null);   // A client that went away must not stop the loop.`n",''),
    @('(Environment.OSVersion.Version.Build >= 20348 ? (SslProtocols)12288 : SslProtocols.None)','SslProtocols.Tls13'),
    @('string key = from + ">" + name + ":" + port;','string key = from + ">" + name + ":" + port + "@" + addresses[0];    // Not one to a server used earlier.'),
    @('// Windows checks the certificate and its name.','// .NET checks the certificate and its name.'),
    @("    // ---- Windows' side",'    // ---- Lookups from this computer'), @('    // Windows repeats a lookup','    // The system repeats a lookup'), @('// Windows did not ask for them.','// Nobody asked for them.'),
    @([regex]::Match($relay,'\A(//[^\n]*\n)+').Value,"// Hopscura's own DNS service for Linux. Made by tools/linux.ps1 from the Windows one.`n// It answers on a loopback address only, reaches providers from the VPN's address only, and never sends an unencrypted lookup.`n// Oblivious DNS follows RFC 9230, with the hybrid encryption of RFC 9180.`n")
)) { if (!$c[0] -or !$relay.Contains($c[0])) { throw "Not found in DnsRelay.cs: $($c[0])" }; $relay=$relay.Replace($c[0],$c[1]) }
foreach ($word in 'DllImport','bcrypt','Windows'' ','Environment.OSVersion') { if ($relay.Contains($word)) { throw "Windows only in the DNS relay: $word" } }
# Built into the program that runs the scripts.
$engineOut=Join-Path $Out 'engine'; $null=New-Item -ItemType Directory -Force -Path $engineOut
[IO.File]::WriteAllText((Join-Path $engineOut 'dns-relay.cs'),$relay)
foreach ($name in 'Engine.csproj','Engine.cs','powershell.config.json') { [IO.File]::WriteAllText((Join-Path $engineOut $name),(Read-Source "linux\engine\$name")) }
foreach ($name in 'dns-rules','dns-relay.ps1','hopscura-dns.service','hopscura-dns-relay.service','entry-rules','hopscura-entry-rules.service','install.sh','hopscura.desktop','com.nimloft.hopscura.policy') { [IO.File]::WriteAllText((Join-Path $Out $name),(Read-Source "linux\$name")) }
"Linux version: $($mine.Count) functions, $(@($text -split "`n").Count) lines."
