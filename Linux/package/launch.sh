#!/bin/sh
# Starts Daily Finds.
here=$(dirname "$(readlink -f "$0")")
DAILYFINDS_LAUNCHER=$(readlink -f "$0"); export DAILYFINDS_LAUNCHER
# Without the ICU library, names of days are in English, but everything else works.
if ! { /sbin/ldconfig -p 2>/dev/null || ldconfig -p 2>/dev/null; } | grep -q libicuuc && ! ls /usr/lib*/libicuuc.so* /usr/lib/*/libicuuc.so* >/dev/null 2>&1; then
  export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
fi
if [ -x "$here/app/daily-finds" ]; then exec "$here/app/daily-finds" "$@"; fi
exec /usr/lib/daily-finds/daily-finds "$@"
