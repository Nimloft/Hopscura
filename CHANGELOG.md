# Release notes

## Hopscura 1.8.1

Hopscura opens where you left it. Faults in 1.8.0 are fixed, and Overview is clearer. If you use the Stream Deck plugin, update it too, and install the new helper when Hopscura asks.

### Fixed

- **The window opens where it last was,** at the same size, also on a second screen with another scale. It always opened at the top left. The first time after updating it still does.
- **A profile with Obscura DNS** could leave you without working lookups when another DNS provider was in use.
- **Schedules** that are due together run in order of time, and one that waits for Obscura no longer holds up the others.
- **Changing exit every few hours** stays in the city you chose yourself.
- **My settings** is used when Hopscura connects by itself and there is no last profile, such as after bringing a backup to a new computer.
- **Custom DNS servers** that were never filled in can no longer be saved in a schedule or profile.
- **Dates** are in English, whatever language Windows is in.

### Clearer

- **The route on the map** is broken while the kill switch blocks the internet.
- **VPN is off** is dimmer than **VPN is on**, and the profile that **Connect** will use has an outline.
- **Pause** is in the bar at the bottom of every page, and says **Pause options** during a pause.
- **The latency graph** is cream, so a failed check stands out.
- **The Stream Deck keys** have the colours of the app, and the logo has its orange and black.

## Hopscura 1.8.0

A new look in black and orange. Pause the VPN for a while, choose a city or server, sign in to hotel Wi-Fi, and let Hopscura move away from a slow exit. Faults in 1.7.0 are fixed too. If you use the Stream Deck plugin, update it too, and install the new helper when Hopscura asks.

### New

- **A new look.** Black, with one orange for what is in use or comes next. **Overview** has the state in large letters over a pixel map of your route, large buttons for the entry, the exit, **Pause** and **Connect**, and a button for each profile and favourite. On Windows, the top line is also the title bar, so every page has more room. The light theme has the same new look, in warm paper colours. The old look is gone.
- **Five places instead of seven,** at the top instead of in a sidebar. **Programs and times** and **Networks** are under **Profiles**, and **Tests** is under **Activity**. **Ctrl+1** to **Ctrl+5** open them.
- **Check now** under **Settings → App** looks for a new version at once, and says what it found.
- **Turn the kill switch on or off on Overview,** with the switch at the bottom, on Windows.
- **Pause the VPN** for 5, 15 or 30 minutes, an hour or your own length, with **Pause** beside **Disconnect** on **Overview**, from the tray menu or from search. Hopscura then connects again by itself, with the profile or exit you had. **Connect** ends the pause early, **Add 15 minutes** makes it longer, and **Stay disconnected** keeps the VPN off. You get a notification a minute before the VPN comes back. Programs use your normal connection during a pause, also with the kill switch on.
- **Choose a city or server.** Press the exit on **Overview** and choose **Choose a city or server…** for a list with a search field. **Ctrl+K** finds them too. A profile with **Choose exit countries** can also have cities, with or without countries.
- **Move away from a slow exit.** Hopscura can change exit by itself when the connection stays SLOW or LOSS for a minute. It is off until you turn it on under **Profiles → Programs and times**. It keeps to your profile, or to the city you chose yourself.
- **Wi-Fi with a sign-in page.** Hopscura notices when a hotel or café network wants you to sign in, pauses the VPN if it is in the way, opens the page and connects again afterwards.
- **Disconnect on networks you trust.** The VPN can turn off by itself when you get home. It is off until you turn it on under **Profiles → Networks**.
- **Never use a server.** Press the exit on **Overview** and choose **Never use this server**. **Profiles** has the list, and **Use again**.
- **Find an exit that works for a site.** When the site check says that a site may refuse your exit, Hopscura can try up to five others and keep the first that loads it.
- **Scheduled disconnects and pauses,** beside connecting and changing DNS.
- **Favourite cities, with your own names.** Keep a city as well as a server, and call one Streaming with **Rename…**. Backups have them too.
- **Pause and city commands.** `-Pause 15`, `-Resume` and `-City Amsterdam` in the terminal. On Linux you can give them a key in your desktop's settings. Windows has a new keyboard shortcut for a pause of 15 minutes.
- **Account keys in the keyring on Linux.** Control D and NextDNS keys are encrypted there instead of in a plain file. Saved keys move the next time they are used.
- **Checked downloads.** **Get version** downloads a new version from GitHub and checks it against its checksum before you install it.

### Clearer

- **Notifications in the welcome guide.** It now offers to tell you when the VPN drops. If you skipped this before, turn on **Show notifications** under **Settings → App**.
- **Allowed entry servers** is the new name of **Blocked entry servers** under **Protection → Kill switch**. It said **Any country** beside that, as if all of them were blocked.
- **Programs and times** is the new name of the **Rules** tab, now under **Profiles**. Rules are now only those for entry servers. Its last two cards are side by side where there is room.
- **Activity → History** has **Route history** and **Timeline** on one page: latency at the top, then what happened, then your last seven days. The graph is taller where there is room.
- **Protection uses its room better.** **DNS** has the speed test beside the choice of provider, and **Kill switch** opens with **Allowed entry servers** showing.
- **A trusted network** says **Trusted** beside its name under **Profiles → Networks**.
- **City names on Overview** are no longer cut short with large text. They get smaller letters when there is little room.
- **Slow connection warning** says from which latency you get a warning, without the word that Stream Deck keys use for it.
- **Turn off** and **Turn on** are the new names of **Pause** and **Resume** beside a program or schedule. Pausing is now only about the VPN and the DNS filter, and **Protection → DNS** says **Pause filter for 5 minutes**.
- **Country flags** on **Overview**: on the map, on the entry and exit servers, and on favourites.
- **One card for your local network,** under **Protection → Kill switch**. **Reach local networks behind your router** moved there from **Settings → Obscura**. **Keep printers and other devices on my network working** can be changed while the kill switch is on, without turning it off, and chosen before you turn it on.
- **Spaces in profile names,** such as Max Privacy. Stream Deck keys with the old name keep working after you rename a profile.
- **Settings → App** has the version, the last check and **Check now** on one line under **Updates**. **Keep a timeline** is beside the notifications.
- **Profiles** shows everything a profile does, and which networks, programs and times use it. Where there is room, a map shows the cities where it can exit.
- **What you open comes into view.** A group, form or explanation that opened below the edge of the window had to be scrolled to. A page also keeps its place when you remove, save or turn off something in a list.
- **What happens next,** such as a schedule, is in the bar at the bottom of every page but **Overview**. It is shorter, and starts with the time.

### Fixed

- **Clicking a notification** about something else could count as a yes to an earlier question, such as **Switch to Work?** It now only opens Hopscura.
- **A new WireGuard key for every connection:** after a connection that failed in the terminal menu, the next one used the same key again.
- **Change entry** says so when it goes back to your old entry server and the kill switch does not start again.
- **Updating the helper during a DNS pause** could leave Obscura's own DNS filter off after the pause should have ended. It now comes back on time. A pause of another provider's filter also goes on for the time you chose.
- **Stream Deck keys** say **CHECK DNS** when the VPN connected but the DNS provider of the profile could not be set. They said that everything had worked.
- **The Exit picker and automatic switching on Stream Deck** could refuse exits they had chosen themselves, when you were in another country than the one set in Windows.
- **`-Monitor -AutoSwitch`** stays in the region of the profile in use, also when it was started without that profile.
- **Connect in the terminal menu** no longer skips the entry servers that **Change entry** skipped, also in strict mode.

## Hopscura 1.7.0

A new Overview that shows at a glance whether the VPN is on. It also tells you when the VPN drops, puts things where you look for them, and fixes more than twenty faults in 1.6.0. If you use the Stream Deck plugin, update it too, and install the new helper when Hopscura asks.

### New

- **A new Overview.** A slim panel at the top says **VPN is on** in green or **VPN is off** in grey, with one wide button to connect or disconnect. The entry and exit servers are between them, each with its country's flag. Press one to change it. The kill switch, DNS, latency and privacy check are in one line below.
- **Profiles and Favourites** are below that, one line each, with **Connect**. **⋯** has the details and **Edit** or **Remove from favourites**. The one in use is on top and says **In use**. Long lists show four, with **Show all**.
- **Connect and disconnect from every page.** A slim bar at the bottom shows the state and has the button.
- **A notification when the VPN drops,** also with the kill switch off. Turn on **Show notifications** under **Settings → App**. Kill switch warnings always appear, also when notifications are off.
- **Edit and Pause.** Programs and schedules can be edited, and a program can be paused, as schedules could already.
- **Connect to an exit you measured.** **Tests** has a **Connect** button beside each exit it can still find.
- **Change entry server rules where you see them.** **Change rules** under **Protection → Kill switch → Blocked entry servers** opens the profile they come from. When rules still apply that are not part of what you chose, **Overview** has **See rules**.

### Fewer settings

- **Tests is one page,** with the privacy check, the site check and the speed tests. The speed test for DNS providers is under **Protection → DNS**.
- **Slow connection warning** is one choice: **Sensitive**, **Normal** or **Relaxed**. Your own numbers become the nearest one. The Stream Deck key settings have the same choice.
- **Changing entry always asks** while the kill switch is off. The setting to stop asking is gone, also if you had used it.
- **The bunny** has no switch any more. It stays still when animation is turned off in Windows. Stream Deck keys keep their own switch.
- **Settings → Obscura** shows **Post-quantum tunnel**. The rest is under **Connection problems and extras**, which says what is on. On Windows, **Connect when the Obscura app opens** is only in the official app and the terminal.
- **Protection** starts with **Kill switch**. **Blocked entry servers** and **Keyboard shortcuts** are one line until you open them.
- **New profile** offers an empty or a private profile.
- **Overview** no longer says **Learning** beside the latency. Point at it to see why there are no warnings yet.

### Less empty space

- **Overview fits in the normal window** without scrolling. The route map is under the lists and fills the rest of the window, also when you make it larger. While the VPN is off it shows your last route. Without the map, **Recently** shows the last events there.
- **Tabs are beside the page title,** so every page starts higher up.
- **Two columns** in **Settings → App**, **Profiles**, a profile's form and **Tests**. In a small window they go back to one.
- **Tests** shows the results beside **Test speed**.
- **Timeline** has one line for each event. Point at it for all of the text.
- **Add program** and **Add to schedule** are beside their headings, and the form opens right under them.
- **Backup and help** is one card, with each button beside what it does.
- **Large windows** are used, instead of leaving wide empty edges.

### Easier to find

- **Automation** has its own place in the sidebar, with **Rules** and **Networks**. **Ctrl+1** to **Ctrl+7** open the seven places.
- **Your networks** is one list. Each network is on it once, whether it is linked, trusted or both, and **Undo** brings all of it back.
- **Firewall** is now called **Kill switch**, because that is what most people look for there.
- **DNS** has its own part in a profile's form, instead of being under **Advanced**.
- **Settings → App** has the slow connection warning under notifications, and the shortcuts last. A shortcut without keys says **Not set**.

### Clearer

- **Calmer pages.** Fewer frames and filled buttons, and shorter explanations in **Settings**.
- **The kill switch is amber on Overview while it is off.** On Windows, **Turn on** is beside it.
- **My settings** is a profile like the others. **Edit**, under **⋯** beside it on **Overview**, replaces the separate connection settings.
- **While connecting,** the panel stays the same size and says **Choosing…** instead of showing the old servers.
- **While the internet is blocked,** the panel says so once, and has **Turn off kill switch**.
- **One name for each thing,** in the app, mini window, tray, search and shortcuts: **Change exit**, **Change entry**, **Other server in Amsterdam**, **VPN is on**, **VPN is off** and **Internet blocked**. These were called several things before, such as **Find a new exit**. The terminal menu and the Stream Deck settings use the same names for changing servers.
- **Route history** also shows the transport and port in use.
- **The line beside the title of Overview,** and the bar on other pages, say what happens next, such as a schedule or a change of exit.
- **Route history** names cities instead of server codes. Its chart has a scale and says which time it covers.
- **Privacy Mode** is now called **Don't ping servers to choose an exit**, which is what it does. The terminal keeps the old name and option.
- **Names for profiles.** The form says which characters are allowed before you save.
- **Check privacy** is no longer at the top of every page it was on. It is in **Tests**, and on **Overview** when this exit has not been checked.
- The question about switching profile for a program waits while the kill switch is blocking the internet.
- **Exit** in the tray menu is now **Quit Hopscura**, because an exit is also a server.
- **Apply** on **DNS** can only be pressed when there is a change, and the welcome guide starts with the helper.

### Fixed

- **Privacy check:** with Oblivious DNS, it could warn of a DNS leak when there was none. That happened when one of its servers was slow and the next one was asked too.
- **Speed results** from versions before 1.6.0 show "—" for an upload that was not measured, instead of program text.
- **Holding a Stream Deck key** on a busy computer no longer counts as a short press, which disconnected the VPN.
- **Terminal menu:** **D** and **G** no longer remove your entry server rules. Ctrl+C while **6** connects now stops Obscura too, instead of only saying **Cancelled**.
- **`-NewExit`** by itself moves to another exit, within the profile in use. It only opened the menu.
- **`-BothHops` and `-Where`** work with or without capitals, and a `-DnsSpec` that is not JSON says so.
- **Search** says **Cancel** while something is running. It said **Connect** or **Disconnect**, and cancelled.
- **An older privacy check** names the DNS provider it was made with. It says when you have changed DNS provider since or the VPN is off, and is only green while it still counts.
- **Profile names** that Windows keeps for itself, such as `aux`, are refused. A profile with one could be lost.
- **The next change of exit** says **tomorrow** when it is not today.
- **Backups** include **Connect automatically on networks I have not trusted**, and the DNS providers you chose to spread lookups over.
- **Entry server rules** can be restored, and Hopscura can be removed, after another program changed its firewall rule.
- **`-AutoSwitch`** stays in the region of your profile, and no longer picks the exit that is failing.
- **Schedules** also connect when Obscura's service has stopped.
- **When a program with its own profile closes,** the connection from before comes back with its own rules, also if it was a favourite.
- **A linked network** no longer reconnects you when its profile is already in use.
- **Different countries for each hop** connects when one of the allowed entry countries has no server.
- When going back after a failed switch gives another exit, Hopscura says so. It no longer says that the earlier connection is back.
- Choosing an exit number that does not exist in the terminal is an error, instead of ending as if it worked.
- A change to local network access that failed is no longer kept.
- Time on the VPN is no longer counted twice after a file could not be saved.
- What Hopscura says about reconnecting, the kill switch and the privacy check is right in more cases.
- Cancelling, and an exit test that fails, also say so when you end at another exit that Obscura chose, in the app, the timeline, the terminal and on Stream Deck. It said that your previous connection was kept.
- **Avoid it** saves the hosting company in the profile this connection uses, instead of the one you chose last. **Change exit** stays in that profile.
- **Reconnect after a drop** on a Stream Deck key works again when you had once disconnected in the app and then connected in Obscura itself.
- Closing Hopscura while its window is maximised or minimised keeps the normal size and place of the window.
- In the terminal, `-Action 2` and higher never connect to another exit than the one with that number.
- In the terminal, `-DnsAction blocking` without options is refused, instead of turning every filter off.
- Importing a backup says so when Hopscura will then connect by itself on every network, because none is trusted on that computer.

## Hopscura 1.6.0

Written anew in C#, with DNS over QUIC on Windows, a profile for maximum privacy, and faster connections.

- **No more PowerShell.** The app, the background helper and the terminal version are now one C# program with everything they need inside. They start faster, and the same source makes the versions for Windows and Linux.
- **Updating from an earlier version.** Extract the ZIP into a new folder, open Hopscura and install the helper when it asks. Your settings, profiles, entry server rules, DNS provider and kill switch come along, and the old helper's scripts and tasks are removed. Afterwards you can delete the old folder. If you use the Stream Deck plugin, update it too. On Linux, run the new installer.
- **Where settings are.** On Windows they are now files in `%LOCALAPPDATA%\Hopscura\settings`. The old ones in the registry stay as a backup until you remove Hopscura and choose to delete your saved data.
- **The terminal** opens with `hopscura-engine.exe` instead of `Hopscura.bat` and `Hopscura.cmd`. The options have the same names. New are `-Status`, `-NewExit` and `-ProfileName` on Windows, and `-AutoSwitch` on Linux. In the menu, strict mode is now **G**, and **E** gives a new entry server.
- The downloads are larger, because .NET is inside.

### A clearer app

- **Favourites sooner.** The banner on **Overview** is lower, so your favourites and the connection settings are there without scrolling.
- **How protected you are, at a glance.** **Overview** says how many privacy checks passed, such as **Protected: 4 of 4 checks**, and which entry servers your rules allow. Press either for the details. A check counts for the exit and DNS provider it was made with, for a day. After that, or when you move, it says **Not checked on this exit**, and **Check now** runs one.
- **The map is between your two servers,** where you see it without scrolling. In a small window it stays at the bottom.
- **Undo when you remove something.** A program, a schedule, a linked network or a trusted network can be put back until you leave the page, as favourites could already.
- **Delete profile** is at the end of the form, away from **Save & connect**. The profile you are connected with says **Reconnect**.
- **Smaller things.** The notice about port 53 is one line. **Minimize to tray** is a small button beside **Mini window**. Tabs line up with the page in a wide window.
- **The banner** has its sunset in the middle and the evening behind **Connect**, so the button is easy to see.
- **Update the helper.** When a new version only needs its own helper, Hopscura says that instead of **Set up Hopscura**.
- **Choosing countries.** A double-click, or pressing **Enter** twice, no longer adds a second country such as Albania. The list closes after each choice.
- **One orange button.** Orange is now only for the main thing to do on a page. Other buttons are grey, and **New entry**, **New exit** and **Same city** look like buttons.
- **Cities in the speed table.** It says **Brussels → Amsterdam** instead of the names of the servers. Point at it to see those. Two exits in one city also show their number.
- **Reconnect to apply** is under **Settings → Obscura** only while this connection does not use a change yet.

### What else is new

- **New private profile.** A button on **Profiles** opens a new profile that is filled in already: two hops in different countries outside the Fourteen Eyes and outside your own, exits that Mullvad owns, no hosting company with both ends, strict mode, Privacy Mode and Obscura DNS. You can change all of it before you save. Under it, **Also for this PC** shows whether the kill switch, the post-quantum tunnel, packet padding and a new WireGuard key for every connection are on, and whether local networks behind your router are reached outside the VPN, with a button to change each. In the terminal, answer `Private` when you save a profile.
- **Networks you have not trusted.** If connecting by itself fails, Hopscura tries four more times over about 18 minutes, for example until you have signed in to a hotel's network. It also connects when Obscura's service has stopped, and says so when Obscura does not answer. Disconnecting or cancelling yourself is still respected. This needs the new helper.
- **DNS over QUIC and HTTP/3 on Windows.** Encrypted DNS now goes through dnsproxy, made by AdGuard, which comes with Hopscura. The first lookup of a new connection is a little quicker with Control D, NextDNS, AdGuard and Quad9. It can only send through the VPN. If it cannot reach your provider, Windows' own DNS over HTTPS takes over. **DNS** shows which one is in use. Install the new helper to use it.
- **ECH works more often on Windows.** Windows' DNS cache can lose the key that browsers need to hide a site's name (Encrypted Client Hello), if the site's address is an alias. With encrypted DNS through dnsproxy, **Spread across providers** and **Hide my IP address**, Hopscura now prevents that.
- **Connecting is faster.** The server lists are read at the same time, exits that are too far away to win are pinged twice instead of five times, and Hopscura notices at once that Obscura is connected. On Windows, each round of pings also takes about half the time.
- **Keys for the window.** **Ctrl+1** to **Ctrl+5** open the places in the sidebar, **Ctrl+Tab** the next page there, and **Esc** leaves a profile's form. The keyboard stays on the page when it changes.
- **Overview opens faster.** The map and the skyline are kept, so it opens about six times as fast.
- The banner no longer says **Finding an exit** for a moment after connecting or disconnecting, and says **Disconnecting** at once.
- A network that is linked to a profile and not trusted also gets the four extra tries.
- A program with its own profile that you open or close while the VPN is connecting is no longer missed. Hopscura switches, or asks, once it is connected.
- When an exit that Hopscura picked does not answer, it moves on to the next one in its ranking after about 10 seconds. Before, it waited 45 seconds and went back. An exit you chose yourself is never swapped for another.
- With **Spread across providers** and **Hide my IP address**, lookups no longer fail for up to two seconds after the VPN reconnects.
- A DNS speed test measures NextDNS correctly while NextDNS is in use.
- With lookups spread over providers, the leak check no longer warns about a DNS leak when a slow provider was joined by the next one you chose.
- A Stream Deck key no longer says **FAILED** when a short task ended just before it.
- An unfinished DNS server address, such as `8.8.8`, is refused at once. Before, Windows asked for permission first.
- A server list that was read ahead is only used for two minutes. After that, Hopscura reads it again.

### Linux

- **New entry** no longer disconnects the VPN. It goes through another exit in the same country, so programs cannot use your normal connection in between. The same goes for reconnecting, and for connecting to the same exit with other rules. If Obscura has no other exit in that country, it still has to disconnect, and Hopscura says so.
- You can choose a DNS provider while Obscura is disconnected. It failed after half a minute, and went back to Obscura DNS.
- **Forget the saved NextDNS and Control D IDs** in the terminal's DNS menu now removes them. Before, it failed and they stayed.
- **Firewall** opens with every text size. Before, it stayed empty with a size other than 100%.
- Without `systemd-resolved`, the leak check works, and Obscura's options and content blocking show.
- Your country is also found from older time zone names, such as `Asia/Calcutta`. With a time zone that has no country, such as UTC, **Both hops outside my country** and **New private profile** ask you to set one, instead of guessing from your language.
- The installer no longer stops because of a harmless warning. Removing Hopscura also removes its start at sign-in.
- Without a desktop to open, or when it cannot use its own folder, Hopscura says so and ends. Before, Ubuntu showed "Sorry, Ubuntu has experienced an internal error".
- After disconnecting, Hopscura waits until the tunnel is really gone. Connecting again right away hangs less often because of that.

Thank you to Pine ([devendra-ry](https://github.com/devendra-ry)) for reviewing 1.5.0 and fixing what they found: untrusted networks and the Linux version. The automatic tests on GitHub are theirs too.

## Hopscura 1.5.0

Exit only at servers that Mullvad owns, see what kind of server you are on, and find your way around shorter pages.

- **Hopscura for Linux.** The desktop app and a terminal version, with the same rankings, profiles, automation, checks and DNS providers. It is new and has only been tested on Ubuntu 26.04. There is no Stream Deck plugin for Linux. See the [guide for Linux](https://github.com/Nimloft/Hopscura/blob/main/docs/linux.md).
- **Only servers Mullvad owns.** Turn on **Only exit at servers Mullvad owns** in a profile, or on **Overview** for **My settings**, or **Owned servers** in a Fastest exit key's settings. Mullvad rents most of its servers, so there are fewer countries to choose from. If you choose one without any, the app says so in the profile, on **Overview** and in search.
- **What your exit server is.** **Overview** shows under the exit whether Mullvad owns or rents it, and whether it runs from RAM only. The company behind each server is there too, without pointing at it.
- **Connect to a server Mullvad owns** from search (**Ctrl+K**), without changing your settings.
- **See diagnostics before you copy them.** **Show diagnostics** puts the whole report on the page, and **Copy** copies exactly that.
- **Timeline by kind.** Show only connections, drops, DNS changes, the kill switch or Obscura settings. **Show more** goes further back than before.
- **A shorter Overview.** A named profile shows its route in one line and its options as short tags. Point at a tag, or choose **+2 more**, for the full wording. **Use as My settings** copies a profile's options to My settings.
- **Overview while disconnected** says what **Connect** will do, and shows your last route with its latency. The bar at the bottom shows your network and the next schedule.
- **Profiles is a list now,** with what each profile does, which one is **In use**, and **Connect** and **Edit** beside it. In the form, the entry server, exit servers and advanced options are closed groups that say what is set. Search for hosting companies to avoid instead of going through 15 switches.

Install the 1.5.0 helper when Hopscura asks. The choice of servers, the leak check and the changes to the logs need it.

### Privacy

- **Logs without personal data.** `last-run.log` was a full transcript, with your Windows name, PC name, country, network adapter and servers. It now has only the steps of the last task, their times, and codes for what went wrong. What the plugin writes to Stream Deck's log is cut down the same way.
- **The timeline no longer names your networks, programs or profiles.** It says that a program with its own profile opened, not which one. An error is kept only if its text is always the same. Installing the helper takes the names and error texts out of the timeline you have, and deletes the old log.
- **Diagnostics** are a fixed list: versions, states, which options are on, and the steps and error codes of the last task. Before, they held the messages and the log, with an attempt to remove what was personal. The exit server, the DNS provider's name and all messages are gone from them.

### Changed

- **Changing a profile's name renames it.** Before, it left the old profile and made a second one. Networks, programs, schedules and Stream Deck keys that use the profile follow, without reconnecting. To copy a profile instead, choose **Use as My settings** on **Overview** and then **Save as profile**.
- Explanations are one line, with the rest behind an **i**. Anything about leaks or losing your connection stays in plain sight.
- **Automation** shows your rules, and the forms open with **Add program** and **Add to schedule**. **Keyboard shortcuts** moved to **Settings → App**.
- The kill switch is a switch. **Update server list** and **Restore defaults** are under **More** on **Firewall**.
- **DNS** hides Obscura's own filters while you use another provider, and shows the speed results after a test or when you ask for them.
- **Benchmarks** is called **Speed**, and shows five results until you choose **Show more**. **Run benchmark** is now **Compare routes**, and the Fastest exit key's choice is **Compare 3 routes and connect**. It does the same, and keys you already have keep working. The two tables on **Route history** fold.
- **Settings → App** is in groups. **Keep a timeline** moved there, next to **Check for updates**, and the slow connection limit saves as you type.
- **Undo** puts back a favourite you removed, until you leave **Overview** or change the list again.
- Two favourites in the same city show their server's number.
- The leak check tries the IPv6 test up to three times before it says that IPv6 could not be checked. You can cancel it meanwhile.
- The timeline opens about three times as fast when it is long.
- **Hosting companies to avoid** is now called **Hosting companies to avoid for your exit**, and says that your entry server can still be at one of them. What it does has not changed.
- The app, Stream Deck and the terminal all say **entry server**. Some places said relay. The **Relay firewall** key is now called **Entry server firewall**, and keys you already have keep working.
- The terminal no longer filters on DAITA. It needs Mullvad's own app, so choosing those exits gave no extra protection through Obscura. `-Daita` now says so and changes nothing else.
- The terminal no longer filters on RAM-only servers, because all of Mullvad's are. `-RamOnly` now says so and changes nothing else.

### Fixed

- The privacy check no longer fails from exits where Mullvad's DNS test sees no lookups, as with some in the United States. It shows the rest, and says that DNS could not be checked.
- The **Privacy check** key and dial page no longer say **Not checked** after a check made within a few seconds of connecting.
- **Saving over a profile with other capitals.** Saving `work` when `Work` existed could make the next connection use **My settings** without saying so.
- Clicking anywhere outside the list of countries or hosting companies closes it, also on an empty part of the window.
- The list of countries in a profile no longer closes when you scroll it, with the wheel or the scroll bar, or when its field moves into view.
- Choosing **Edit** for a profile in search no longer drops unsaved changes to another one after you choose to stay.
- If Windows refuses a change to a kill switch that is already on, the kill switch stays on as it was. Before, `-KillSwitch on` with another choice for the local network could turn it off.
- Blocking your local network while the kill switch is holding traffic takes effect at once, not at the next connection.
- **Turn on** in the kill switch tip on **Overview**, and the welcome guide, keep your choice about printers and other devices on your network. Before, they always allowed them.
- The leak check no longer says **No leaks** when it could not check IPv6, and the Stream Deck key no longer shows **CHECKED**.
- The timeline says that your previous connection was kept after a cancel only if you had one.
- Questions such as **Find a new entry server?** are no longer asked when the answer could not be used, because a task is running or the helper is not set up.
- When strict mode keeps your exit in one country and you ask for another, the message says so. Before, it only said that no exits matched.
- **Strict mode** and **Privacy Mode** are named the same way everywhere, with what each one does. Some places described strict mode without naming it, so the two were easy to mix up.

## Hopscura 1.4.0

Choose which hosting companies to avoid, a map that zooms in, and a way back when something goes wrong halfway.

- **Avoid hosting companies.** In a profile or **My settings**, tick the companies your exit must never be at, such as DataPacket or M247. Fastest exit keys have **Avoid hosts**, and the terminal has `-ExcludeProvider` and server filters.
- **See when one company hosts both ends.** Most of Obscura's entry servers are at DataPacket, which also hosts many of Mullvad's exits. **Overview** says so when the company behind your entry server and exit is the same, and **Avoid it** leaves that company out from the next connection on. Point at a server to see who hosts it. Hopscura says when it does not know.
- **A warning before a country stops working.** Some countries only have exits at one company. If you choose such a country and avoid its company, the app says so in the profile, on **Overview** and in search.
- **A closer map.** Short routes now fill the map instead of sitting in the middle of a continent, and the coasts of Europe are drawn in more detail.
- **Starts Obscura when Windows did not.** Obscura's service can hang while Windows starts, and then stays off. Hopscura now says so, and connecting from the app, a key, a schedule or the terminal starts it. **Connect when Hopscura starts** does too. If you stopped the service yourself, it stays off until something asks to connect.
- **Clearer progress.** The app says when it is going back to your earlier connection, and shows what a task is doing when a key, a schedule or a network started it.

Install the 1.4.0 helper when Hopscura asks. Avoiding hosting companies and most of the fixes below need it.

### Security

- Setup, removing the helper and the helper itself find Windows' shared data folder and `icacls.exe` at their fixed places, not through settings another program could change.
- The terminal and the Stream Deck plugin find the Windows programs they start as administrator at their fixed places too, and never in the current folder.

### Fixed

- A connection that fails puts your earlier connection and its rules back. Before, only **Cancel** did.
- If your earlier connection cannot be put back, Hopscura says so. Before, it could say that it was kept.
- Cancelling an exit test during its last exit is no longer ignored when that exit wins.
- A Stream Deck key that switches a slow exit by itself goes back to the old exit when the new one fails.
- On Windows 10, the DNS menu in the terminal opens again, so **2 → 4 → 4** can restore Obscura's DNS.
- A change to **My settings** is saved when you hide or minimise the window straight away, and before connecting.
- With **Both hops outside my country**, an entry server in your own country is refused when you choose it, not when you connect.
- A task started by a key, a schedule or a linked network no longer shows the progress text of the last thing you did in the app.
- Reconnecting from **Settings** tries once more when a step fails, instead of leaving you disconnected, and says so if that fails too.
- A DNS change that fails halfway no longer leaves the old provider half set up. Obscura's own DNS comes back, and Hopscura says when it could not.
- If the kill switch cannot be turned off, Hopscura tries again and then says that it may still block the internet. The same goes for disconnecting. If Obscura's service has stopped, disconnecting lifts the block.
- Resuming the DNS filter no longer says that it is back on when it is not.
- Cancelling says that your previous connection was kept only if you had one.
- **Overview** shows the names of the countries in your settings, not their codes.
- Websites open straight away after disconnecting or turning the kill switch off. Windows could keep saying for a moment that a site you tried during the block does not exist.
- **Copy diagnostics** removes the names of all entry servers, not only the one in use.
- **New exit** says **My settings** instead of an internal name when you point at it.

### Thanks

Thank you to Pine ([devendra-ry](https://github.com/devendra-ry)) and [Mirokrodolio](https://github.com/Mirokrodolio) for reviewing 1.3.0 so carefully. Between them they found many of these problems. Mirokrodolio also suggested the fixes for the exit test, the Stream Deck key and the DNS menu, and came up with avoiding hosting companies.

## Hopscura 1.3.0

A new entry server at the press of a button, and an Overview with everything in reach.

- **New entry** keeps your exit and moves to the fastest other entry server your rules allow. It is under the entry server on **Overview**, in the tray menu and in search, and can have a keyboard shortcut. The VPN disconnects for a few seconds, so Hopscura asks first while the kill switch is off.
- **Buttons where they belong.** **New entry** is under the entry server. **New exit** and **Same city** are under the exit.
- **My settings.** Choose a route, an entry server and whether the hops must be in different countries on **Overview**, and they are saved at once, without making a profile. **Apply now** uses them straight away if you are connected. **More options** has the rest, and **Save as profile** keeps a copy under a name.
- **A calmer Overview.** Your connection and favourites share one card above the map, and latency and transport share one line. Server names and the port show when you point at them, and the route check appears only when something is wrong. **Mini window** is now beside **Minimize to tray**.
- **A shorter sidebar.** Eleven pages are now five places. **Profiles** also holds **Networks** and **Automation**, **Protection** holds **DNS**, **Firewall** and **Checks**, and **Activity** holds **Route history**, **Timeline** and **Benchmarks**.
- **Settings in tabs.** **App**, **Obscura** and **Backup and help**, instead of one long page.
- **One name for the first server.** It is the **entry server** everywhere in the app, and messages say where to go, such as **Protection → Firewall**.
- **Room for what matters.** The route appears once you connect, and the names of favourites fit in a small window.
- **Smoother text.** Letters are no longer snapped to whole pixels, and Windows 11's own font and icons are used where available.
- **Latency at a glance.** Overview draws up to ten minutes beside the current figure.
- **Clearer progress.** Connecting shows its steps by name, with a bar that moves smoothly.
- **Entry servers show their latency**, as Obscura last measured it, with the fastest first.
- **Daylight in the light theme.** The banner and the map now have light versions.
- **Faster to react.** The app shows a change as soon as it happens, instead of at the next second.
- **Lighter in the background.** The monitor looks less often while the connection is steady, and still notices a drop at once.
- **Smoother.** Route history updates in place, and only the bunny is redrawn while it runs.

Install the 1.3.0 helper when Hopscura asks. **New entry**, entry server latency, the lighter monitor and most of the fixes below need it.

### Security

- The background helper loads only Windows' own PowerShell modules and programs, and ignores curl settings in your user folder. Before, another program running under your account could use these to get administrator rights without a Windows prompt.
- Setup replaces the helper's folder if another account on the PC made it first, instead of keeping that account's access.
- Changing DNS provider no longer removes the old one's encryption while Windows is still using it.
- With **Spread DNS lookups**, a name that cannot be looked up goes to one other provider at most, not to all of them.

### Fixed

- An exit test that fails or is stopped puts your earlier connection back, also when the server list cannot be read.
- **Cancel** works while waiting for a connection, and goes back to how it was.
- The slow connection warning works when the first checks of a connection fail.
- A slow connection shows the typical time that the warning is about, not a single faster check.
- DNS servers on your own network are refused while the kill switch is on, because it blocks them.
- Deleting a profile also removes the program rules and schedules that use it.
- A failed check for updates is repeated after an hour instead of a day.
- The Stream Deck plugin closes if it cannot reach Stream Deck, and a timer that has run out shows zero.
- The app and the keys never read a half-written status file.
- Route history is kept in a file instead of being rewritten in the registry every 20 seconds. What you have moves over by itself.
- A key's settings say that switching when slow only works while the key is visible.

### Thanks

Thank you to Pine ([devendra-ry](https://github.com/devendra-ry)) for a careful review of 1.2.0. It found the security problems and the bugs under **Fixed**, and suggested how to solve them.

## Hopscura 1.2.0

More control over the servers and keys behind your connection.

- **Same city** moves to another server in the city you are connected to. It is on **Overview**, in the tray menu and in search, and can have a keyboard shortcut. A Stream Deck key can do it when held.
- **Entry server.** Choose the exact first server in a profile, a Stream Deck key or the terminal. The default is still the fastest one.
- **WireGuard key changes.** Have a new key once a day or every time Hopscura connects, instead of every 30 days.
- **Local networks behind your router.** Reach a second router, a guest network or an office range while connected. Off by default, because that traffic goes outside the VPN.
- **Port 53 warning.** Overview tells you when Obscura is using the port meant for DNS, which some networks slow down or inspect, and offers to reconnect.
- **Kill switch tip.** Overview suggests the kill switch while it is off, and **Firewall** explains what it covers.
- **Port** is shown on Overview, under **Transport**.
- **Spread DNS lookups.** Each website sticks to one of the DNS providers you choose, so none of them sees everything. If one is down, the next takes over.
- **Hide my IP address from DNS.** With Oblivious DNS, a relay passes on sealed lookups. The DNS provider does not see your exit's IP address, and the relay cannot read the lookup.
- **A shorter DNS list.** Each provider is listed once: Cloudflare, Control D, NextDNS, DNS.SB, AdGuard DNS and Quad9. Then choose what to block, and **Free** or **Premium** for Control D and NextDNS. DNS4EU and the Hagezi, OISD and social media filters are no longer listed, but keep working where you already use them.
- **Faster.** The DNS list and pages open sooner, and Hopscura does less while its window is in the tray.
- **Easier to find your way.** The DNS speed test marks the provider you use. **WireGuard key** and **Local networks** have their own cards in **Settings**.

### Fixed

- Connections opened before the VPN no longer stay outside it. Hopscura closes them when the VPN connects, so programs reconnect inside. Windows can only do this for IPv4 TCP. The kill switch also stops the rest, such as calls and IPv6.
- **Find a new exit** keeps the profile the connection was made with, for example by a schedule, unless you have chosen another since. A program's rule also goes back to that profile.
- Avoiding the country of your current first hop, then connecting to the same exit, no longer ends in an error with the VPN off.
- When every server that fits has been used in the last 30 minutes, the one used longest ago comes next.
- The chosen entry is orange again in every drop-down list, and the sidebar highlight is no longer cut off with large text.

Install the 1.2.0 helper when Hopscura asks. These features need it.

## Hopscura 1.1.0

Choose who answers your DNS lookups, block traffic if the VPN drops, check what sites can see, and let Hopscura connect or switch by itself.

### Getting started

- **Welcome guide** sets up the helper, a route, DNS and the kill switch, then connects and tests them. Open it again from **Settings**.
- **Search** with **Ctrl+K** for a country, profile, page or setting.
- **Mini window** keeps your exit, latency and a Connect button on top of other windows.
- **Light theme and text size.** Both follow Windows, or choose your own in **Settings**.

### Checks

- **Privacy check** tests your exit, DNS, IPv6 and kill switch, and says what to do about anything that fails.
- **Why won't a site load?** tells you whether the DNS filter, the exit or the site is the likely cause.
- **Timeline** lists connections, drops, DNS changes and blocked traffic, and what caused each one. It stays on your PC.
- **Speed test** measures download and upload on the current exit, or compares three exits and stays on the fastest.

### Kill switch

- **Blocks the internet if the VPN drops** until it reconnects, you disconnect in Hopscura or you turn it off. Turn it on under **Firewall**. Off by default.
- **Turn it off** from the Overview banner, the tray or the terminal, even when the helper is busy. Restarting Windows also removes the block.
- Printers and other devices on your network can keep working.

### Automation

- **Untrusted networks:** connect automatically on any network you have not marked as trusted.
- **Profile for a program:** switch when a game or other program opens and back when it closes. Hopscura asks first, or waits for a quiet moment if you prefer.
- **Connect when Hopscura starts,** with the profile you last used. Off by default.
- **Schedule:** connect with a profile or change DNS at set times on the days you choose.
- **Change exit regularly:** move to a new exit every 1 to 24 hours, in a quiet moment.
- **Keyboard shortcuts** for connecting, finding a new exit and pausing the DNS filter. None are set by default.

### DNS

- **DNS page** in the app shows the provider in use, whether lookups are encrypted and whether the provider is answering.
- **Built-in providers:** Control D Free (13 filters, including Hagezi and OISD), Quad9, AdGuard, Cloudflare and DNS4EU. No account needed.
- **Your own Control D or NextDNS** setup, with an optional device name for its logs. Enter the ID, or connect your account and pick from a list. The key is optional, read-only in use and encrypted for your Windows account.
- **Pause filtering** for 5 minutes when a site will not load. Lookups stay inside the VPN.
- **DNS speed test** compares providers from your current exit without changing your DNS.
- **Health check** for every provider. If yours stops answering, Hopscura tells you and never switches to unencrypted DNS by itself.
- **DNS in profiles.** A profile can set its own provider, so a linked network can change DNS too.
- **Obscura content blocking** switches are now in the app.
- Custom servers need administrator approval when you change them, so other programs cannot redirect your lookups through Hopscura.

### Obscura

- **Obscura settings** are now in the app: post-quantum tunnel, packet padding, TCP/TLS tunnel, small MTU, WireGuard key rotation and **Reconnect now**.
- **Close the official Obscura app** from Settings or the tray and stay connected.
- See when your subscription ends or renews.

### Stream Deck

- New **DNS** key shows the provider in use. Press to pause or resume the filter, or to switch provider.
- New **Latency graph** key shows the last ten minutes. Press for jitter and lost pings.
- The Fastest exit key shows **BLOCKED** when the kill switch is holding traffic.
- **The bunny runs** while Hopscura finds and makes a connection, hopping from the ground to the relay, to the exit and back. Turn it off with **Animation** in any key's settings.

### App

- **Overview banner** shows your DNS and kill switch at a glance, with **Find a new exit** beside **Disconnect**.
- **Latency in plain words:** Overview says whether it is normal for this route. Point at it for the figures.
- **The window** opens where you left it, at the same size.
- **Route map** on Overview shows your country, the relay and the exit. It is drawn on your PC, without looking up your location.
- **The bunny** runs in the banner and hops along the map while connecting. It has its own switch in **Settings**.
- **Last 7 days** in Route history: time on the VPN, average latency, drops and most used exits. It stays on your PC.
- **Exits by time of day** shows when an exit is usually slow. Ranking prefers exits that do well at the current time.
- **Tidier design:** fields line up on every page, lists are easier to scan, wide windows are centred, and questions and the tray menu match the app.
- **Backup** exports and imports profiles, favourites, rules, schedules, shortcuts and settings.
- **Copy diagnostics** collects a report for a bug, with names, IP addresses, IDs and networks removed.
- **Notifications** for a failing connection, a strict mode disconnection or a DNS problem. Off by default.
- **Remove Hopscura** turns off the kill switch, restores Obscura's DNS, clears the relay firewall and removes the background helper.

### Fixed

- The exit and DNS check could report a leak when a custom provider was working correctly. It now recognises the provider you chose.
- NextDNS profile IDs can contain any letter, not only a to f.

### Requirements

Encrypted DNS needs Windows 11. On Windows 10 you can use Obscura DNS, unencrypted custom servers or your network's DNS.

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
