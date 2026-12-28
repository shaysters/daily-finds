#!/bin/sh
# Installs Daily Finds for you only. It needs no administrator password. Run it again with a newer version to update.
set -e
from=$(dirname "$(readlink -f "$0")")
to="$HOME/.local/opt/daily-finds"; data="${XDG_DATA_HOME:-$HOME/.local/share}"; id=io.github.shaysters.dailyfinds
if pgrep -u "$(id -u)" -f "$to/app/daily-finds" >/dev/null 2>&1; then echo "Daily Finds is running. Quit it with Control Q, and run this again."; exit 1; fi
mkdir -p "$to" "$HOME/.local/bin" "$data/applications" "$data/icons/hicolor/256x256/apps"
rm -rf "$to/app.new"; cp -r "$from/app" "$to/app.new"; rm -rf "$to/app"; mv "$to/app.new" "$to/app"
cp "$from/daily-finds" "$from/uninstall.sh" "$to/"
ln -sf "$to/daily-finds" "$HOME/.local/bin/daily-finds"
sed "s|@PROGRAM@|\"$to/daily-finds\"|" "$from/desktop.txt" > "$data/applications/$id.desktop"
cp "$from/icon.png" "$data/icons/hicolor/256x256/apps/$id.png"
update-desktop-database "$data/applications" >/dev/null 2>&1 || true
gtk-update-icon-cache -q -t "$data/icons/hicolor" >/dev/null 2>&1 || true
echo "Daily Finds is installed. Open it from your applications menu."
