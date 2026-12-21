# Release notes

## Hopscura 1.0.0

The first release of Hopscura, an independent companion for [Obscura VPN](https://obscura.net/) on Windows. Use the desktop app, a Stream Deck plugin or the terminal. Each works on its own.

### Find a fast exit

- **Rank Mullvad exits** in your country or outside it, using direct pings and recent latency history. Quick ranking takes fewer measurements.
- **Benchmark three routes** through the tunnel and connect to the best one measured. Benchmarking briefly interrupts the VPN.
- **Test the top five** for latency, jitter, failures and download speed. Cancelling restores the previous connection.
- **Filter exits** by country, region, hosting company, Mullvad-owned hardware, RAM-only servers, DAITA or number per city.
- **Privacy Mode** ranks without direct pings or a lookup of your physical connection's country. It uses past sessions, then the exits nearest your Windows region.

### Control both hops

- Keep both hops outside your Windows region, exclude specific countries, or require a different country for each hop.
- **Strict mode** checks the exit before connecting and disconnects if the monitor later sees a country violation. It is not a kill switch.
- **Relay firewall** limits which first-hop relays Obscura can use. Inspect, refresh or reset it from any interface. The block affects the official app and persists across restarts.
- **Choose countries by name** from a searchable list in the app. Codes such as `NL, BE` work too.
- **Profiles** save a route setup by name. The app remembers the last one you chose and asks before discarding changes. Link one to a network and it applies when Windows joins that network.

### Understand your connection

- See the relay, exit, transport and latency in one window, and whether the route matches the one requested.
- **LOSS and SLOW are separate warnings.** A key shows `LOSS 3/5` when probes fail and `SLOW 82 ms` when latency rises above your limit.
- **Set the latency limit** in the app or in a Fastest exit key's settings. Both share one value. The app shows the baseline, limit, current latency and reason for any warning.
- **Route history and benchmarks** record latency, jitter and failures on your PC.
- **Exit and DNS check** shows the public IP address, country and DNS servers in use, through Mullvad's check service.

### Desktop app

- **Find a new exit** skips the current exit and those used in the last 30 minutes. It appears next to any SLOW or LOSS warning.
- **Favourite exits** keep up to 12 servers one click away.
- The main banner shows each step and a progress bar while connecting or benchmarking, with a Cancel button.
- **Tray icon** shows whether you are connected or have a warning. Its menu connects, disconnects, finds a new exit and opens your profiles and favourites.
- **Settings** has Start with Windows, Close to tray, the update check and the slow connection limit.

### Stream Deck

- **Fastest exit** connects or disconnects with a press. Hold it to find another route or cancel a job. The key shows the exit and latency.
- **Choose what a slow or failing connection does:** show the warning, switch to the fastest exit, or do nothing. Switching works for LOSS as well as SLOW, and with Privacy Mode on. Settings are confirmed with Stream Deck after each change.
- **Instant connect** returns to the last healthy exit and **Favourite exit** connects to one server.
- **VPN timer** disconnects after a delay or pauses the VPN and reconnects later, even if the PC was asleep when the pause ended. Traffic can leave outside the VPN during a pause.
- **Privacy check** and **Relay firewall** keys run the same checks as the app.
- On Stream Deck +, **Exit picker** lists the fastest exits on the touch strip. **Session dashboard** shows latency, traffic, history, switches, route and benchmarks.
- **Optional recovery** retries a dropped connection while a Fastest exit key is visible.

### DNS and settings

- Use NextDNS over HTTPS with servers near your exit, any custom DNS servers, or your own network's DNS.
- Reach Obscura's content blocking and experimental settings from the terminal menu.

### Updates

- The app and plugin tell you when GitHub has a newer version. You choose when to download it, and can turn the check off in the app.

### Requirements

64-bit Windows 10 or 11 with Obscura VPN installed. The plugin needs Stream Deck 6.4 or later. Windows asks for administrator approval once to set up the helper.

Hopscura is unaffiliated with Obscura or Mullvad.
