#!/bin/sh
# linux-start.sh <folder with Hopscura and hopscura-engine>: what cannot start says why and ends, so Ubuntu reports no crash.
set -u
app=$(cd "$1" && pwd); all=$(mktemp -d); bad=0
trap 'chmod -R u+w "$all"; rm -rf "$all"' EXIT
mkdir "$all/home" "$all/locked"; chmod 500 "$all/locked"
# shellcheck disable=SC3045 # Every sh on Linux knows it.
ulimit -c 0
check() { # name, words it must say, home, display, program and options
    name=$1 words=$2 home=$3 display=$4; shift 4
    said=$(env -i PATH="$PATH" LANG=C.UTF-8 HOME="$home" DISPLAY="$display" timeout 30 "$@" 2>&1); code=$?
    case $code:$said in
        1:*"$words"*) echo "ok    $name" ;;
        *) echo "WRONG $name: exit $code"; echo "$said" | head -5; bad=1 ;;
    esac
}
check 'the app without a desktop' 'needs a desktop' "$all/home" '' "$app/Hopscura"
check 'the app at sign-in without a desktop' 'needs a desktop' "$all/home" :987 "$app/Hopscura" --tray
[ "$(id -u)" = 0 ] || {
    check 'the app without its folder' 'could not start' "$all/locked" '' "$app/Hopscura"
    check 'the terminal without its folder' 'cannot use its files' "$all/locked" '' "$app/hopscura-engine" -Status
    check 'a job without its folder' 'cannot use its files' "$all/locked" '' "$app/hopscura-engine" --job
}
[ $bad = 0 ] && echo 'Linux start checks passed'
exit $bad
