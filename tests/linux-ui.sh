#!/bin/sh
# Presses every button, box, list, search result and tray item in the Linux app, on hidden screens and with folders of its own.
# First: node tests/linux-ui.js <folder> <folder from tools/linux-app.ps1>. Then: sh tests/linux-ui.sh <folder>
set -eu
cd "$1"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet build Hopscura.csproj -c Release -v q
app="$PWD/bin/Release/net10.0/hopscura-desktop.dll"
out=$(mktemp -d); trap 'rm -rf "$out"' EXIT
n=70
for scene in connected disconnected blocked setup busy tips hosts; do
    n=$((n+1)); d="$out/$scene"; mkdir -p "$d/test" "$d/config" "$d/state"
    (
        Xvfb ":$n" -screen 0 1200x900x24 >/dev/null 2>&1 & screen=$!
        sleep 1
        env -u DBUS_SESSION_BUS_ADDRESS DISPLAY=":$n" XDG_CONFIG_HOME="$d/config" XDG_STATE_HOME="$d/state" HOPSCURA_TEST="$d/test" timeout 300 dotnet "$app" "$scene" >"$d/out.txt" 2>&1 || echo "$scene" >>"$out/failed"
        kill "$screen"
    ) &
done
wait
cat "$out"/*/test/result.txt | grep -E '^(BUG|DEAD)' && exit 1
if [ -e "$out/failed" ]; then for s in $(cat "$out/failed"); do echo "$s:"; head -5 "$out/$s/out.txt"; done; exit 1; fi
echo "Linux UI checks passed: $(cat "$out"/*/test/result.txt | awk '/^PRESSED/ {s+=$2} END {print s}') presses"
