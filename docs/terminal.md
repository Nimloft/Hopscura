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
| `-RamOnly` | | RAM-only servers only |
| `-Daita` | | DAITA servers only |
| `-Provider` | | Only this hosting company, as Mullvad names it (e.g. `M247`) |
| `-Rounds` | 3 | Exit test: visits per exit |
| `-PerVisit` | 4 | Exit test: latency samples per visit |
| `-SpeedMB` | 25 | Exit test: download size per exit in MB, 0 = skip the speed test |
| `-RankOnly` | | Rank without Administrator rights; no connecting |
| `-ExitCountries` | | Only exits in these countries, e.g. `DE,NL`. With `-Where International`, these may include your own |
| `-ExcludeCountries` | | Never exits in these countries, e.g. `US,GB` |
| `-ExitId` | | Connect to this exit, as Obscura names it (e.g. `mullvad-nl-ams-wg-005`), and exit |
| `-Disconnect` | | Disconnect Obscura and exit |
| `-LeakCheck` | | Run the leak check and exit |
| `-History` | | Read local Stream Deck sessions and server changes without elevation |
| `-Learned` | | Use recent Stream Deck latency data and temporary exclusions when ranking |
| `-Monitor` | | Watch the connection until Ctrl+C. Add `-AutoSwitch` to switch to the fastest exit when it gets slow, at most every 10 minutes |
| `-StatusFile` | | Write progress as JSON to this file, for other programs |
| `-ResultFile` | | With a ranking: write the ranked exits as JSON to this file |
| `-CancelFile` | | Stop the ranking or exit test when this file appears, keeping the connection as it was |
| `-HeartbeatFile` | | With `-Monitor`: stop when this file has not been touched for 20 seconds |



## Connection warnings

`-Monitor` prints `LOSS` when three of the last five probes fail and `SLOW` when their median passes the limit. The limit is stored as `SlowPercent` (0 to 300, default 50) and `SlowExtraMs` (5 to 500, default 20) under `HKCU\Software\Hopscura`.

## Shared route filters

```bat
Hopscura.cmd -BothHops Abroad -AvoidCountries 'DE,NL' -PrivacyMode -RankOnly
Hopscura.cmd -BothHops Exclude -AvoidCountries 'GB,US' -PrivacyMode -RankOnly
```

These commands preview a shortlist. Replace `-RankOnly` with `-CompareRoutes -SeparateCountries -StrictCountries` to benchmark with different countries for each hop and enforce the selected route. This changes the persistent relay filter.

## DNS and settings

From the ZIP, start `Hopscura.bat`, select **2** for VPN controls, then **4** for DNS or **5** for Obscura settings.

Custom DNS uses a scheduled task named **Obscura Custom DNS** running as SYSTEM to update Obscura's Windows name resolution policy while connected. For NextDNS, enter a profile ID and optional device name. The task checks nearby servers through the tunnel and selects two, with anycast as a fallback. Use **T** to check resolution, **F** to forget the saved NextDNS profile and **4** to return to Obscura’s default DNS and remove the DNS task.

## External services

Ranking uses Obscura and Mullvad server lists. Standard ranking can send direct pings and look up the physical connection’s country through Cloudflare. Privacy Mode skips those pings and the physical country lookup. Tunnel probes and speed tests use Cloudflare. The exit and DNS check uses Mullvad and can also check NextDNS. Session history and measurements stay on the PC.
