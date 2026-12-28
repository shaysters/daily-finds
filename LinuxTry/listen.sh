#!/bin/bash
# Runs the window with Orca, presses keys, and prints what Orca says.
export GTK_MODULES=gail:atk-bridge NO_AT_BRIDGE=0 XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/tmp/run}
mkdir -p "$XDG_RUNTIME_DIR"; chmod 700 "$XDG_RUNTIME_DIR"
gsettings set org.gnome.desktop.interface toolkit-accessibility true || true
gsettings set org.gnome.desktop.a11y.applications screen-reader-enabled true || true
metacity --sm-disable >/dev/null 2>&1 &
sleep 2
orca --version
orca --debug-file=/tmp/orca.txt --replace >/tmp/orca.log 2>&1 &
sleep 7
"$1" >/tmp/app.log 2>&1 &
sleep 5
say() { echo "== $1"; before=$(wc -l < /tmp/orca.txt); [ -n "$2" ] && xdotool key --clearmodifiers $2; sleep 2; tail -n +$((before+1)) /tmp/orca.txt | grep -a "SPEECH OUTPUT" | sed 's/.*SPEECH OUTPUT: //'; }
echo "== start"; grep -a "SPEECH OUTPUT" /tmp/orca.txt | sed 's/.*SPEECH OUTPUT: //'
say "down" Down; say "down" Down
say "tab to details" Tab; say "down in details" Down
say "tab to button" Tab; say "press" space
say "next page" ctrl+Page_Down
say "tab" Tab; say "down in tick list" Down; say "space" space
say "tab to boxes" Tab; say "down in boxes" Down; say "into box" Right; say "space" space
say "tab to choice" Tab; say "down in choice" Down
say "menu" alt+p; say "escape" Escape
import -window root /tmp/pictures/try.png 2>/dev/null || true
echo "== logs"; tail -20 /tmp/orca.log /tmp/app.log; wc -l /tmp/orca.txt; grep -a -c . /tmp/orca.txt
