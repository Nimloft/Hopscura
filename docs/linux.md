# Hopscura for Linux

The desktop app and a terminal version for 64-bit Linux, next to the official Obscura app. It uses the same rankings, profiles and checks as on Windows. There is no Stream Deck plugin, because Elgato has no Stream Deck app for Linux.

It is new, and has only been tested on Ubuntu 26.04 with GNOME. Other distributions with the parts below should work.

## What you need

- A 64-bit Intel or AMD computer.
- [Obscura for Linux](https://obscura.net/), signed in.
- systemd, `ip` (iproute2), `nft` (nftables), ICU (libicu) and OpenSSL. Ubuntu Desktop has them. If one is missing, the installer says so and changes nothing.
- `systemd-resolved`, only to choose another DNS provider. Ubuntu uses it already.

## Install or update

1. Download `Hopscura-1.8.1-Linux-x64.tar.gz` and the `.sha256` file beside it into one folder.
2. Check the download, unpack it and run the installer:

```sh
sha256sum -c Hopscura-1.8.1-Linux-x64.tar.gz.sha256
tar xzf Hopscura-1.8.1-Linux-x64.tar.gz
cd Hopscura-1.8.1-Linux-x64
sudo ./install.sh
```

Then open **Hopscura** from your apps, or run `hopscura-desktop`. For the terminal version, run `hopscura`. Run both as yourself, without `sudo`.

If Hopscura says that your user may not control Obscura yet, run this once:

```sh
sudo obscura add-operator $USER
```

To update, do the same with the newer download. Your settings stay, and so do your entry server rules and DNS provider. Close the app first and open it again afterwards.

The installer puts its files in `/usr/lib/hopscura`, with two commands in `/usr/local/bin`. It takes about 180 MB, because it brings its own .NET. You do not have to install anything else.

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
| Local networks | **Protection → Kill switch** changes Obscura's own setting. |
| Your country | Comes from your time zone. If that has no country, such as UTC, it is guessed from your language, and **Both hops outside my country** and **Private profile** do not work until you set a time zone. |
| Control D and NextDNS account keys | Kept in your desktop's keyring, which is encrypted. A key saved by an earlier version moves there the next time it is used. Without a keyring, or if it refuses, the key stays in a file that only your user can read, unencrypted. **Protection → DNS** says which. |
| Wi-Fi sign-in pages | Hopscura asks NetworkManager. Without it, or with its connectivity check turned off, it only offers **Sign in** when Obscura cannot connect on a network you just joined. |
| A new version | Unpack the download, close Hopscura and run `sudo ./install.sh` in the new folder. |
| Keyboard shortcuts for the whole desktop | Set them in your desktop's own keyboard settings, with a [terminal command](#terminal) such as `hopscura -Pause 15`. Those inside the window work. |

The tray icon needs a desktop that shows them. Ubuntu does. Plain GNOME needs the AppIndicator extension.

## How DNS works

Choosing a provider starts two services: `hopscura-dns`, which points the VPN's lookups to Hopscura while you are connected, and `hopscura-dns-relay`, which sends them on encrypted. The relay answers only on this computer, at `127.0.0.55`. It checks the provider's certificate on every connection. The encryption that Ubuntu's own DNS service offers accepted a wrong name in our tests, so Hopscura does not use it.

Obscura puts its own DNS back each time it connects. Hopscura changes it again in under a second. Until then lookups go to Mullvad's DNS inside the VPN.

If the provider or the relay stops, lookups fail until it is back. They never go out unencrypted, unless you enter custom servers without a name. Those travel inside the VPN to your exit. Going back to Obscura DNS stops both services and removes their settings.

## Terminal

`hopscura` opens a menu, and `hopscura --help` lists the most used commands. The [command-line options](terminal.md) are the same as on Windows, with these differences:

- The command is `hopscura`.
- `-KillSwitch` and `-BlockLan` do nothing, because the kill switch is Obscura's own. `-History` is empty, because the Stream Deck plugin fills it.

```sh
hopscura -Status
hopscura -Where International -ExitCountries NL,BE -Action 1
hopscura -City Amsterdam
hopscura -Pause 15
hopscura -Resume
hopscura -BothHops Abroad -CompareRoutes -SeparateCountries -StrictCountries
hopscura -DnsAction set -DnsSpec '{"provider":"quad9"}'
hopscura -DnsAction set -DnsSpec '{"provider":"obscura"}'
```

The providers are `obscura`, `cloudflare`, `quad9`, `dnssb`, `adguard`, `controld-p2` (Control D Free: ads and trackers), `nextdns-free`, `spread` and `oblivious`.

## If something goes wrong

- **Obscura's service is not running:** `sudo systemctl start obscura`
- **Sites do not load after choosing a DNS provider:** choose **Use Obscura DNS** under **Protection → DNS**, or run `hopscura -DnsAction set -DnsSpec '{"provider":"obscura"}'`.
- **You cannot connect after limiting entry servers:** run `hopscura -ClearRelayFilter`, or choose **More → Restore defaults** under **Protection → Kill switch → Allowed entry servers**.
- **To report a problem:** use **Settings → Backup and help → Show diagnostics**. It has no names, addresses, servers or countries.

## Build it

It is built from the same source as the Windows version, on either system, with the .NET 10 SDK:

```sh
dotnet run --project src/Tools -- package
```

That makes the `.tar.gz` and its `.sha256`, beside the downloads for Windows. The [README](../README.md#build-and-test) says more about the source and its tests. `tests/linux-install.sh` installs, tries and removes the package, on a Linux computer you can throw away.

Hopscura for Linux uses .NET, [Avalonia](https://avaloniaui.net/), SkiaSharp, HarfBuzz, FluentIcons and the fonts Barlow and Pixelify Sans. Their licences are in the `licenses` folder of the download.
