#!/bin/sh
# Takes Daily Finds away again. Your finds and settings stay.
to="$HOME/.local/opt/daily-finds"; data="${XDG_DATA_HOME:-$HOME/.local/share}"; id=io.github.shaysters.dailyfinds
if pgrep -u "$(id -u)" -f "$to/app/daily-finds" >/dev/null 2>&1; then echo "Daily Finds is still running, maybe without a window. Open it, press Control Q to quit it, and run this again."; exit 1; fi
rm -f "$HOME/.local/bin/daily-finds" "$data/applications/$id.desktop" "$data/icons/hicolor/256x256/apps/$id.png" "${XDG_CONFIG_HOME:-$HOME/.config}/autostart/$id.desktop"
rm -rf "$to"
echo "Daily Finds is gone. Your finds and settings are still in $data/daily-finds."
