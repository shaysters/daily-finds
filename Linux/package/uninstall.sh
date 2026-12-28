#!/bin/sh
# Takes Daily Finds away again. Your finds and settings stay.
to="$HOME/.local/opt/daily-finds"; data="${XDG_DATA_HOME:-$HOME/.local/share}"; id=io.github.shaysters.dailyfinds
rm -f "$HOME/.local/bin/daily-finds" "$data/applications/$id.desktop" "$data/icons/hicolor/256x256/apps/$id.png" "${XDG_CONFIG_HOME:-$HOME/.config}/autostart/$id.desktop"
rm -rf "$to"
echo "Daily Finds is gone. Your finds and settings are still in $data/daily-finds."
