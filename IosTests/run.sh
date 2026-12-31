#!/bin/bash
# Tests what is in out/ on one pretend device, for example: IosTests/run.sh "iPhone 17"
cd "$(dirname "$0")/.." || exit 1
name=${1//[^A-Za-z0-9]/}
failed=0
id=$(xcrun simctl create "$name" "$1" "$(xcrun simctl list runtimes | grep -o 'com.apple.CoreSimulator.SimRuntime.iOS-26-5' | head -1)") || exit 1
xcrun simctl bootstatus "$id" -b | tail -1
xcrun simctl install "$id" out/app/*.app && xcrun simctl install "$id" out/tests/*.app || exit 1

echo "== The pages from inside, $1"
xcrun simctl launch --console-pty "$id" io.github.shaysters.dailyfinds.tests | tee "inside-$name.txt"
grep -q "All iPhone tests passed." "inside-$name.txt" || failed=1

echo "== The app from outside, $1"
rm -rf /tmp/dailyfinds-*
for n in "" 2 3 4; do SIMCTL_CHILD_SEED=/tmp/dailyfinds-seed$n xcrun simctl launch --console-pty "$id" io.github.shaysters.dailyfinds.tests; done
ls /tmp/dailyfinds-seed*
command -v xcodegen > /dev/null || brew install xcodegen > /dev/null
(cd IosTests/Outside && xcodegen)
# If the app hangs, this writes down what it is busy with.
(for _ in $(seq 1200); do
  sleep 1
  grep -q "AUDIT SLOW\|Timed out while" "outside-$name.txt" 2>/dev/null || continue
  pid=$(pgrep -f "DailyFinds.Ios.app/" | head -1)
  mkdir -p "pictures/$name"
  ps -o pid,%cpu,time,command -p "$pid" > "pictures/$name/busy.txt"
  sample "$pid" 4 -mayDie >> "pictures/$name/busy.txt" 2>&1
  break
done) &
watch=$!
set -o pipefail
xcodebuild test -project IosTests/Outside/Outside.xcodeproj -scheme Outside -destination "id=$id" -resultBundlePath "outside-$name.xcresult" 2>&1 | tee "outside-$name.txt" | grep -E "AUDIT|FOUND|error:|Test Case|Executed|Not there|\*\*|, label:" | cut -c1-400 || failed=1

kill $watch 2>/dev/null
mkdir -p "pictures/$name"
xcrun xcresulttool export attachments --path "outside-$name.xcresult" --output-path "pictures/$name" || true
xcrun simctl spawn "$id" log show --last 20m --predicate 'process == "DailyFinds.Ios" AND messageType >= error' --style compact 2>/dev/null | tail -40 || true
# Why something crashed, if it did. The first line of a report is about the report.
for report in ~/Library/Logs/DiagnosticReports/*.ips; do
  [ -f "$report" ] || continue
  echo "CRASH $(basename "$report")"
  tail -n +2 "$report" | python3 -c '
import json, sys
r = json.load(sys.stdin)
print(json.dumps({k: r.get(k) for k in ("exception", "termination", "asi", "lastExceptionBacktrace")})[:1500])
images = r.get("usedImages", [])
for t in r.get("threads", []):
    if t.get("triggered"):
        for f in t["frames"][:25]: print("   ", images[f["imageIndex"]].get("name"), f.get("symbol"))
' || true
  mv "$report" "pictures/$name/"
done
xcrun simctl shutdown "$id"
exit $failed
