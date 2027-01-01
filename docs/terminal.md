# Command-line options

Open Command Prompt in the folder of the extracted ZIP. On Linux, the command is `hopscura`. Most commands need administrator rights on Windows. It asks for them and shows the result in a new window, or you can open Command Prompt as administrator. Examples that connect or apply a filter can interrupt the current connection.

```bat
hopscura-engine -Where Local
hopscura-engine -Where International -Action T
hopscura-engine -Where Local -Action 1
hopscura-engine -CountryCode US
hopscura-engine -Where Local -RankOnly
hopscura-engine -Where International -ExitCountries DE,NL -Action 1
hopscura-engine -Where International -ExcludeCountries US -Samples 3
hopscura-engine -ExitId mullvad-nl-ams-wg-005
hopscura-engine -City Amsterdam
hopscura-engine -Pause 15
hopscura-engine -LeakCheck
hopscura-engine -Monitor -AutoSwitch
```

| Option | Default | Meaning |
|---|---|---|
| `-Where` | | `Local` or `International`: rank straight away, without the menu |
| `-Action` | | With `-Where`: a rank number to connect to it, or `T` to test. If `1` does not answer, the next two get their turn. Any other number is never swapped |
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
| `-City` | | Connect to a fast server in a city, by name or code, e.g. `Amsterdam` or `nl-ams`. More than one: `nl-ams,ie-dub`. If a name is in two countries, it lists the codes. With `-RankOnly` it only ranks them |
| `-ExitId` | | Connect to this exit, as Obscura names it (e.g. `mullvad-nl-ams-wg-005`), and exit |
| `-Status` | | Show the connection now |
| `-ProfileName` | | Connect with a saved profile |
| `-NewExit` | | Move to another exit, within the profile in use. Add `-ExitCountries`, `-Where` or `-ProfileName` to choose where |
| `-SameCity` | | Other server in the city you are connected to |
| `-NewEntry` | | Keep the exit and move to another entry server. Skips the ones just used until the next normal connection. Needs administrator rights |
| `-EntryServer` | | Only this entry server, e.g. `BRU-001`. Stays until you choose another or use `-ClearRelayFilter` |
| `-Disconnect` | | Disconnect Obscura and exit |
| `-Pause` | | Disconnect for this many minutes (1-1440). The app or Stream Deck connects again after that, and has to be open for it. The command says so when neither is |
| `-Resume` | | End a pause now and connect as before it |
| `-LeakCheck` | | Check the exit, DNS and IPv6, then exit |
| `-SpeedTest` | | Measure latency, download and upload on the current exit, then exit. Needs administrator rights |
| `-CompareSpeed` | | With `-CompareRoutes`: also test download and upload, and keep the fastest download |
| `-History` | | Read local Stream Deck sessions and server changes without elevation |
| `-Learned` | | Use recent Stream Deck latency data and temporary exclusions when ranking |
| `-KillSwitch` | | `on`, `off`, `status` or `test`. See [Kill switch](#kill-switch) |
| `-BlockLan` | | With `-KillSwitch on`: also block printers and other devices on your network |
| `-DnsAction` | | `set`, `custom`, `pause`, `resume`, `blocking` or `speed`. See [DNS](#dns-and-settings) |
| `-DnsSpec` | | With `-DnsAction`: its options as JSON |
| `-Monitor` | | Watch the connection until Ctrl+C. Add `-AutoSwitch` to switch to the fastest other exit when it gets slow or stops answering, at most every 10 minutes |
| `-StatusFile` | | Write progress as JSON to this file, for other programs |
| `-LogFile` | | Add the steps, times and numbers of a run to this file, without servers, places, addresses or names |
| `-ResultFile` | | With a ranking: write the ranked exits as JSON to this file |
| `-CancelFile` | | Stop the ranking or exit test when this file appears, keeping the connection as it was |



## Timeline

Connections, drops and changes are added to `%LOCALAPPDATA%\Hopscura\events.ndjson`, one JSON object per line: `k` is the kind, `t` the time in milliseconds and `why` what caused it. It has no names of networks, programs or profiles, no addresses, and never the text of an error, only that there was one. The file is trimmed to the last 500 events when it passes 200 KB. Turn it off with **Keep a timeline** under **Settings → App** in the app.

## Connection warnings

`-Monitor` prints `LOSS` when three of the last five probes fail and `SLOW` when their median passes the limit. The limit is stored as `SlowPercent` and `SlowExtraMs` in `%LOCALAPPDATA%\Hopscura\settings`. There are three: 25 and 10 (**Sensitive**), 50 and 20 (**Normal**, the default) and 100 and 40 (**Relaxed**). Other numbers count as the nearest of these.

## Kill switch

These commands need administrator rights.

```bat
hopscura-engine -KillSwitch on
hopscura-engine -KillSwitch status
hopscura-engine -KillSwitch off
```

`-KillSwitch test` asks Windows whether it would accept the filters, then discards them without blocking anything.

The filters go straight into the Windows Filtering Platform, so they do not appear in the Windows Firewall list. They allow Obscura, its tunnel, traffic inside this PC and what Windows needs to join a network. DNS to devices on your network stays blocked. Windows drops the filters when it restarts. The choice is stored as `KillSwitch.json` in `C:\ProgramData\Hopscura\state`.

## Shared route filters

```bat
hopscura-engine -BothHops Abroad -AvoidCountries DE,NL -PrivacyMode -RankOnly
hopscura-engine -BothHops Exclude -AvoidCountries GB,US -PrivacyMode -RankOnly
```

These commands preview a shortlist. Replace `-RankOnly` with `-CompareRoutes -SeparateCountries -StrictCountries` to compare three routes with different countries for each hop, connect to the best and enforce the selected route. This changes the entry server rules.

## DNS and settings

Open `hopscura-engine.exe` and press **4** for DNS or **5** for Obscura settings.

Obscura settings can also be changed directly. Leave out `-TurnOn` to turn one off:

```bat
hopscura-engine -ObscuraSetting tcp -TurnOn
hopscura-engine -ObscuraSetting reconnect
```

The settings are `quantum`, `padding`, `tcp`, `smallMtu` and `autoConnect`. `rotateKey` replaces the WireGuard key. `lan` reaches local networks behind your router, and applies at once. It adds routes for `10.0.0.0/8`, `172.16.0.0/12` and `192.168.0.0/16` through the router while connected, and removes them when you disconnect.

How often the key changes is stored as `KeyChange` (`daily` or `connect`) in `%LOCALAPPDATA%\Hopscura\settings`. Leave it empty for Obscura's own 30 days.

The DNS menu offers the same providers as the app. These commands need administrator rights:

```bat
hopscura-engine -DnsAction speed
hopscura-engine -DnsAction pause
hopscura-engine -DnsAction resume
```

`-DnsAction blocking` sets which content Obscura's own DNS blocks: `ad`, `tracker`, `malware`, `adult`, `gambling` and `socialMedia`. What you leave out is turned off:

```bat
hopscura-engine -DnsAction blocking -DnsSpec "{\"ad\":true,\"tracker\":true}"
```

Any DNS other than Obscura's uses a scheduled task named **Hopscura DNS** running as SYSTEM. It updates Obscura's Windows name resolution policy while connected and checks that the provider answers. For encrypted DNS, the task answers at `127.0.0.54` and runs dnsproxy behind that as Local Service, with Windows filters that only let it reach this PC and VPN adapters. Hopscura's own listener passes lookups on to it. In answers for HTTPS records it sets the lifetime of aliases to 0, because Windows' cache would otherwise return the alias without the record. It tries DNS over QUIC first where the provider has it, then DNS over HTTPS, then DNS over TLS. If none works or dnsproxy stops, Windows' own DNS over HTTPS answers, and dnsproxy gets another chance every minute. Encrypted DNS needs Windows 11. Hopscura registers each server with fallback to unencrypted DNS turned off. For NextDNS, the task checks nearby servers through the tunnel and selects two, with anycast as a fallback. Returning to Obscura DNS removes the task and restores the DNS over HTTPS settings it changed.

## External services

Ranking uses Obscura and Mullvad server lists. Standard ranking can send direct pings and look up the physical connection’s country through Cloudflare. Privacy Mode skips those pings and the physical country lookup. Tunnel probes and speed tests use Cloudflare. The speed test uploads random data. The privacy check uses test pages run by Mullvad and NextDNS, looks up a test address with your chosen DNS provider, and tries Cloudflare and Mullvad over IPv6. The site check opens the site you enter once through the VPN, and asks Cloudflare's DNS if your own has no answer. **Find an exit that works** opens it once or twice through each exit it tries. **Sign in** on a Wi-Fi network opens a test page of Microsoft, or of GNOME on Linux, in your browser. Session history, the timeline and measurements stay on the PC. A custom DNS provider receives your lookups. The DNS speed test looks up example.com with several providers. If you connect a Control D or NextDNS account, the app contacts `api.controld.com` or `api.nextdns.io` only when you ask it to list your endpoints or profiles. The update check and the download of a new version contact GitHub.
