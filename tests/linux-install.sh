#!/bin/sh
# Installs the Linux download, tries what needs no VPN, and removes it. It changes the computer it runs on, so it is for a throwaway one, such as
# GitHub's. Obscura does not have to be there. First: dotnet run --project src/Tools -- package
# With an older download as argument: installs that one first, and updates it.
set -eu
[ "${CI:-}" = true ] && [ "$(uname -s)" = Linux ] || { echo 'This installs and removes Hopscura. Run it with CI=true on a Linux computer you can throw away.' >&2; exit 1; }
root=$(CDPATH='' cd -- "$(dirname -- "$0")/.." && pwd)
version=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$root/src/Directory.Build.props")
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
fail() { echo "FAILED: $1" >&2; exit 1; }
export XDG_CONFIG_HOME="$work/config" XDG_STATE_HOME="$work/state"
mkdir -p "$HOME/.config/autostart"

if [ $# -gt 0 ]; then
    mkdir "$work/old"; tar xzf "$1" -C "$work/old"
    (cd "$work"/old/Hopscura-*-Linux-x64 && sudo ./install.sh > /dev/null)
    mkdir -p "$XDG_CONFIG_HOME/hopscura/profiles"
    echo '{"where":"Countries","countries":"SE,CH","exclude":"","relay":{"only":"","exclude":""},"privacy":true,"test":false}' > "$XDG_CONFIG_HOME/hopscura/profiles/Nordic.json"
    cp -r "$XDG_CONFIG_HOME" "$work/config-before"
fi
tar xzf "$root/Hopscura-$version-Linux-x64.tar.gz" -C "$work"
cd "$work/Hopscura-$version-Linux-x64"
sudo ./install.sh
[ -x /usr/local/bin/hopscura ] || fail 'the command is not there'
hopscura --help > "$work/help" || fail 'help does not work'
grep -q -- -ExitCountries "$work/help" || fail 'help says nothing'
[ ! -e /usr/lib/hopscura/app/errors.txt ] || fail 'the installer left its log'
for old in desktop hopscura.ps1 run.ps1 dns-relay.ps1 dns-relay.cs; do [ ! -e "/usr/lib/hopscura/$old" ] || fail "$old of an earlier version is still there"; done
if hopscura -Nonsense > /dev/null 2>&1; then fail 'an unknown option is accepted'; fi
if [ $# -gt 0 ]; then
    diff -r "$work/config-before" "$XDG_CONFIG_HOME" || fail 'the settings changed'
fi

# Again over itself, as an update does.
sudo ./install.sh > /dev/null
echo '[Desktop Entry]' > "$HOME/.config/autostart/hopscura.desktop"
sudo ./install.sh remove
for left in /usr/lib/hopscura /usr/local/bin/hopscura /usr/local/bin/hopscura-desktop /etc/systemd/system/hopscura-dns.service "$HOME/.config/autostart/hopscura.desktop"; do
    if [ -e "$left" ] || [ -L "$left" ]; then fail "$left is still there"; fi
done
echo 'Linux install checks passed'
