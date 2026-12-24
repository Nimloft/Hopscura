#!/bin/sh
# Builds the Linux app and packs the download. Run it on Linux with the .NET 10 SDK, after tools/linux.ps1 and tools/linux-app.ps1.
# Makes Hopscura-<version>-Linux-x64.tar.gz and its .sha256 in the source folder.
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
engine=$root/backup/linux
app=$root/backup/linux-app
for need in "$engine/install.sh" "$app/Hopscura.csproj"; do [ -f "$need" ] || { echo "Missing $need. Run tools/linux.ps1 and tools/linux-app.ps1 first." >&2; exit 1; }; done

version=$(sed -n 's/.*"Version"[^"]*"\([0-9]*\.[0-9]*\.[0-9]*\).*/\1/p' "$root/com.nimloft.obscura.sdPlugin/manifest.json" | head -n 1)
built=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' "$app/Hopscura.csproj")
[ -n "$version" ] && [ "$version" = "$built" ] || { echo "The app is $built, but the plugin is $version." >&2; exit 1; }

name=Hopscura-$version-Linux-x64
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
to=$work/$name
mkdir -p "$to/licenses"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
mkdir "$work/app"
cp "$app"/*.* "$work/app/"
dotnet publish "$work/app" -c Release -r linux-x64 --self-contained -v q -p:WarningLevel=0 -p:DebugType=none -o "$to/desktop"

for f in "$engine"/*; do [ -d "$f" ] || cp "$f" "$to/"; done
cp "$root/LICENSE" "$root/CHANGELOG.md" "$to/"
cp "$root/docs/linux.md" "$to/README.md"
sed -i 's|(terminal\.md)|(https://github.com/Nimloft/Hopscura/blob/main/docs/terminal.md)|' "$to/README.md"

# What the app is built from: our list, and the notices that come with the packages.
cp "$root/linux/licenses.txt" "$to/licenses/README.txt"
packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}
for id in skiasharp.nativeassets.linux harfbuzzsharp.nativeassets.linux microsoft.netcore.app.runtime.linux-x64; do
    used=$(grep -o "\"$id/[0-9][^\"]*\"" -i "$work/app/obj/project.assets.json" | head -n 1 | tr -d '"' | cut -d/ -f2)
    from=$packages/$id/$used
    # The runtime is not in the list of packages, so take the version the app says it runs on.
    [ -n "$used" ] || from=$packages/$id/$(sed -n '/includedFrameworks/,/\]/s/.*"version": "\(.*\)".*/\1/p' "$to/desktop/hopscura-desktop.runtimeconfig.json" | head -n 1)
    found=0
    for f in "$from"/*; do case $(basename "$f" | tr '[:upper:]' '[:lower:]') in license.txt|third-party-notices.txt) cp "$f" "$to/licenses/$id-$(basename "$f" | tr '[:upper:]' '[:lower:]')"; found=$((found+1));; esac; done
    [ "$found" = 2 ] || { echo "The licence files of $id were not found in $from." >&2; exit 1; }
done

chmod -R u=rwX,go=rX "$to"
find "$to" -type f -exec chmod 644 {} +
chmod 755 "$to/install.sh" "$to/entry-rules" "$to/dns-rules" "$to/desktop/hopscura-desktop"
cd "$work"
# No user name or build times in the file.
tar --sort=name --owner=0 --group=0 --numeric-owner --mtime="$(date -u +%Y-%m-%d)" -cf - "$name" | gzip -9n > "$root/$name.tar.gz"
cd "$root"
sha256sum "$name.tar.gz" | tee "$name.tar.gz.sha256"
