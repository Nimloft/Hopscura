#!/bin/sh
# Installs the package tools/linux-package.sh made, tries what needs no VPN, and removes it. It changes the computer it runs on, so it
# is for a throwaway one, such as GitHub's. Obscura does not have to be there.
set -eu
[ "${CI:-}" = true ] && [ "$(uname -s)" = Linux ] || { echo 'This installs and removes Hopscura. Run it with CI=true on a Linux computer you can throw away.' >&2; exit 1; }
root=$(CDPATH='' cd -- "$(dirname -- "$0")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
fail() { echo "FAILED: $1" >&2; exit 1; }
export XDG_CONFIG_HOME="$work/config" XDG_STATE_HOME="$work/state"

tar xzf "$root"/Hopscura-*-Linux-x64.tar.gz -C "$work"
cd "$work"/Hopscura-*-Linux-x64
sudo ./install.sh
[ -x /usr/local/bin/hopscura ] || fail 'the command is not there'
hopscura --help > "$work/help" || fail 'help does not work'
[ -s "$work/help" ] || fail 'help says nothing'
[ ! -e /usr/lib/hopscura/desktop/errors.txt ] || fail 'the installer left its log'
/usr/lib/hopscura/desktop/hopscura-engine -NoProfile -File "$root/tests/linux-functions.ps1" "$work" || fail 'the functions'

# Again over itself, as an update does.
sudo ./install.sh > /dev/null
mkdir -p "$HOME/.config/autostart"
echo '[Desktop Entry]' > "$HOME/.config/autostart/hopscura.desktop"
sudo ./install.sh remove
for left in /usr/lib/hopscura /usr/local/bin/hopscura /usr/local/bin/hopscura-desktop /etc/systemd/system/hopscura-dns.service "$HOME/.config/autostart/hopscura.desktop"; do
    if [ -e "$left" ] || [ -L "$left" ]; then fail "$left is still there"; fi
done
echo 'Linux install checks passed'
