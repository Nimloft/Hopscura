# Command-line options

Open Command Prompt in `com.nimloft.obscura.sdPlugin\elevated` inside the extracted ZIP. Examples that connect or apply a filter can interrupt the current connection.

```bat
.\Hopscura.cmd -Where Local
.\Hopscura.cmd -Where International -Action T
.\Hopscura.cmd -Where Local -Action 1
.\Hopscura.cmd -CountryCode US
.\Hopscura.cmd -Where Local -RankOnly
.\Hopscura.cmd -Where International -ExitCountries 'DE,NL' -Action 1
.\Hopscura.cmd -Where International -ExcludeCountries US -Samples 3
.\Hopscura.cmd -ExitId mullvad-nl-ams-wg-005
.\Hopscura.cmd -LeakCheck
.\Hopscura.cmd -Monitor -AutoSwitch
```

| Option | Default | Meaning |
|---|---|---|
| `-Where` | | `Local` or `International`: rank straight away, without the menu |
| `-Action` | | With `-Where`: a rank number to connect to it, or `T` to test |
| `-CountryCode` | detected | Two-letter country code to use as home, e.g. `US`, `DE`, `UK` |
| `-Top` | 5 | Number of exits to show (1-10) |
| `-Samples` | 5 | Pings per address when ranking (3-15) |
| `-TimeoutMs` | 1000 | Ping timeout (200-5000) |
| `-MaxPerCity` | 2 | Maximum exits per city in the list, 0 = no limit |
| `-OwnedOnly` | | Mullvad-owned servers only |
| `-Provider` | | Only these hosting companies, as Mullvad names them (e.g. `M247,xtom`) |
| `-ExcludeProvider` | | Never exits at these hosting companies (e.g. `DataPacket`) |
| `-Rounds` | 3 | Exit test: visits per exit |
| `-PerVisit` | 4 | Exit test: latency samples per visit |
| `-SpeedMB` | 25 | Exit test: download size per exit in MB, 0 = skip the speed test |
| `-RankOnly` | | Rank without Administrator rights; no connecting |
| `-ExitCountries` | | Only exits in these countries, e.g. `DE,NL`. With `-Where International`, these may include your own |
| `-ExcludeCountries` | | Never exits in these countries, e.g. `US,GB` |
| `-ExitId` | | Connect to this exit, as Obscura names it (e.g. `mullvad-nl-ams-wg-005`), and exit |
| `-SameCity` | | With `-Where` and `-Action 1`: move to another server in the city you are connected to |
| `-NewEntry` | | Keep the exit and move to another entry server. Skips the ones just used until the next normal connection. Needs administrator rights |
| `-EntryServer` | | Only this entry server, e.g. `BRU-001`. Stays until you choose another or use `-ClearRelayFilter` |
| `-Disconnect` | | Disconnect Obscura and exit |
| `-LeakCheck` | | Check the exit, DNS and IPv6, then exit |
| `-SpeedTest` | | Measure latency, download and upload on the current exit, then exit. Needs administrator rights |
| `-CompareSpeed` | | With `-CompareRoutes`: also test download and upload, and keep the fastest download |
| `-History` | | Read local Stream Deck sessions and server changes without elevation |
| `-Learned` | | Use recent Stream Deck latency data and temporary exclusions when ranking |
| `-KillSwitch` | | `on`, `off`, `status` or `test`. See [Kill switch](#kill-switch) |
| `-BlockLan` | | With `-KillSwitch on`: also block printers and other devices on your network |
| `-DnsAction` | | `set`, `custom`, `pause`, `resume`, `blocking` or `speed`. See [DNS](#dns-and-settings) |
| `-DnsSpec` | | With `-DnsAction`: its options as JSON |
| `-Monitor` | | Watch the connection until Ctrl+C. Add `-AutoSwitch` to switch to the fastest exit when it gets slow, at most every 10 minutes |
| `-StatusFile` | | Write progress as JSON to this file, for other programs |
| `-LogFile` | | Add the steps, times and numbers of a run to this file, without servers, places, addresses or names |
| `-ResultFile` | | With a ranking: write the ranked exits as JSON to this file |
| `-CancelFile` | | Stop the ranking or exit test when this file appears, keeping the connection as it was |
| `-HeartbeatFile` | | With `-Monitor`: stop when this file has not been touched for 20 seconds |



## Timeline

Connections, drops and changes are added to `%LOCALAPPDATA%\Hopscura\events.ndjson`, one JSON object per line: `k` is the kind, `t` the time in milliseconds and `why` what caused it. It has no names of networks, programs or profiles, no addresses, and an error only when its text is a fixed one. The file is trimmed to the last 500 events when it passes 200 KB. Turn it off with **Keep a timeline** under **Settings → App** in the app.

## Connection warnings

`-Monitor` prints `LOSS` when three of the last five probes fail and `SLOW` when their median passes the limit. The limit is stored as `SlowPercent` (0 to 300, default 50) and `SlowExtraMs` (5 to 500, default 20) under `HKCU\Software\Hopscura`.

## Kill switch

These commands need administrator rights.

```bat
.\Hopscura.cmd -KillSwitch on
.\Hopscura.cmd -KillSwitch status
.\Hopscura.cmd -KillSwitch off
```

`-KillSwitch test` asks Windows whether it would accept the filters, then discards them without blocking anything.

The filters go straight into the Windows Filtering Platform, so they do not appear in the Windows Firewall list. They allow Obscura, its tunnel, traffic inside this PC and what Windows needs to join a network. DNS to devices on your network stays blocked. Windows drops the filters when it restarts. The choice is stored as `KillSwitch` under `HKLM\SOFTWARE\Hopscura`.

## Shared route filters

```bat
Hopscura.cmd -BothHops Abroad -AvoidCountries 'DE,NL' -PrivacyMode -RankOnly
Hopscura.cmd -BothHops Exclude -AvoidCountries 'GB,US' -PrivacyMode -RankOnly
```

These commands preview a shortlist. Replace `-RankOnly` with `-CompareRoutes -SeparateCountries -StrictCountries` to compare three routes with different countries for each hop, connect to the best and enforce the selected route. This changes the entry server rules.

## DNS and settings

From the ZIP, start `Hopscura.bat`, select **2** for VPN controls, then **4** for DNS or **5** for Obscura settings.

Obscura settings can also be changed directly, from an administrator PowerShell. Leave out `-TurnOn` to turn one off:

```powershell
.\Hopscura.cmd -ObscuraSetting tcp -TurnOn
.\Hopscura.cmd -ObscuraSetting reconnect
```

The settings are `quantum`, `padding`, `tcp`, `smallMtu` and `autoConnect`. `rotateKey` replaces the WireGuard key. `lan` reaches local networks behind your router, and applies at once. It adds routes for `10.0.0.0/8`, `172.16.0.0/12` and `192.168.0.0/16` through the router while connected, and removes them when you disconnect.

How often the key changes is stored as `KeyChange` (`daily` or `connect`) under `HKCU\Software\Hopscura`. Leave it empty for Obscura's own 30 days.

The DNS menu offers the same providers as the app. These commands need administrator rights and use PowerShell:

```powershell
.\Hopscura.cmd -DnsAction speed
.\Hopscura.cmd -DnsAction pause
.\Hopscura.cmd -DnsAction resume
```

Any DNS other than Obscura's uses a scheduled task named **Obscura Custom DNS** running as SYSTEM. It updates Obscura's Windows name resolution policy while connected and checks that the provider answers. For encrypted DNS, the task answers at `127.0.0.54` and runs dnsproxy behind that as Local Service, with Windows filters that only let it reach this PC and VPN adapters. Hopscura's own listener passes lookups on to it. In answers for HTTPS records it sets the lifetime of aliases to 0, because Windows' cache would otherwise return the alias without the record. It tries DNS over QUIC first where the provider has it, then DNS over HTTPS, then DNS over TLS. If none works or dnsproxy stops, Windows' own DNS over HTTPS answers, and dnsproxy gets another chance every minute. Encrypted DNS needs Windows 11. Hopscura registers each server with fallback to unencrypted DNS turned off. For NextDNS, the task checks nearby servers through the tunnel and selects two, with anycast as a fallback. Returning to Obscura DNS removes the task and restores the DNS over HTTPS settings it changed.

## External services

Ranking uses Obscura and Mullvad server lists. Standard ranking can send direct pings and look up the physical connection’s country through Cloudflare. Privacy Mode skips those pings and the physical country lookup. Tunnel probes and speed tests use Cloudflare. The speed test uploads random data. The privacy check uses test pages run by Mullvad and NextDNS, looks up a test address with your chosen DNS provider, and tries Cloudflare and Mullvad over IPv6. The site check opens the site you enter once through the VPN, and asks Cloudflare's DNS if your own has no answer. Session history, the timeline and measurements stay on the PC. A custom DNS provider receives your lookups. The DNS speed test looks up example.com with several providers. If you connect a Control D or NextDNS account, the app contacts `api.controld.com` or `api.nextdns.io` only when you ask it to list your endpoints or profiles. The update check contacts GitHub.
