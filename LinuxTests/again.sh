#!/bin/bash
# Opens, closes, reopens and quits the installed app many times, with memory cleaned up far more often than normal, so that rare crashes show.
export DAILYFINDS_FOLDER=$(mktemp -d) DOTNET_GCgen0size=0x20000
gsettings set org.gnome.desktop.interface toolkit-accessibility true
metacity --sm-disable >/dev/null 2>&1 &
sleep 1
daily-finds >/tmp/again.log 2>&1 & sleep 4; xdotool key Return; sleep 4; xdotool key ctrl+q; sleep 2
sed -i 's/"Notify": *false/"Notify": true/; s/"Closing": *"\?[A-Za-z0-9]*"\?/"Closing": "KeepRunning"/' "$DAILYFINDS_FOLDER"/*.json; grep -o '"Closing": *[^,}]*' "$DAILYFINDS_FOLDER"/Choices.json
bad=0
count() { xdotool search --onlyvisible --name '^Daily Finds$' 2>/dev/null | wc -l; }
for round in $(seq 8); do
  daily-finds >>/tmp/again.log 2>&1 & app=$!
  for wait in $(seq 40); do [ "$(count)" = 1 ] && break; sleep 0.2; done; sleep 1
  for key in Down ctrl+comma Escape ctrl+s Return ctrl+4 Escape ctrl+u Escape ctrl+w; do xdotool key --clearmodifiers $key; sleep 0.6; done
  sleep 1; hidden=$(count)
  timeout 20 daily-finds >>/tmp/again.log 2>&1; sleep 1; back=$(count)
  xdotool key --clearmodifiers ctrl+q
  for wait in $(seq 30); do kill -0 $app 2>/dev/null || break; sleep 0.2; done
  kill -0 $app 2>/dev/null && { echo "error: it did not quit"; kill -9 $app; }
  wait $app; end=$?
  echo "round $round: hidden $hidden, back $back, ended $end"
  [ "$hidden$back$end" = 010 ] || bad=1
done
grep -v "^$" /tmp/again.log | sort | uniq -c | sort -rn | head -20
[ $bad = 0 ] || { echo "error: not every round went well"; exit 1; }
