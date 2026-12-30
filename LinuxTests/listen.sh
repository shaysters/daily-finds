#!/bin/bash
# Uses the installed app with real key presses, and prints what the Orca screen reader says. Orca has a silent voice here.
pictures=$1; mkdir -p "$pictures"
export DAILYFINDS_FOLDER=$(mktemp -d)
mkdir -p ~/.config/speech-dispatcher
printf 'AudioOutputMethod "libao"\nAddModule "dummy" "sd_dummy" ""\nDefaultModule dummy\n' > ~/.config/speech-dispatcher/speechd.conf
gsettings set org.gnome.desktop.interface toolkit-accessibility true
metacity --sm-disable >/dev/null 2>&1 &
sleep 1
PYTHONUNBUFFERED=1 orca --debug-file=/tmp/orca.txt --replace >/tmp/orca.log 2>&1 &
sleep 5
daily-finds >/tmp/app.log 2>&1 &
sleep 5
before=0
heard() { grep -a "SPEECH OUTPUT" <(tail -n +$((before+1)) /tmp/orca.txt) | sed "s/.*SPEECH OUTPUT: /   /; s/ {'established.*//"; before=$(wc -l < /tmp/orca.txt); }
say() { echo "== $1"; [ -n "$2" ] && xdotool key --clearmodifiers $2; sleep "${3:-1.5}"; heard; }
echo "== opened for the first time"; heard
say "Tab" Tab; say "Space" space; say "Space" space
say "Control Tab" ctrl+Tab; say "Tab to the search" Tab; xdotool type shoegaze; say "typed shoegaze" "" 2; say "Enter" Return; say "Space" space 2; say "Space" space 2
import -window root "$pictures/setup-genres.png"
say "Control Tab" ctrl+Tab; say "Control Tab" ctrl+Tab
say "Enter starts" Return 4
for wait in $(seq 14); do sleep 4; [ "$(grep -o '"Kind"' "$DAILYFINDS_FOLDER/Days.json" 2>/dev/null | wc -l)" -ge 3 ] && break; done
say "waited for the music" ""
import -window root "$pictures/today.png"
say "Down" Down; say "Up" Up; say "Tab" Tab; say "Down" Down; say "Tab" Tab; say "Shift Tab" shift+Tab; say "Control 1" ctrl+1
say "Control S" ctrl+s 2; xdotool type lovely; say "typed, Enter" Return 2.5
say "Control 2" ctrl+2 2
say "Control U" ctrl+u 2; say "Down" Down; say "Escape" Escape
say "Shift F10" shift+F10 2; say "Escape" Escape
say "Control B" ctrl+b 2; say "Escape" Escape
say "Alt P" alt+p 1.5; say "Escape" "Escape Escape"
say "Control 1" ctrl+1; say "Enter, a preview" Return 9; say "Escape" Escape
say "Control 4" ctrl+4 2; say "Enter closes" Return 2
say "Control Comma" ctrl+comma 2; say "Escape" Escape 2
say "File menu" alt+f 1.5; say "Y, syncing" y 3; import -window root "$pictures/sync-window.png"; say "Tab" Tab; say "Tab" Tab; say "Tab" Tab; say "Tab" Tab; say "Tab" Tab
say "Alt W, a number" alt+w 4; import -window root "$pictures/sync-number.png"; say "Tab" Tab; say "Escape" Escape 2
say "Alt X, Dropbox" alt+x 3; say "Tab" Tab; say "Escape" Escape 2; say "Escape" Escape 2
say "Control T" ctrl+t 9; import -window root "$pictures/where-to-start.png"; say "Escape" Escape 2
timeout 20 daily-finds; say "opened a second time" "" 2; echo "copies running: $(pgrep -fc /usr/lib/daily-finds/daily-finds)"
say "Control Q" ctrl+q 2
pgrep -f /usr/lib/daily-finds/daily-finds && echo "error: it did not quit"
# With the daily notification on, closing the window keeps the app, and opening it again brings the window back.
sed -i 's/"Notify": *false/"Notify": true/' "$DAILYFINDS_FOLDER"/*.json; grep -l '"Notify": *true' "$DAILYFINDS_FOLDER"/*.json || echo "error: no notification setting"
daily-finds >>/tmp/app.log 2>&1 &
sleep 4; say "opened with the notification on" ""
say "Control W asks" ctrl+w 2; say "Tab" Tab 1.5; say "Tab" Tab; say "Tab" Tab; say "Alt K keeps it running" alt+k 2
echo "copies running: $(pgrep -fc /usr/lib/daily-finds/daily-finds), windows: $(xdotool search --onlyvisible --name '^Daily Finds$' 2>/dev/null | wc -l)"
timeout 20 daily-finds; say "opened again" "" 3
windows=$(xdotool search --onlyvisible --name '^Daily Finds$' 2>/dev/null | wc -l); echo "windows: $windows"; [ "$windows" = 1 ] || echo "error: the window did not come back"
say "Control Q" ctrl+q 2
echo "== notes"; cat /tmp/app.log; tail -5 /tmp/orca.log; ls -la "$DAILYFINDS_FOLDER"
[ -s "$DAILYFINDS_FOLDER/Days.json" ] || { echo "error: no picks were saved"; exit 1; }
