# Hopscura

**Two hops. Your rules.** An independent companion for Obscura VPN by [Nimloft](https://nimloft.com/).

Choose a Mullvad exit, control which countries Obscura can use for the entry server, and see the route you actually got. Pick your DNS provider, block traffic if the VPN drops and check what sites can see. Hopscura works with [Obscura VPN](https://obscura.net/) on Windows and Linux. Use the desktop app, the terminal or, on Windows, a Stream Deck key.

**[Download the latest release](https://github.com/Nimloft/Hopscura/releases/latest)** · [Release notes](CHANGELOG.md)

![Overview with VPN is on in large letters over a pixel map of the route, then Brussels as the entry server, Amsterdam as the exit server, and the Pause and Disconnect buttons, with profiles and favourites below](docs/images/desktop-overview.png)

*Example connection with sample data. Obscura chooses the entry server from those you allow. Hopscura ranks exits and can measure the actual routes through the VPN.*

## Get started

**On Linux,** follow the [guide for Linux](docs/linux.md). It has the desktop app and the terminal version, and says what differs. The rest of this page is about Windows.

Install and sign in to the official Obscura VPN app on 64-bit Windows first. Hopscura is an independent project, unaffiliated with Obscura or Mullvad. It uses Obscura’s local Windows service interface, which may change between releases.

| Interface | How to start |
| --- | --- |
| Desktop | Extract the entire ZIP, keep the files together and open `Hopscura.exe`. The welcome guide sets up the helper, a route, DNS, the kill switch and notifications, then connects and tests them. Use **Change exit** to move to another server. Minimize to the tray to keep monitoring. |
| Stream Deck | With Stream Deck 6.4 or later open, double-click the `.streamDeckPlugin` file. Drag **Hopscura → Fastest exit** onto a key. The plugin runs silently with the desktop app closed. |
| Terminal | Open `hopscura-engine.exe` from the extracted ZIP for a menu. `hopscura-engine -Help` lists the commands. |

![Second step of the welcome guide, with three routes to choose from](docs/images/desktop-welcome.png)

You can skip the guide and open it again under **Settings → Backup and help**.

The app has no installer and runs from whichever folder you extract it to. It adds nothing to the Start menu and doesn't copy itself anywhere. Only the background helper is set up in Windows: a program in `C:\ProgramData\Hopscura` and two scheduled tasks. Your settings, history and logs are kept in `%LOCALAPPDATA%\Hopscura`. Hopscura brings everything it needs, so you do not have to install .NET, and it does not use PowerShell.

### If Windows shows a warning

Hopscura isn’t code-signed yet, so Windows SmartScreen may say it doesn’t recognise the app. Download it only from this repository or [nimloft.com/downloads](https://nimloft.com/downloads). To check that the file hasn’t changed, compare its SHA-256 fingerprint with the one next to the file on the [release page](https://github.com/Nimloft/Hopscura/releases/latest):

```bat
certutil -hashfile Hopscura-1.8.1-Windows-x64.zip SHA256
```

If they match, choose **More info → Run anyway**.

The app and plugin work independently and share two Windows scheduled tasks. Approve the administrator prompt to install or update the helper. They keep whichever helper is newer, but use matching versions if you install both.

The app checks GitHub for a newer version when it opens and once a day. The plugin does the same when you open a Fastest exit or Exit picker key's settings. Nothing is downloaded until you choose to. **Get version**, at the top right, then downloads it into your Downloads folder and checks it against the SHA-256 checksum that GitHub lists. A file that does not match is deleted. This catches a damaged or changed download, not a release that was wrong to begin with. You install it yourself, and the app says how. Turn off **Check for updates** under **Settings → App** to stop both. **Check now** there asks GitHub at once, also while the daily check is off.

### Find your way around

- Press **Ctrl+K** to search for a country, city, server, profile, page or setting and go straight to it. Choosing a country or city connects to a fast exit there. **Connect to a server Mullvad owns** does the same with only its own servers. **Ctrl+1** to **Ctrl+5** open the places at the top, **Ctrl+Tab** the next page there, and **Esc** leaves a profile's form.
- The two small buttons in the bottom right corner are **Minimize to tray** and **Mini window**. The **Mini window**, also in the tray menu, is a small always-on-top view with your exit, latency and a Connect button. Drag it anywhere.
- **Settings → App → Look** has a light theme and text sizes up to 150%. Both follow Windows unless you choose.
- Point at an **i**, or press it, for more about a setting. Groups with an arrow say what is set and open when you press them.

![Overview in the light theme](docs/images/desktop-light.png)

**Settings** also has **Start with Windows**, which opens Hopscura in the tray, and **Close to tray**. Add **Connect when Hopscura starts** to be on the VPN soon after you sign in. It uses the profile you last connected with, and leaves a linked network’s profile in charge. If Obscura’s service did not start with Windows, connecting starts it. The tray icon shows a light dot when connected and an amber one for a warning. Right-click it to connect, disconnect, change exit or entry, or choose a profile or favourite. If the kill switch is blocking the internet, you can turn it off there too.

**Overview** says **VPN is on** or **VPN is off** in large letters, with the profile under it. It says **Internet blocked** in amber while the kill switch blocks the internet. The largest button is an orange **Connect** or a light **Disconnect**. Left of it are the entry and exit servers, or what Connect will use while you are off. Press the entry for **Change entry** and its rules, or the exit for **Change exit**, **Other server in Amsterdam**, with the name of the city you are in, and **Choose a city or server**. While it finds a new server, that one says **Choosing…**, and the steps are under the large letters.

Every other page has the same state and buttons in the bar at the bottom, also **Pause**.

**To pause the VPN**, press **Pause** beside **Disconnect** and choose 5, 15 or 30 minutes, an hour, or **Another length…** of up to 24 hours. It is also in the tray menu and in search. The VPN disconnects, and Hopscura connects again by itself with the profile or exit you had. **Overview** says when, and **Pause options** there makes the pause longer or keeps the VPN off.

- Programs use your normal connection during a pause, also with the kill switch on.
- **Add 15 minutes**, under **Pause options** beside **Connect**, makes the pause longer. A minute before the VPN comes back you get a notification, also when other notifications are off.
- **Connect** ends the pause early. **Stay disconnected**, under **Pause options** and in the tray menu, keeps the VPN off.
- Any other connection ends the pause too, such as a schedule or another network you join. Losing the same Wi-Fi for a moment does not.
- If you were connected without a profile and that exit has gone or stays silent, Hopscura takes another in the same country.
- The app, including in the tray, or Stream Deck must be open when the pause ends. Otherwise Hopscura connects when you open it again, up to a day later. The app asks before it quits during a pause.
- If connecting fails, it tries ten times in all over about 35 minutes, and then tells you that the VPN is still off.

**Wi-Fi with a sign-in page**, as in a hotel or café, often does not work until you turn the VPN off. When Hopscura notices such a network, **Overview** and the tray menu offer **Sign in**. That opens the page in your browser. If Obscura is in the way, the VPN is paused first, for 10 minutes at most, and comes back soon after the system sees the internet. Until then you are not protected. Hopscura goes by what Windows or NetworkManager says about the network. If that says nothing, it asks when Obscura cannot connect on a network you just joined.

The line at the bottom has the kill switch, DNS, latency and privacy check. Choose one to open its page. **Check now** there does that at once. On Windows, the switch beside **Kill switch** turns it on or off.

Your profiles and favourites are under the large buttons. Press one to connect with it. Point at it for **⋯**, or right-click it, to see more about it, with **Edit** for a profile, and **Rename…** and **Remove from favourites** for a favourite. The one in use has an orange light and comes first. Pressing it shows its menu. If there are more than four profiles or two favourites, **Show all** has the rest.

**Privacy check** says how many checks passed, such as **4 of 4 passed**. Press it to see them. **Check now** runs a check when this exit has none. A [privacy check](#check-your-privacy) counts for the exit and DNS provider it was made with, for a day. After that, or when you move, it says **Check now** again.

**Overview** also has a map with your country, the entry server and the exit. It is behind the large letters and uses the room that the buttons leave. While the VPN is off it shows your last route. It zooms in on short routes. When the map is turned off, **Recently** shows the last five events from the **Timeline** there instead. Your country comes from Windows settings. Nothing looks up your location. The map has a switch in **Settings**. The bunny that runs while connecting stays still when animation is turned off in Windows.

While the kill switch is off, **Off** is amber on Overview. The bar at the bottom of the other pages also says what happens next, such as a schedule or a change of exit.

There are five places at the top. **Profiles** holds your profiles and when each is used: **Programs and times**, for programs, schedules and changing exit regularly, and **Networks**. **Protection** holds **Kill switch** and **DNS**. **Activity** holds **History** and **Tests**. Each is a tab beside the title. **Tests** is one page, with the privacy check, the site check and the speed tests.

**My settings** is the route used when no profile is chosen. Choose **⋯** on it on **Overview**, then **Edit**, to change it. Changes are saved at once, for the next time you connect. If you are connected with it, it then says **Reconnect**. Press it to use them now. **Save as profile** keeps a copy under a name, for a network, a program or a Stream Deck key. **Use as My settings**, at the end of a profile’s form, copies its options the other way. A key can also use these settings directly: enter `My-settings` as its **Saved profile**.

## A one-press route outside your country

![Stream Deck example keys for connecting, favourites, timers and firewall inspection, with live route, latency and measurement panels](docs/images/stream-deck-controls.png)

*Example layout rendered by the plugin. The bottom row shows three Session dashboard pages for Stream Deck +.*

1. Select the **Fastest exit** key and leave **Saved profile** blank.
2. Set **Route** to **Both outside my country**. This uses your Windows region, even when you travel. Add any other countries to **Exclude both**.
3. Turn on **Different countries for each hop** beside **Hops**. Turn on **Strict mode** to disconnect if a hop ends up in the wrong country.
4. Enter `DataPacket` in **Avoid hosts** if one company should not host both ends. Set **Choose by** to **Compare 3 routes and connect**. Turn on **Route badge** to see the country pair and transport.
5. **Press** while disconnected to connect. **Hold for 0.7 seconds** while connected to find another route. A short press while connected disconnects. Hold during a job to cancel it.

For example, if your Windows region is the UK, a route through **Brussels → Amsterdam** satisfies both rules. A London entry server would violate the home-country exclusion. An Amsterdam entry server with an Amsterdam exit would violate separation.

<details>
<summary>See the Fastest exit settings for this example</summary>

![Fastest exit settings with Both outside my country, Different countries for each hop, Strict mode, DataPacket under Avoid hosts, the choice for owned servers, Compare 3 routes and connect, and Other server in the same city selected](docs/images/fastest-exit.png)

</details>

The bunny runs and hops across two servers while a key is connecting or testing. To keep keys still, turn off **Animation** in any Hopscura key's settings. It applies to all of them.

### Which ranking mode should I use?

| Goal | Choose | What happens |
| --- | --- | --- |
| Get online quickly | **Fastest estimate** | Ranks eligible exits using estimates and recent history. Standard ranking pings servers directly through the physical adapter. |
| Compare latency before a call or game | **Compare 3 routes and connect** | Visits up to three exits, takes five TCP measurements per visit, and connects to the winner. Each visit briefly interrupts connectivity. |
| Compare download speeds too | **Test Top 5 through Obscura** | Revisits shortlisted exits over several rounds and includes a download test. This takes longer and uses more data. |

**Don't ping servers to choose an exit**, under **Advanced** in a profile, is called **Privacy Mode** in the terminal. It skips direct ranking probes and the physical-adapter IP lookup. Without recent measurements, the exits nearest your Windows region come first. You can still compare them through the tunnel. The winning exit is the best of the routes tested. Obscura may choose a different entry server on reconnection.

## More ways to use it

### Apply a travel profile automatically

![Profiles page with My settings and Travel, each with a map of the cities where it can exit and what it does, and Travel marked In use](docs/images/desktop-profiles.png)

**Profiles** lists what you have. Each card says the route, the entry server, the DNS provider, the other options, and when the profile is used: on a network, with a program or at a time. With room to spare, a map at the top of each card shows the cities where that profile can exit. It is there after your first connection, and is drawn from the server list that Hopscura already has. **Connect** and **Edit** are under it. **In use** marks the one you are connected with, and its button says **Reconnect**. **Delete profile** is at the end of a profile's form. Choose **New profile**, name it `Travel`, choose **Both hops outside my country**, search for any other countries to avoid and save. The app asks before discarding unsaved changes. In **Profiles → Networks**, select `Travel` and choose **Link profile**. This can reconnect immediately and whenever the monitor recognises that network, unless you are already connected with `Travel`. A network name alone cannot establish trust. **Your networks** lists every network you have linked or trusted. **Remove** takes one off the list.

![The form of a profile with its route, countries chosen by name, a switch for different countries, and closed groups for the entry server, exit servers, DNS and advanced options](docs/images/desktop-profile.png)

To rename a profile, choose **Edit**, change its name and save. Networks, programs, schedules and Stream Deck keys that use it follow, and you stay connected. A key on a page you have not opened yet keeps working, and takes the new name when it appears. Scripts with the old name keep working until another profile takes that name.

Enter `Travel` in a Stream Deck key’s **Saved profile** field to reuse it. A saved profile overrides the key’s route settings. Applying a profile without entry server rules clears the existing ones.

### Start from maximum privacy

Choose **New profile → Private profile** on **Profiles**. It opens a new profile that is filled in already. Look it over, change what you like and save it. Nothing is saved or connected before that. It works like any other profile, also on a Stream Deck key.

| It sets | Why |
| --- | --- |
| Exits only in Switzerland, Estonia, Finland and Poland. Entry servers only in Switzerland, Czechia and Poland | They are outside the Fourteen Eyes intelligence alliance. For exits, Mullvad also owns servers there that are not at DataPacket. |
| Different countries for each hop | No single country has both servers. |
| Only servers Mullvad owns, and none at DataPacket | When this was written, DataPacket hosted every entry server in these countries, so another company hosts your exit. |
| Strict mode | Disconnects if a hop ends up in the wrong country. |
| No pings to choose an exit | Servers are not pinged from your own connection to choose one. |
| Obscura DNS | Mullvad answers your lookups inside the VPN, so no other company sees them. |

- Your own country, from Windows settings, is left out of both lists.
- Which countries to trust is your decision. An alliance is only one way to look at it, and every country has laws that can force a company to hand over data.
- **Also for this PC**, at the bottom, has five settings that a profile cannot hold. The kill switch, the post-quantum tunnel, packet padding and a new WireGuard key for every connection should be on. Reaching local networks behind your router should be off, because that traffic goes outside the VPN. It shows how each is set, with a button to change it. Strict mode needs the kill switch most, because without it your traffic can leave outside the VPN after a disconnection.
- When this was written, 20 exits and three entry servers fitted. Expect it to be slower, above all outside Europe. If none is available, Hopscura does not connect.
- It does not make you anonymous. Sites still know you by your accounts, cookies and browser.

### Keep one hosting company from seeing both ends

Obscura runs your entry server and Mullvad your exit, but both rent most of their servers from hosting companies. When Hopscura was last updated, about nine in ten of Obscura's entry servers were at DataPacket, which also hosts many of Mullvad's exits. A company with both ends could compare when traffic goes in and comes out.

- **Overview** says so when one company hosts both. Choose **Avoid it** to leave that company's exits out from the next connection on. Press a server there to see who hosts it.
- To choose yourself, search under **Exit servers → Hosting companies to avoid for your exit** in a profile or **My settings**, or fill in **Avoid hosts** in a Fastest exit key's settings.
- Some countries only have exits at one company. When this was written, 13 had them only at DataPacket, such as Türkiye, Mexico and South Africa. If you choose a country that your choice leaves without exits, the app warns you.
- This changes only your exit. Your entry server can still be at a company you avoid, because nearly all of them are at DataPacket. A favourite connects to its server whichever company hosts it.
- Mullvad publishes who hosts its servers. Obscura does not, so Hopscura goes by who the entry server's address belonged to when this version was made. If it does not know, it says so.

### Exit only at servers Mullvad owns

Mullvad owns some of its servers and rents the rest. A rented server belongs to a hosting company.

- Press the exit on **Overview** to see whether Mullvad owns the server or rents it, and whether it runs from RAM only, which leaves nothing on a disk. When this was written, every exit Obscura uses was RAM-only.
- To use only its own servers, turn on **Only exit at servers Mullvad owns** under **Exit servers** in a profile or My settings, or **Owned servers** in a Fastest exit key's settings. **Other server** and **Change entry** keep to it.
- When this was written, 118 of 516 exits were its own, in 13 countries. If you choose a country without any, the app warns you.
- An owned server can still stand in a hosting company's building and use its network. You can combine this with companies to avoid.
- A favourite connects to its server whoever owns it.

### Keep a favourite exit or investigate a slow connection

- In the app, choose **Add this exit** beside **Favourites** on **Overview** while connected to keep that server, or any server in its city. Give one your own name, such as Streaming, with **Rename…** under **⋯**. You can keep 12. Connect to them there or from the tray icon. **Undo** puts back one you just removed. They are separate from Stream Deck keys.
- **To exit in one city or at one server**, press the exit on **Overview** and choose **Choose a city or server**. Type a city, a country or part of a server's name, such as `nl-ams`. A city connects to the fastest exit there and leaves out the hosting companies you avoid. A server you choose by name is used whatever company hosts it. This is for one connection and does not change your profile. To keep it, set a profile's **Route** to **Choose exit countries** and fill in **Or in one of these cities**. Countries and cities there add up.
- **To never use a server again**, press the exit on **Overview** and choose **Never use this server**. Hopscura moves to another exit, in the same city if you chose the city and it has another server, and skips that one for everything it does, including Stream Deck. The list is under **Profiles**, with **Use again**. If a pause or an automatic step should go back to a blocked server, it takes another in the same country. Obscura's own app does not know the list.
- **Change exit** skips the current exit and any used in the last 30 minutes, unless nothing else fits your rules. It keeps the profile this connection was made with, unless you have chosen another since. Press the exit on **Overview** to find it while you are connected. When a connection is SLOW or LOSS, Overview also has an orange button for it.
- **Change entry**, under the entry server on Overview, keeps your exit and moves to the fastest other entry server your rules allow. The VPN has to disconnect for a few seconds. With the kill switch off, programs can use your normal connection in that time, so Hopscura asks first. The server you left is skipped until you next connect in another way. If your profile names one entry server, the button is off. It is also in the tray menu, in search, and as a keyboard shortcut.
- **Other server**, beside **Change exit**, moves to another server in the city you are in and keeps your profile’s rules. Set **When held** on a Fastest exit key to do the same from Stream Deck.
- If a server that Hopscura picked does not answer, the next one in the ranking gets its turn, up to two more. An exit you chose yourself, such as a favourite, is never swapped for another. If it does not connect within 45 seconds, you go back to your earlier connection.
- Assign **Favourite exit** to a particular server, or use **Instant connect** to reuse a known good exit. **VPN timer** can disconnect or pause the VPN for a set period. A pause that ends while the PC is asleep reconnects when it wakes, and a failed reconnection is tried up to ten times.
- On Stream Deck +, turn **Exit picker** to highlight a server and press to connect. Turn **Session dashboard** to page 7 for the live route, 8 for route history or 9 for recent measurements. Press on a history page to browse entries.
- The **Latency graph** key shows the last ten minutes. Press it for jitter and lost pings.
- **Activity → History** shows your latency, what happened, your last seven days and how each exit does at different times of day. Ranking uses the time of day unless you turn that off there.
- In the desktop app, compare **History** with the measurements on **Tests**, both under **Activity**. Look at jitter and failures alongside latency.

### Measure download and upload speed

On **Activity → Tests**, **Test speed** measures the current exit without reconnecting. It uses about 35 MB. The table names the cities of each route. Point at them to see the servers. To compare exits, turn on **Also test download and upload** before **Compare routes**. That uses about 105 MB for three exits and stays on the one with the fastest download.

### Know why a connection gets a warning

The monitor probes the tunnel about every 20 seconds and takes the first three readings after connecting as the baseline. After eight probes, a key can show one of two warnings.

| Warning | Meaning | On the key |
| --- | --- | --- |
| **LOSS** | At least three of the last five probes failed. The probes that succeed can still look fast. | `LOSS 3/5` |
| **SLOW** | The median of the last five probes is above your limit. | `SLOW 82 ms` |

The limit starts at the baseline plus 50% plus 20 ms, so a 30 ms baseline warns above 65 ms. That is **Normal**. **Sensitive** adds 25% plus 10 ms, and **Relaxed** adds 100% plus 40 ms. Choose one under **Settings → App → Slow connection warning** in the app or **SLOW warning** in a Fastest exit key's settings. The app and all keys share it. **Overview** says whether latency is normal for this route and gives the reason for any warning. Point at the latency to see the baseline and the limit.

**Slow or failing** in the key's settings chooses what each key does: show the warning, switch to the fastest exit, or do nothing. On **SLOW** it switches only when another exit should be clearly faster. On **LOSS** it moves to the best-ranked other exit, and works from a saved server list if the tunnel has stopped. Strict mode and entry server rules need a live list, so they can keep it on the failing exit. It goes back if the new exit is worse, and waits ten minutes between switches.

Exits that were slow are skipped for 30 minutes, unless every exit you allow was slow.

## Check your privacy

![Tests page with a passed privacy check, the site check, the speed of the current exit and recent measurements](docs/images/desktop-checks.png)

**Activity → Tests → Check privacy** tests four things and says what to do about any that fail:

| Check | Passes when |
| --- | --- |
| Exit | Sites see a Mullvad address. |
| DNS | Only the provider you chose answers your lookups. From some exits, Mullvad's test sees no lookups. Hopscura then says that DNS could not be checked. |
| IPv6 | It goes through the VPN, or this connection has none. If Mullvad's test does not answer, Hopscura tries twice more. |
| Kill switch | It is on. Leaving it off is shown as a note, not a failure. |

**Why won't a site load?** looks up a site, opens it once through the VPN and tells you whether the DNS filter, the exit or the site itself is the likely cause. Hopscura does not save the site.

If the site seems to refuse your exit, choose **Find an exit that works**. Hopscura connects to up to five other exits within your profile, as different as possible, and keeps the first that loads the site. Each try drops the connection for a few seconds. If none works, you go back to the exit you had. A site can still ask you to prove you are human, or refuse you after you sign in.

### See what happened and why

![History with a latency graph, and under it a timeline of connections, a drop, a DNS change and what caused each one](docs/images/desktop-timeline.png)

**Activity → History** has your latency at the top and the **Timeline** under it. It lists connections, drops, warnings, DNS changes and blocked traffic. Each says what caused it, such as a schedule, a program, a network or Stream Deck. It never names the network, program or profile. Choose a kind beside its name to see only problems, connections, drops, DNS changes, the kill switch or Obscura settings. It records while the app or Stream Deck is open, stays on this PC, and can be cleared at the bottom of the page. Turn it off under **Settings → App**.

**Show notifications**, also under **Settings → App**, tells you when the VPN drops, even with the kill switch off, and when checks start failing. Kill switch warnings always appear.

## Block traffic if the VPN drops

Windows keeps a connection on the network it started on. So when the VPN connects, Hopscura closes connections that were opened before it, and programs reconnect inside. A download may stop once. Windows can only do this for IPv4 TCP connections, so a call that was already open, or an IPv6 connection, can stay outside until it ends. The kill switch stops those too.

Turn on the **kill switch** under **Protection → Kill switch** in the app. While the VPN is connected it does nothing you will notice. If the VPN drops, only Obscura can use the internet until it reconnects.

| To get back online | What happens |
| --- | --- |
| Wait | Obscura keeps trying to reconnect. |
| Choose **Disconnect** in Hopscura | The block is lifted. It returns with your next connection. |
| Pause the VPN in Hopscura | The block is lifted during the pause. It returns when the VPN connects again. |
| Choose **Turn off kill switch** on Overview or in the tray | The kill switch is off until you turn it on again. |
| Restart Windows | The block is gone until your next connection. Shutting down and starting again may not clear it. |

- Disconnecting in the official Obscura app counts as a drop, so traffic stays blocked.
- It does not protect the time between starting Windows and your first connection. Virtual machines, WSL and devices sharing this PC's connection are not covered.
- Profiles with strict mode or entry server rules need a live server list, so they cannot connect while traffic is blocked. Use one without them, or turn the kill switch off first.
- It cannot be used with **My network's DNS**. While it is on, servers are never pinged to choose an exit.

## Let it run by itself

These work while the app, including in the tray, or Stream Deck is open.

- **Untrusted networks.** In **Profiles → Networks**, trust your own network, then turn on **Connect automatically on networks I have not trusted**. It connects once each time you join, or when Hopscura starts there, and starts Obscura’s service if that has stopped. If connecting fails, it tries four more times over about 18 minutes. Networks are recognised by name, and a name can be copied.
- **Trusted networks.** On the same page, turn on **Disconnect on networks I trust** to turn the VPN off when you get home. It does so once each time you join, and not when a profile is linked to that network. If you connect there yourself, the VPN stays on. Programs then use your normal connection, also with the kill switch on.
- **Programs.** In **Profiles → Programs and times**, pair a program such as `game.exe` with a profile. Hopscura asks before switching, or waits for five quiet seconds if you choose that. It switches back when the program closes. It only acts while the VPN is connected, so what opens or closes during a pause counts after it.
- **Schedule.** Connect with a profile, disconnect, pause the VPN or change DNS at a set time on the days you pick. A time missed by more than ten minutes is skipped. If Obscura is reconnecting at that moment, a planned pause waits for it. If the VPN is paused already, the pause is made longer when needed. **Edit** changes a schedule or a program, and **Turn off** keeps it without using it.
- **Change exit regularly.** Move to a new exit every 1 to 24 hours, within the same profile, or in the same city if you chose a city or server yourself. It waits for a quiet minute, to avoid interrupting a call, game or download. If other programs keep the connection busy for half an hour, a gap of eight seconds is enough. It holds off while a program with its own profile is open.
- **Move away from a slow exit.** Off until you turn it on in **Profiles → Programs and times**. After a minute of SLOW or LOSS, Hopscura moves to another exit within the same profile. If you chose a city or server yourself, it moves to another server in that city. It waits for five quiet seconds, unless data is being lost. It moves at most every 10 minutes, and less often when moving does not help. It holds off while a program with its own profile is open.
- **Keyboard shortcuts.** In **Settings → App**, set your own for connecting, changing exit or entry, moving within the city, pausing the DNS filter and pausing the VPN for 15 minutes. These need the app open or in the tray.

## Choose your DNS

Obscura uses Mullvad's DNS inside the VPN. The **DNS** page can use another provider instead. Lookups still travel through the VPN, and the provider sees your exit's IP address rather than yours.

![DNS page with Control D Free in use over HTTPS, the provider list and the filters to choose from](docs/images/desktop-dns.png)

| Option | What you need |
| --- | --- |
| **Cloudflare, AdGuard DNS, Quad9, DNS.SB** | Nothing. Pick what to block, where there is a choice, and select **Apply**. |
| **Control D, Free** | Nothing. Blocks nothing, malware, ads and trackers, or adult sites as well. |
| **Control D, Premium** | The resolver ID of an endpoint in your Control D dashboard. |
| **NextDNS, Free** | Nothing. It does not block anything. |
| **NextDNS, Premium** | The profile ID from my.nextdns.io under **Setup**. A free NextDNS account has one too. Hopscura uses servers near your exit. |
| **Spread across providers** | What to block, and at least two providers. |
| **Hide my IP address (Oblivious DNS)** | Nothing. |
| **Custom servers** | IP addresses, and a DNS over HTTPS address for encryption. Windows asks for administrator approval. |
| **My network's DNS** | Nothing, but lookups leave **outside the VPN**. |

- Encrypted providers go through [dnsproxy](https://github.com/AdguardTeam/dnsproxy), which comes with Hopscura. It uses DNS over QUIC with Control D, NextDNS, AdGuard and Quad9. With the others it uses DNS over HTTPS, over HTTP/3 where that connects quicker. If that fails, it tries DNS over TLS.
- If dnsproxy cannot reach the provider, or stops, Windows' own DNS over HTTPS takes over with the same provider. **DNS** then shows **DNS over HTTPS, by Windows**. dnsproxy gets another try every minute. This needs Windows 11.
- Browsers can hide the name of a site with Encrypted Client Hello (ECH), if the site offers it. Windows' DNS cache sometimes loses the key for that, and Hopscura prevents it while dnsproxy or its own DNS service is in use. Obscura DNS and Windows' own DNS over HTTPS still have the problem.
- dnsproxy answers only this PC and can only send through a VPN adapter. It runs without administrator rights and ends when you go back to Obscura DNS.
- If a provider stops answering, sites may not load until you choose another. Hopscura never falls back to unencrypted DNS by itself.
- **Spread across providers** sends every lookup for a website to the same provider, so each one sees only part of what you visit. If it does not answer within 1.5 seconds, the next one is asked too.
- **Hide my IP address** sends each lookup sealed through a relay to dnscry.pt in Amsterdam, Frankfurt or Düsseldorf. The provider reads the lookup but sees the relay's address. The relay sees your exit's address but cannot read the lookup. To fetch its encryption key, Hopscura contacts the provider directly a few times a day, without a lookup. The VPN already hides your home address from every provider, so this adds a second layer. It is slower, and depends on two relays run by volunteers.
- For these two, a small DNS service runs on this PC in Hopscura's background task. It answers only this PC, connects only through the VPN, and always encrypts.
- **Pause filter for 5 minutes** turns filtering off and uses Mullvad DNS inside the VPN. The **DNS** key on Stream Deck does the same, or switches provider.
- **Test DNS speed**, on the same page, compares providers from your current exit.
- Choose a provider under **DNS** in a profile to apply it whenever that profile connects.
- To pick from your account, paste a Control D API token with **Read** access or a NextDNS API key. It is encrypted for your Windows account (on Linux, kept in your desktop's keyring) and only used to list your endpoints or profiles. Leave **Allowed IPs** empty for a Control D token, because your exit's address changes.

## Change Obscura’s own settings

**Settings → Obscura** has the same switches as the official app: **Post-quantum tunnel** and, under **Connection problems and extras**, **Packet padding**, **TCP/TLS tunnel** for networks that block the usual connection, and **Small MTU compatibility** for sites that never finish loading. They apply from the next connection. After a change, **Reconnect to apply** uses it straight away.

**WireGuard key** gives you a new key once a day or every time Hopscura connects. Obscura does it every 30 days by itself. The exit server sees this key, so changing it makes your connections harder to link. A new key is used from the next connection. **Change it now** makes one straight away.

**Protection → Kill switch** has both settings for your **local network**. **Keep printers and other devices on my network working** is about the kill switch: with it off, the kill switch blocks those too. You can choose it before you turn the kill switch on, and while the kill switch is off they always work. **Reach local networks behind your router** is for others, such as a second router, a guest network or an office range. That traffic goes outside the VPN, so leave it off on public Wi-Fi. If the kill switch is set to block your local network, it still does.

![Obscura settings page with the tunnel switches, how often the WireGuard key changes and the official app](docs/images/desktop-obscura.png)

Hopscura doesn’t need the official app to be open. **Quit and Disconnect** in the official app’s tray menu drops the VPN. To close it and stay connected, use **Settings → Obscura → Close the app** or **Close the Obscura app** in Hopscura’s tray menu.

You still need the official app to install or update Obscura, sign in and manage your subscription. It can’t tell you about updates while it’s closed, so open it now and then. Hopscura shows when your subscription ends or renews, and warns you in the last three days. While you’re connected, its helper asks Obscura for that date once a day if the official app hasn’t. It never shows or saves your account number.

## Route controls and limits

Strict mode and **Don't ping servers to choose an exit** are separate settings. Strict mode disconnects you if a hop is in the wrong country. The other only changes how an exit is chosen.

**Strict mode** checks the exit against Obscura’s catalog before the tool connects. Direct switches and retries inherit the selected country. A new strict ranking, profile, shared two-hop route or reset can change the policy. External switches can connect briefly before the monitor detects a violation and disconnects. **Strict mode is not a kill switch.** Traffic may resume outside the VPN unless you also turn the [kill switch](#block-traffic-if-the-vpn-drops) on.

**Entry server** in a profile picks the exact first server, such as `BRU-001`. Hopscura blocks the others in Windows Firewall, so this also affects the official app. If that server goes down, you cannot connect until you choose another. Use **More → Restore defaults** under **Protection → Kill switch → Allowed entry servers** to let Obscura pick again.

Obscura chooses a port each time it connects. If it picks 53, which is meant for DNS, **Overview** says so and offers to reconnect. It may pick 53 again. **Activity → History** shows the transport, such as **QUIC**, and the port in use.

**Protection → Kill switch → Allowed entry servers** has your entry server rules. **Change rules** opens them in the profile they come from. Connect with it again to use what you changed. **Check blocked servers** shows which ones Obscura cannot use. **More** has **Update server list** and **Restore defaults**. On Stream Deck, set **Entry server firewall** to **Restore defaults** and hold for two seconds. This clears the active policy and keeps saved profiles.

Keep Stream Deck or the desktop app running for background strict checks, history and network switching. Closing both stops the helper after its heartbeat expires. The firewall rule persists. The desktop app defaults to private ranking for unprofiled connections. Saving a profile does not connect until you apply it or bind it to a network.

The last 720 tunnel samples are in `%LOCALAPPDATA%\Hopscura\routes.ndjson`. The last 100 speed measurements, plus any network bindings, rules, 35 days of summaries and exit times, are in `%LOCALAPPDATA%\Hopscura\settings`. The timeline is `%LOCALAPPDATA%\Hopscura\events.ndjson`, and has its own **Clear timeline** button. **Clear route data** removes the measurements, summaries and exit times without removing bindings or Stream Deck session history.

## Terminal shortcuts

Open `hopscura-engine.exe`. Windows asks for administrator rights to use the Obscura service and Windows Firewall.

| Key | Action |
| --- | --- |
| A | Connect with both hops outside your Windows region |
| X | Connect with both hops outside a list of countries, such as GB,US |
| 1 / 2 | Rank the fastest exits in your country, or outside it |
| 3 | Filter servers by owner or hosting company |
| 4 / 5 | DNS, or Obscura's settings |
| 6 | Connect or disconnect |
| D / G | Toggle country separation or strict mode for the next ranked connection |
| B / H | Compare three routes and connect to the best, or show recent measurements |
| F / N | Check the firewall rule for entry servers, or link a profile to this network |
| M | Toggle Privacy Mode for this menu session |
| K | Turn the kill switch on or off |
| R | Choose which entry servers are allowed, by country or by name. It applies at once and stays |
| C | Clear the Hopscura firewall rule and entry server rules |
| S | Save or overwrite a named connection profile. Answer `Private` for one with [maximum privacy](#start-from-maximum-privacy) |
| P | List profiles and connect using one |
| Y / E | Move to another server in the same city, or to a new entry server with the same exit |
| T | Speed test |
| 8 | Watch actual hops, transport, route status and tunnel latency |
| 7 | Run a separate exit, DNS and IPv6 check |

If you do not give administrator rights, the menu still ranks exits, without connecting.


## What the controls verify

Without pings, Hopscura also skips the physical-adapter IP lookup and direct entry server and exit pings. It uses the Windows region and recent measured history. Unmeasured exits sort by distance from that region, worked out on your PC. It still fetches Obscura and Mullvad server lists through the normal network route. Obscura performs its own handshakes with entry servers. Other keys with ordinary ranking enabled can still make direct probes.

The firewall filter blocks outbound traffic from the standard installation of `Obscura VPN\obscura.exe` to disallowed IPv4 addresses in Obscura's list of entry servers. The rule is named `Nimloft.Hopscura.RelayBlock`. It affects the official app too, including after disconnect or reboot. Applying a filter can interrupt an existing connection. Clear it with **C** before uninstalling. A manual recovery command, in a Command Prompt with administrator rights, is `netsh advfirewall firewall delete rule name="Hopscura - blocked relays"`. Clear the stored policy with **C** as well to prevent reapplication.

Filtered tool and plugin connections refresh the address list. Changes to entry server addresses between refreshes, app-managed reconnects, and connections already in progress can evade a static IP block. This feature is experimental. It does not guarantee geographic isolation or act as a kill switch.

**Match** means the service reports the requested exit ID and an allowed entry server country. **No target** means there is no recorded exit to compare, as with a connection established before installation. **Incomplete** means data is unavailable. The tool requests disconnection if a newly selected entry server fails an active country filter at connect time. Later changes are warnings unless strict mode detects a country violation. This comparison uses the service report and cannot independently establish geographic location or DNS routing.


## Troubleshooting and removal

- If a key says **FAILED**, hold on to the message: it is also in `%LOCALAPPDATA%\Hopscura\status.json` until the next task. To report a problem, use **Settings → Backup and help → Show diagnostics**. You see the whole report before you copy it. It has only versions, states, options that are on or off, and the steps and error codes in `last-run.log` in the same folder. That log never has names, addresses, servers or countries in it, and neither does the copy. The message can, so read it before you share it.
- If no entry server qualifies, review both the shared exclusions and separation. To allow exits in a specific country while excluding others, choose separate hop settings and specify the exit list. Use **Exclude countries on both** to block only the countries you list.
- To uninstall, choose **Settings → Backup and help → Remove from this PC** in the app. It turns off the kill switch, restores Obscura's DNS, clears the entry server firewall rule and removes the background helper and its tasks. You can also delete your saved data. Then remove the plugin from Stream Deck and delete the extracted files.
- Without the app, run `hopscura-engine --remove` in a Command Prompt with administrator rights, in the folder you extracted.
- If nothing can reach the internet, the kill switch may be blocking it. Turn it off on Overview or in the tray, run `hopscura-engine -KillSwitch off` in the folder you extracted, or restart Windows.
- If DNS stops working, choose **Use Obscura DNS** under **Protection → DNS**, or press **4**, then **7**, in the terminal menu.
- Settings and profiles are files in `%LOCALAPPDATA%\Hopscura\settings`. Session history, latency samples and the timeline are in `%LOCALAPPDATA%\Hopscura`. What belongs to the whole PC, such as the entry server rules, is in `C:\ProgramData\Hopscura\state`, which only administrators can change. Versions before 1.6.0 kept settings in the registry, under `HKCU\Software\Hopscura`. That copy stays as a backup until you remove Hopscura and choose to delete your saved data.

See the [terminal and DNS guide](docs/terminal.md) for command-line options, DNS commands and the services Hopscura contacts.

## Privacy

Hopscura sends nothing to Nimloft. The [privacy policy](https://nimloft.com/privacy#more-apps) lists everything it connects to.

## How it's made

AI tools write most of Nimloft's code. We decide what each app should do and test it by hand on real PCs, which has taken hundreds of hours across our apps so far. If something doesn't work as it should, open an [issue](https://github.com/Nimloft/Hopscura/issues).

## Build and test

Hopscura is written in C#. The Stream Deck plugin is JavaScript, because Stream Deck runs it with Node.js. You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows or Linux, and either builds for both. The plugin's tests need Node.js 22 or later.

| Folder | What it is |
| --- | --- |
| `src/Engine` | Everything Hopscura does, with the parts for Windows and Linux |
| `src/Terminal` | `hopscura-engine`: the terminal version, which is also the background helper |
| `src/App` | The desktop app, with [Avalonia](https://avaloniaui.net/) |
| `src/Linux` | The installer and services for Linux |
| `src/Tools` | Makes the downloads |
| `src/Tests`, `src/Live` | The tests |

```sh
dotnet run --project src/Tools -- package
dotnet run --project src/Tests
dotnet run --project src/Tools -- ui
dotnet run --project src/Tools -- ui docs=<folder>
node --test tests/*.test.js
streamdeck validate com.nimloft.obscura.sdPlugin
```

`package` builds the programs for Windows and Linux, fetches dnsproxy and checks it against a fixed SHA-256, checks that every file has the same version, and creates the Windows ZIP, the `.streamDeckPlugin` file and the Linux archive. It prints their SHA-256 fingerprints.

`src/Tests` runs the engine on a stand-in for the system, the internet and Obscura. `ui` presses every button, list, search result and tray item in a copy of the app that reaches nothing. On Linux it needs `Xvfb`. With `usual-views=<folder>`, and the same with `small` or `large`, it presses everything in a real window and reports what opens out of view, is covered or is cut short. With `reach=<folder>` it draws **Profiles** with its maps. With `docs=<folder>` it makes this page's pictures of the app instead. `copy <system> <folder>` makes that copy for another computer. `tests/deck.test.js` runs the plugin as Stream Deck does, presses its keys and dials and changes its settings pages in Edge. `tests/linux-install.sh` installs, tries and removes the Linux download, on a computer you can throw away.

`dotnet run --project src/Live` tests the installed Hopscura with your real VPN. It connects and disconnects many times for about 20 minutes, and puts your setup back at the end. Close Hopscura and Stream Deck first.

### Make a release

1. Put the new version in `src/Directory.Build.props`, the plugin's `manifest.json` and `CHANGELOG.md`, and push it to `main`.
2. Run `src/Live` on Windows and Linux. GitHub cannot test a real VPN.
3. On GitHub, open **Actions → Draft release → Run workflow**. It runs the other tests on Windows and Linux, builds every download from that commit, and puts them in a draft release with the notes from `CHANGELOG.md`.
4. Read the draft under **Releases**, try the downloads, and choose **Publish release**. Nobody else sees it before that. To start again, run the workflow once more. It replaces the draft, and never touches a version that is out.

[MIT license](LICENSE). dnsproxy is made by AdGuard and comes under the [Apache 2.0 license](com.nimloft.obscura.sdPlugin/elevated/dnsproxy-LICENSE.txt). The ideas of spreading and hiding DNS lookups come from [tarzanDNS](https://github.com/doelio/tarzan-dns), also under the MIT license.
