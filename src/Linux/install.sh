#!/bin/sh
# Installs or updates Hopscura. Run: sudo ./install.sh   To remove it: sudo ./install.sh remove
set -eu
[ "$(id -u)" -eq 0 ] || { echo 'Run this with sudo.' >&2; exit 1; }
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
to=/usr/lib/hopscura
units=/etc/systemd/system

if [ "${1:-}" = remove ]; then
    for tool in dns-rules entry-rules; do [ ! -x "$to/$tool" ] || "$to/$tool" clear || true; done
    systemctl disable -q --now hopscura-entry-rules.service 2>/dev/null || true
    rm -f "$units/hopscura-entry-rules.service" "$units/hopscura-dns.service" "$units/hopscura-dns-relay.service" /usr/local/bin/hopscura /usr/local/bin/hopscura-desktop
    rm -f /usr/share/applications/hopscura.desktop /usr/share/icons/hicolor/256x256/apps/hopscura.png /usr/share/polkit-1/actions/com.nimloft.hopscura.policy
    rm -rf "$to"
    rmdir /etc/hopscura 2>/dev/null || true
    rm -rf /run/hopscura /var/cache/private/hopscura-dns /var/cache/hopscura-dns
    systemctl daemon-reload
    if [ -n "${SUDO_USER:-}" ] && [ "$SUDO_USER" != root ]; then
        home=$(getent passwd "$SUDO_USER" | cut -d: -f6) || home=
        [ -z "$home" ] || runuser -u "$SUDO_USER" -- rm -f "$home/.config/autostart/hopscura.desktop" || true
    fi
    echo 'Hopscura is removed. Its settings are still in ~/.config/hopscura and ~/.local/state/hopscura.'
    exit 0
fi

missing=''
for tool in ip nft awk; do command -v "$tool" >/dev/null 2>&1 || missing="$missing $tool"; done
[ -z "$missing" ] || { echo "Install these first:$missing (ip is in iproute2, nft in nftables)" >&2; exit 1; }
command -v obscura >/dev/null 2>&1 || echo 'Obscura is not installed yet. Ranking works without it, connecting does not.'
[ -f "$here/app/hopscura-engine" ] || { echo 'The app folder is missing. Unpack the whole download again.' >&2; exit 1; }

install -d -m 755 "$to"
# Try the new one before it replaces anything.
rm -rf "$to/app.new"
cp -r "$here/app" "$to/app.new"
chown -R root:root "$to/app.new"
chmod -R u=rwX,go=rX "$to/app.new"
chmod 755 "$to/app.new/Hopscura" "$to/app.new/hopscura-engine"
if ! "$to/app.new/hopscura-engine" -Help >/dev/null 2>"$to/app.new/errors.txt"; then
    head -n 5 "$to/app.new/errors.txt" >&2
    rm -rf "$to/app.new"; rmdir "$to" 2>/dev/null || true
    echo 'Hopscura does not start on this computer, so nothing was changed. It needs a 64-bit Intel or AMD Linux with ICU (libicu) and OpenSSL.' >&2
    exit 1
fi
rm -f "$to/app.new/errors.txt"
rm -rf "$to/app"
mv "$to/app.new" "$to/app"
# What versions before 1.6.0 had here.
rm -rf "$to/desktop"
rm -f "$to/hopscura.ps1" "$to/run.ps1" "$to/dns-relay.ps1" "$to/dns-relay.cs"
install -m 755 "$here/entry-rules" "$here/dns-rules" "$to/"
install -m 644 "$here/hopscura-entry-rules.service" "$here/hopscura-dns.service" "$here/hopscura-dns-relay.service" "$units/"
ln -sfn "$to/app/hopscura-engine" /usr/local/bin/hopscura
ln -sf "$to/app/Hopscura" /usr/local/bin/hopscura-desktop
install -D -m 644 "$here/hopscura.desktop" /usr/share/applications/hopscura.desktop
install -D -m 644 "$here/hopscura.png" /usr/share/icons/hicolor/256x256/apps/hopscura.png
install -D -m 644 "$here/com.nimloft.hopscura.policy" /usr/share/polkit-1/actions/com.nimloft.hopscura.policy
if command -v gtk-update-icon-cache >/dev/null 2>&1; then gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true; else touch /usr/share/icons/hicolor; fi
systemctl daemon-reload
systemctl enable -q hopscura-entry-rules.service
if [ -s /etc/hopscura/dns.conf ]; then systemctl try-restart hopscura-dns-relay.service hopscura-dns.service; fi
command -v resolvectl >/dev/null 2>&1 || echo 'Choosing a DNS provider needs systemd-resolved, which this computer does not have.'
echo 'Installed. The app is "Hopscura" in your list of apps, or start it with: hopscura-desktop'
echo 'The terminal version is: hopscura'
