# Hopscura

**Two hops. Your rules.** An independent companion for Obscura VPN by [Nimloft](https://nimloft.com/).

Choose a Mullvad exit, control which countries Obscura can use for the first hop, and see the route you actually got. Hopscura works with [Obscura VPN](https://obscura.net/) on Windows. Use the desktop app, a Stream Deck key, or the terminal.

**[Download the latest release](https://github.com/Nimloft/Hopscura/releases/latest)** · [Release notes](CHANGELOG.md)

![Desktop overview showing Brussels as the Obscura relay, Amsterdam as the Mullvad exit, QUIC transport and a matching route](docs/images/desktop-overview.png)

*Example connection with sample data. Obscura chooses the relay from eligible servers. Hopscura ranks exits and can measure the actual routes through the VPN.*

## Get started

Install and sign in to the official Obscura VPN app on 64-bit Windows first. Hopscura is an independent project, unaffiliated with Obscura or Mullvad. It uses Obscura’s local Windows service interface, which may change between releases.

| Interface | How to start |
| --- | --- |
| Desktop | Extract the entire ZIP, keep the folders together and open `Hopscura.exe`. Choose **Set up helper**, then **Connect**. Use **Find a new exit** to move to another server. Minimize to the tray to keep monitoring. |
| Stream Deck | With Stream Deck 6.4 or later open, double-click the `.streamDeckPlugin` file. Drag **Hopscura → Fastest exit** onto a key. The plugin runs silently with the desktop app closed. |
| Terminal | Open `Hopscura.bat` from the extracted ZIP. Option **2** opens the VPN controls. Option **4** previews a private shortlist without connecting. |

The app and plugin work independently and share two Windows scheduled tasks. Approve the administrator prompt to install or update the helper. They keep whichever helper is newer, but use matching versions if you install both.

The app checks GitHub for a newer version when it opens and once a day. The plugin does the same when you open a Fastest exit or Exit picker key's settings. Nothing is downloaded until you choose to. Turn off **Check for updates** in the app's **Settings** to stop both.

**Settings** also has **Start with Windows**, which opens Hopscura in the tray, and **Close to tray**. The tray icon shows a green dot when connected and an amber one for a warning. Right-click it to connect, disconnect, find a new exit, or choose a profile or favourite.

## A one-press route outside your country

![Stream Deck example keys for connecting, favourites, timers and firewall inspection, with live route, latency and benchmark panels](docs/images/stream-deck-controls.png)

*Example layout rendered by the plugin. The bottom row shows three Session dashboard pages for Stream Deck +.*

1. Select the **Fastest exit** key and leave **Saved profile** blank.
2. Set **Route** to **Both outside my country**. This uses your Windows region, even when you travel. Add any other countries to **Exclude both**.
3. Enable **Separation** to keep the two hops in different countries. Enable **Strict mode** to check the selected country and monitor later changes.
4. Set **Choose by** to **Benchmark 3 routes and connect**. Turn on **Route badge** to see the country pair and transport.
5. **Press** while disconnected to connect. **Hold for 0.7 seconds** while connected to find another route. A short press while connected disconnects. Hold during a job to cancel it.

For example, if your Windows region is the UK, a route through **Brussels → Amsterdam** satisfies both rules. A London relay would violate the home-country exclusion. An Amsterdam relay with an Amsterdam exit would violate separation.

<details>
<summary>See the Fastest exit settings for this example</summary>

![Fastest exit settings with Both outside my country, Separation, Strict mode and Benchmark 3 routes and connect selected](docs/images/fastest-exit.png)

</details>

### Which ranking mode should I use?

| Goal | Choose | What happens |
| --- | --- | --- |
| Get online quickly | **Fastest estimate** | Ranks eligible exits using estimates and recent history. Standard ranking pings servers directly through the physical adapter. |
| Compare latency before a call or game | **Benchmark 3 routes and connect** | Visits up to three exits, takes five TCP measurements per visit, and connects to the winner. Each visit briefly interrupts connectivity. |
| Compare download speeds too | **Test Top 5 through Obscura** | Revisits shortlisted exits over several rounds and includes a download test. This takes longer and uses more data. |

**Privacy Mode** skips direct ranking probes and the physical-adapter IP lookup. Without recent measurements, the exits nearest your Windows region come first. You can still benchmark them through the tunnel. The winning exit is the best of the routes tested. Obscura may choose a different relay on reconnection.

## More ways to use it

### Apply a travel profile automatically

![Desktop Profiles editor with route, countries chosen by name, separation, strict mode and privacy preferences](docs/images/desktop-profiles.png)

In **Profiles**, create `Travel`, choose **Both hops outside my country**, search for any other countries to avoid and save. The app asks before discarding unsaved changes. In **Networks**, select `Travel` and choose **Link profile**. This can reconnect immediately and whenever the monitor recognises that network. A network name alone cannot establish trust. Use **Forget** to unlink it.

Enter `Travel` in a Stream Deck key’s **Saved profile** field to reuse it. A saved profile overrides the key’s route settings. Applying a profile with empty relay lists clears an existing filter.

### Keep a favourite exit or investigate a slow connection

- In the app, choose **Add this exit** on **Overview** while connected to keep up to 12 favourites. Connect to them there or from the tray icon. They are separate from Stream Deck keys.
- **Find a new exit** skips the current exit and any used in the last 30 minutes, unless nothing else fits your rules. It appears next to the reason when a connection is SLOW or LOSS.
- Assign **Favourite exit** to a particular server, or use **Instant connect** to reuse a known good exit. **VPN timer** can disconnect or pause the VPN for a set period. A pause that ends while the PC is asleep reconnects when it wakes, and a failed reconnection is tried up to ten times.
- On Stream Deck +, turn **Exit picker** to highlight a server and press to connect. Turn **Session dashboard** to page 7 for the live route, 8 for route history or 9 for benchmarks. Press on a history page to browse entries.
- In the desktop app, compare **Route history** with **Benchmarks**. Look at jitter and failures alongside latency. Use **Check exit & DNS** for a separate check of the public exit and DNS.

### Know why a connection gets a warning

The monitor probes the tunnel about every 20 seconds and takes the first three readings after connecting as the baseline. After eight probes, a key can show one of two warnings.

| Warning | Meaning | On the key |
| --- | --- | --- |
| **LOSS** | At least three of the last five probes failed. The probes that succeed can still look fast. | `LOSS 3/5` |
| **SLOW** | The median of the last five probes is above your limit. | `SLOW 82 ms` |

The limit starts at the baseline plus 50% plus 20 ms, so a 30 ms baseline warns above 65 ms. Change it under **Settings → Slow connection warning** in the app or **SLOW limit** in a Fastest exit key's settings. The app and all keys share it. The overview also shows the baseline as **Normal latency**, the limit and the reason for any warning.

**Slow or failing** in the key's settings chooses what each key does: show the warning, switch to the fastest exit, or do nothing. On **SLOW** it switches only when another exit should be clearly faster. On **LOSS** it moves to the best-ranked other exit, and works from a saved server list if the tunnel has stopped. Strict mode and relay filters need a live list, so they can keep it on the failing exit. It goes back if the new exit is worse, and waits ten minutes between switches.

Exits that were slow are skipped for 30 minutes, unless every exit you allow was slow.

## Route controls and limits

**Strict mode** checks the exit against Obscura’s catalog before the tool connects. Direct switches and retries inherit the selected country. A new strict ranking, profile, shared two-hop route or reset can change the policy. External switches can connect briefly before the monitor detects a violation and disconnects. **Strict mode is not a kill switch.** Traffic may resume outside the VPN.

In **Firewall**, use **Check blocked servers**, **Update server list** or **Restore defaults**. On Stream Deck, assign **Relay firewall** to the reset action and hold for two seconds. This clears the active policy and keeps saved profiles.

Keep Stream Deck or the desktop app running for background strict checks, history and network switching. Closing both stops the helper after its heartbeat expires. The firewall rule persists. The desktop app defaults to private ranking for unprofiled connections. Saving a profile does not connect until you apply it or bind it to a network.

The last 720 tunnel samples and 100 benchmark visits, plus any network bindings, are local to the Windows user under `HKCU\Software\Hopscura`. **Clear route data** removes these measurements without removing bindings or Stream Deck session history.

## Terminal shortcuts

Run `Hopscura.bat` and choose **2** for VPN controls. Windows asks for administrator rights to use the Obscura service and Windows Firewall.

| Key | Action |
| --- | --- |
| A | Connect with both hops outside your Windows region |
| X | Connect with both hops outside a list of countries, such as GB,US |
| D / E | Toggle country separation or strict enforcement for the next ranked connection |
| B / H | Benchmark eligible routes or display recent measurements |
| F / N | Inspect and refresh the firewall or bind a profile to this network |
| M | Toggle Privacy Mode for this menu session |
| R | Apply a persistent first-hop country filter immediately |
| C | Clear the Hopscura firewall rule and relay policy |
| S | Save or overwrite a named connection profile |
| P | List profiles and connect using one |
| 8 | Watch actual hops, transport, route status and tunnel latency |
| 7 | Run a separate exit and DNS check |

From the launcher, **4** produces a private international shortlist without elevation or connecting. Option **3** uses direct network probes.


## What the controls verify

Privacy Mode skips the physical-adapter IP lookup and direct relay and exit pings. It uses the Windows region and recent measured history. Unmeasured exits sort by distance from that region, worked out on your PC. It still fetches Obscura and Mullvad server lists through the normal network route. Obscura performs its own relay handshakes. Other keys with ordinary ranking enabled can still make direct probes.

The firewall filter blocks outbound traffic from the standard installation of `Obscura VPN\obscura.exe` to disallowed IPv4 addresses in the published relay list. The rule is named `Nimloft.Hopscura.RelayBlock`. It affects the official app too, including after disconnect or reboot. Applying a filter can interrupt an existing connection. Clear it with **C** before uninstalling. A manual recovery command in administrator PowerShell is `Remove-NetFirewallRule -Name Nimloft.Hopscura.RelayBlock`. Clear the stored policy with **C** as well to prevent reapplication.

Filtered tool and plugin connections refresh the address list. Changes to relay addresses between refreshes, app-managed reconnects, and connections already in progress can evade a static IP block. This feature is experimental. It does not guarantee geographic isolation or act as a kill switch.

**Match** means the service reports the requested exit ID and an allowed first-hop country. **No target** means there is no recorded exit to compare, as with a connection established before installation. **Incomplete** means data is unavailable. The tool requests disconnection if a newly selected relay fails an active country filter at connect time. Later changes are warnings unless strict mode detects a country violation. This comparison uses the service report and cannot independently establish geographic location or DNS routing.


## Troubleshooting and removal

- If a key says **FAILED**, check `%LOCALAPPDATA%\Hopscura\last-run.log` and `status.json` in the same folder. Remove personal details, addresses and network names before sharing logs.
- If no relays qualify, review both the shared exclusions and separation. To allow exits in a specific country while excluding others, choose separate hop settings and specify the exit list. Use **Exclude countries on both** to block only the countries you list.
- To uninstall, turn off **Start with Windows**, forget any linked networks and restore firewall defaults first. If you enabled custom DNS, open **2 → 4 → 4** in the launcher to restore Obscura DNS. Remove the plugin from Stream Deck, close the app, and remove the extracted files. Once neither interface needs the helper, an administrator can remove **Hopscura** and **Hopscura Monitor** in Task Scheduler and delete `C:\ProgramData\Hopscura`.
- Profiles and measurements stay under `HKCU\Software\Hopscura`. The machine policy lives under `HKLM\SOFTWARE\Hopscura`. Session history stays in `%LOCALAPPDATA%\Hopscura`.

See the [terminal and DNS guide](docs/terminal.md) for command-line options, custom DNS and NextDNS.

## Build and test

On x64 Windows with .NET Framework 4.8, run `./gui/build.ps1` in PowerShell. The optional `-Preview` build produces `backup/Preview.exe`, which renders the desktop pages using a sample connection. The plugin requires Node.js 20 or later for tests and Elgato’s CLI for packaging.

```powershell
node --test tests/*.test.js
./tests/Hopscura.Tests.ps1
./tests/tool.ps1
./tests/routes.ps1
./tests/features.ps1
streamdeck validate com.nimloft.obscura.sdPlugin
streamdeck pack com.nimloft.obscura.sdPlugin
```

[MIT license](LICENSE)
