#!/bin/sh
# Installs Daily Finds for you only. It needs no administrator password. Run it again with a newer version to update.
set -e
from=$(dirname "$(readlink -f "$0")")
to="$HOME/.local/opt/daily-finds"; data="${XDG_DATA_HOME:-$HOME/.local/share}"; id=io.github.shaysters.dailyfinds
if pgrep -u "$(id -u)" -f "$to/app/daily-finds" >/dev/null 2>&1; then echo "Daily Finds is still running, maybe without a window. Open it, press Control Q to quit it, and run this again."; exit 1; fi
libraries=$({ /sbin/ldconfig -p || ldconfig -p; } 2>/dev/null || true)
need() { case "$libraries" in ""|*"$1"*) ;; *) echo "Your system does not have $2 yet, which Daily Finds needs $3. Install it with your package manager."; esac; }
need libgtk-3.so.0 "GTK 3" "to open"
need libnotify.so.4 "libnotify" "for the daily notification"
need libgstreamer-1.0.so.0 "GStreamer" "for previews"
mkdir -p "$to" "$HOME/.local/bin" "$data/applications" "$data/icons/hicolor/256x256/apps"
rm -rf "$to/app.new"; cp -r "$from/app" "$to/app.new"; rm -rf "$to/app"; mv "$to/app.new" "$to/app"
cp "$from/daily-finds" "$from/uninstall.sh" "$to/"
ln -sf "$to/daily-finds" "$HOME/.local/bin/daily-finds"
sed "s|@PROGRAM@|\"$to/daily-finds\"|" "$from/desktop.txt" > "$data/applications/$id.desktop"
cp "$from/icon.png" "$data/icons/hicolor/256x256/apps/$id.png"
update-desktop-database "$data/applications" >/dev/null 2>&1 || true
gtk-update-icon-cache -q -t "$data/icons/hicolor" >/dev/null 2>&1 || true
echo "Daily Finds is installed. Open it from your applications menu."
