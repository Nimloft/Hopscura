# Hopscura for Linux

The desktop app and a terminal version for 64-bit Linux, next to the official Obscura app. It uses the same rankings, profiles and checks as on Windows. There is no Stream Deck plugin, because Elgato has no Stream Deck app for Linux.

It is new, and has only been tested on Ubuntu 26.04 with GNOME. Other distributions with the parts below should work.

## What you need

- A 64-bit Intel or AMD computer.
- [Obscura for Linux](https://obscura.net/), signed in.
- systemd, `curl`, `ip` (iproute2), `nft` (nftables), ICU (libicu) and OpenSSL. Ubuntu Desktop has them. If one is missing, the installer says so and changes nothing.
- `systemd-resolved`, only to choose another DNS provider. Ubuntu uses it already.

## Install or update

1. Download `Hopscura-1.6.0-Linux-x64.tar.gz` and the `.sha256` file beside it into one folder.
2. Check the download, unpack it and run the installer:

```sh
sha256sum -c Hopscura-1.6.0-Linux-x64.tar.gz.sha256
tar xzf Hopscura-1.6.0-Linux-x64.tar.gz
cd Hopscura-1.6.0-Linux-x64
sudo ./install.sh
```

Then open **Hopscura** from your apps, or run `hopscura-desktop`. For the terminal version, run `hopscura`. Run both as yourself, without `sudo`.

If Hopscura says that your user may not control Obscura yet, run this once:

```sh
sudo obscura add-operator $USER
```

To update, do the same with the newer download. Your settings stay, and so do your entry server rules and DNS provider. Close the app first and open it again afterwards.

The installer puts its files in `/usr/lib/hopscura`, with two commands in `/usr/local/bin`. It takes about 140 MB, because it brings its own .NET and PowerShell. You do not have to install either, and a PowerShell you already have is neither used nor changed.

## Remove it

```sh
sudo ./install.sh remove
```

Run it in the folder you unpacked. It goes back to Obscura's DNS, unblocks every entry server and removes Hopscura. Your settings stay in `~/.config/hopscura` and `~/.local/state/hopscura`. Delete those two folders if you do not want them.

## What differs from Windows

| | On Linux |
| --- | --- |
| Kill switch | Obscura has its own, always on while connected. Hopscura shows it and has no switch for it. |
| Passwords | Your desktop asks for your password when you change entry server rules or the DNS provider, also when a profile or schedule does it. Pausing the DNS filter does not need it. If you leave the window or choose **Cancel**, nothing changes. |
| Encrypted DNS | DNS over TLS instead of DNS over HTTPS. |
| Custom servers | Enter the provider's DNS over TLS name, such as `dns.quad9.net`, for encryption. |
| **My network's DNS** | Not available. Obscura blocks DNS outside the VPN. |
| Local networks | **Settings → Obscura** changes Obscura's own setting. |
| Your country | Comes from your time zone. If that has no country, such as UTC, it is guessed from your language, and **Both hops outside my country** and **Maximum privacy** do not work until you set a time zone. |
| Control D and NextDNS account keys | Saved in a file that only your user can read. They are not encrypted. |
| Keyboard shortcuts for the whole desktop | Not available. Those inside the window work. |

The tray icon needs a desktop that shows them. Ubuntu does. Plain GNOME needs the AppIndicator extension.

## How DNS works

Choosing a provider starts two services: `hopscura-dns`, which points the VPN's lookups to Hopscura while you are connected, and `hopscura-dns-relay`, which sends them on encrypted. The relay answers only on this computer, at `127.0.0.55`. It checks the provider's certificate on every connection. The encryption that Ubuntu's own DNS service offers accepted a wrong name in our tests, so Hopscura does not use it.

Obscura puts its own DNS back each time it connects. Hopscura changes it again in under a second. Until then lookups go to Mullvad's DNS inside the VPN.

If the provider or the relay stops, lookups fail until it is back. They never go out unencrypted, unless you enter custom servers without a name. Those travel inside the VPN to your exit. Going back to Obscura DNS stops both services and removes their settings.

## Terminal

`hopscura` opens a menu, and `hopscura --help` lists the most used commands. The [command-line options](terminal.md) are the same as on Windows, with these differences:

- `-Status` shows the connection.
- `-NewExit` moves to another exit, and `-ProfileName` connects with a saved profile.
- `-KillSwitch`, `-BlockLan`, `-History` and `-AutoSwitch` are not there.

```sh
hopscura -Status
hopscura -Where International -ExitCountries NL,BE -Action 1
hopscura -BothHops Abroad -CompareRoutes -SeparateCountries -StrictCountries
hopscura -DnsAction set -DnsSpec '{"provider":"quad9"}'
hopscura -DnsAction set -DnsSpec '{"provider":"obscura"}'
```

The providers are `obscura`, `cloudflare`, `quad9`, `dnssb`, `adguard`, `controld-p2` (Control D Free: ads and trackers), `nextdns-free`, `spread` and `oblivious`.

## If something goes wrong

- **Obscura's service is not running:** `sudo systemctl start obscura`
- **Sites do not load after choosing a DNS provider:** choose **Use Obscura DNS** under **Protection → DNS**, or run `hopscura -DnsAction set -DnsSpec '{"provider":"obscura"}'`.
- **You cannot connect after limiting entry servers:** run `hopscura -ClearRelayFilter`, or choose **Restore defaults** under **Protection → Firewall**.
- **To report a problem:** use **Settings → Backup and help → Show diagnostics**. It has no names, addresses, servers or countries.

## Build it

The first two commands run in Windows PowerShell, in the source folder. They put the shared code and the Linux parts together in `backup`:

```powershell
.\tools\linux.ps1
.\tools\linux-app.ps1
```

Copy the source folder with `backup/linux` and `backup/linux-app` to a Linux computer with the .NET 10 SDK, and run:

```sh
sh tools/linux-package.sh
```

That makes the `.tar.gz` and its `.sha256`. `tests/linux.ps1` checks the Linux version on Windows. `tests/linux-install.sh` installs, tries and removes the package, on a Linux computer you can throw away. `tools/linux-vm.ps1` makes a Hyper-V machine with Ubuntu to try it in.

The scripts run in `hopscura-engine`, a small program with PowerShell 7 inside (`linux/engine`). It has PowerShell's reports to Microsoft turned off.

Hopscura for Linux uses .NET, PowerShell, [Avalonia](https://avaloniaui.net/), SkiaSharp, HarfBuzz, FluentIcons and the Inter font. Their licences are in the `licenses` folder of the download.
