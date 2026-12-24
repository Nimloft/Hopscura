#!/bin/sh
# Installs Hopscura for Linux from the folder this file is in. Run: sudo ./install.sh   To remove it: sudo ./install.sh remove
set -eu
[ "$(id -u)" -eq 0 ] || { echo 'Run this with sudo.' >&2; exit 1; }
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
to=/usr/lib/hopscura
units=/etc/systemd/system
unit=$units/hopscura-entry-rules.service

if [ "${1:-}" = remove ]; then
    for tool in dns-rules entry-rules; do [ ! -x "$to/$tool" ] || "$to/$tool" clear || true; done
    systemctl disable -q --now hopscura-entry-rules.service 2>/dev/null || true
    rm -f "$unit" "$units/hopscura-dns.service" "$units/hopscura-dns-relay.service" "$to/dns-rules" "$to/dns-relay.ps1" "$to/dns-relay.cs" /usr/local/bin/hopscura /usr/local/bin/hopscura-desktop "$to/hopscura.ps1" "$to/run.ps1" "$to/entry-rules"
    rm -f /usr/share/applications/hopscura.desktop /usr/share/icons/hicolor/256x256/apps/hopscura.png /usr/share/polkit-1/actions/com.nimloft.hopscura.policy
    rm -rf "$to/desktop"
    rmdir "$to" /etc/hopscura 2>/dev/null || true
    rm -rf /run/hopscura /var/cache/private/hopscura-dns /var/cache/hopscura-dns
    systemctl daemon-reload
    # Starting at sign-in, for whoever runs this. As that user, because the folder is theirs. For others the file does nothing:
    # its TryExec names a program that is gone.
    if [ -n "${SUDO_USER:-}" ] && [ "$SUDO_USER" != root ]; then
        home=$(getent passwd "$SUDO_USER" | cut -d: -f6) || home=
        [ -z "$home" ] || runuser -u "$SUDO_USER" -- rm -f "$home/.config/autostart/hopscura.desktop" || true
    fi
    echo 'Hopscura is removed. Your settings are still in ~/.config/hopscura and ~/.local/state/hopscura.'
    exit 0
fi

missing=''
for tool in curl ip nft awk; do command -v "$tool" >/dev/null 2>&1 || missing="$missing $tool"; done
[ -z "$missing" ] || { echo "Install these first:$missing (ip is in iproute2, nft in nftables)" >&2; exit 1; }
command -v obscura >/dev/null 2>&1 || echo 'Obscura is not installed yet. Ranking works without it, connecting does not.'

[ -f "$here/desktop/hopscura-engine" ] || { echo 'The desktop folder is missing. Unpack the whole download again.' >&2; exit 1; }

install -d -m 755 "$to"
# Try the new one before it replaces anything.
rm -rf "$to/desktop.new"
cp -r "$here/desktop" "$to/desktop.new"
chown -R root:root "$to/desktop.new"
chmod -R u=rwX,go=rX "$to/desktop.new"
chmod 755 "$to/desktop.new/hopscura-desktop" "$to/desktop.new/hopscura-engine"
# Only its answer counts. A warning beside it, such as one about the language, is no reason to stop.
if ! said=$("$to/desktop.new/hopscura-engine" -NoProfile -NonInteractive -Command "ConvertTo-Json 'ready'" 2>"$to/desktop.new/errors.txt") || [ "$said" != '"ready"' ]; then
    { printf '%s\n' "$said"; cat "$to/desktop.new/errors.txt"; } | head -n 5 >&2
    rm -rf "$to/desktop.new"; rmdir "$to" 2>/dev/null || true
    echo 'Hopscura does not start on this computer, so nothing was changed. It needs a 64-bit Intel or AMD Linux with ICU (libicu) and OpenSSL.' >&2
    exit 1
fi
rm -f "$to/desktop.new/errors.txt"
rm -rf "$to/desktop"
mv "$to/desktop.new" "$to/desktop"
rm -f "$to/dns-relay.cs"
install -m 644 "$here/hopscura.ps1" "$to/hopscura.ps1"
install -m 644 "$here/run.ps1" "$to/run.ps1"
install -m 755 "$here/entry-rules" "$to/entry-rules"
install -m 755 "$here/dns-rules" "$to/dns-rules"
install -m 644 "$here/dns-relay.ps1" "$to/dns-relay.ps1"
install -m 644 "$here/hopscura-entry-rules.service" "$here/hopscura-dns.service" "$here/hopscura-dns-relay.service" "$units/"
printf '#!/bin/sh\n[ "$1" != --help ] || set -- -Help\nexec /usr/lib/hopscura/desktop/hopscura-engine -NoProfile -File /usr/lib/hopscura/hopscura.ps1 "$@"\n' > /usr/local/bin/hopscura
chmod 755 /usr/local/bin/hopscura
ln -sf "$to/desktop/hopscura-desktop" /usr/local/bin/hopscura-desktop
install -D -m 644 "$here/hopscura.desktop" /usr/share/applications/hopscura.desktop
install -D -m 644 "$to/desktop/hopscura.png" /usr/share/icons/hicolor/256x256/apps/hopscura.png
install -D -m 644 "$here/com.nimloft.hopscura.policy" /usr/share/polkit-1/actions/com.nimloft.hopscura.policy
# Desktops look icons up in a list that they only read again when it changes.
if command -v gtk-update-icon-cache >/dev/null 2>&1; then gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true; else touch /usr/share/icons/hicolor; fi
systemctl daemon-reload
systemctl enable -q hopscura-entry-rules.service
# After an update: start the DNS service again with the new files.
if [ -s /etc/hopscura/dns.conf ]; then systemctl try-restart hopscura-dns-relay.service hopscura-dns.service; fi
command -v resolvectl >/dev/null 2>&1 || echo 'Choosing a DNS provider needs systemd-resolved, which this computer does not have.'
echo 'Installed. Start it with: hopscura'
echo 'The app is in your list of apps, or start it with: hopscura-desktop'
