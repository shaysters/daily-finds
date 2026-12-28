#!/bin/bash
# Installs a finished Linux file on a bare system as a person would, opens it, and takes it away again.
set -e
. /etc/os-release; echo "== $PRETTY_NAME, $1"
if [ -x /usr/bin/dnf ]; then dnf install -y -q gtk3 libnotify gstreamer1 gstreamer1-plugins-base gstreamer1-plugins-good xorg-x11-server-Xvfb xdotool dbus-daemon procps-ng util-linux tar gzip >/dev/null 2>&1
else export DEBIAN_FRONTEND=noninteractive; apt-get update -qq; apt-get install -y -qq xvfb xauth xdotool dbus-x11 procps >/dev/null 2>&1; fi
if [ "$1" = deb ]; then
  apt-get install -y -qq /w/files/DailyFinds-Linux-x64-*.deb >/dev/null; app=/usr/bin/daily-finds; run=
else
  [ -x /usr/bin/dnf ] || apt-get install -y -qq libgtk-3-0t64 libnotify4 libgstreamer1.0-0 gstreamer1.0-plugins-good libssl3t64 ca-certificates >/dev/null
  useradd -m ann; cd /home/ann; tar -xzf /w/files/DailyFinds-Linux-x64-*.tar.gz; chown -R ann .; run="runuser -u ann --"
  export HOME=/home/ann; $run ./daily-finds-*/install.sh; app=/home/ann/.local/bin/daily-finds
  cat /home/ann/.local/share/applications/*.desktop | grep Exec
fi
$run $app --version
Xvfb :9 -screen 0 1280x900x24 >/dev/null 2>&1 & sleep 2; export DISPLAY=:9
$run dbus-run-session -- $app >/tmp/app.log 2>&1 & 
for wait in $(seq 40); do [ -n "$(xdotool search --onlyvisible --name 'Set up Daily Finds' 2>/dev/null)" ] && break; sleep 0.5; done
xdotool search --onlyvisible --name 'Set up Daily Finds' >/dev/null && echo "it opened"
if [ "$1" != deb ]; then $run ./daily-finds-*/uninstall.sh && { echo "error: uninstalled while running"; exit 1; } || true; fi
pkill -x daily-finds; sleep 1; cat /tmp/app.log
if [ "$1" != deb ]; then $run ./daily-finds-*/install.sh; $run ./daily-finds-*/uninstall.sh; [ ! -e $app ] && echo "it is gone again"; fi
echo "== all good"
