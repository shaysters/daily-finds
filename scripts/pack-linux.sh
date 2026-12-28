#!/bin/bash
# Makes the Linux downloads for one kind of processor: pack-linux.sh x64|arm64 OUT. It puts nothing online.
set -e
cd "$(dirname "$0")/.."
kind=$1; out=$(mkdir -p "$2" && cd "$2" && pwd); debian=$([ "$kind" = arm64 ] && echo arm64 || echo amd64)
version=$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Linux/DailyFinds.Linux.csproj); id=io.github.shaysters.dailyfinds
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
dotnet publish Linux -c Release -r "linux-$kind" --self-contained -p:DebugType=none -o "$work/app" | tail -2
cp LICENSE "$work/app/"
chmod 755 "$work/app/daily-finds"

folder="$work/daily-finds-$version"; mkdir "$folder"
cp -r "$work/app" "$folder/app"
cp Linux/package/{install.sh,uninstall.sh,desktop.txt,icon.png} "$folder/"; cp Linux/package/launch.sh "$folder/daily-finds"
chmod 755 "$folder"/{install.sh,uninstall.sh,daily-finds}
tar -C "$work" --owner=0 --group=0 -czf "$out/DailyFinds-Linux-$kind-$version.tar.gz" "daily-finds-$version"

deb="$work/deb"; mkdir -p "$deb"/{DEBIAN,usr/bin,usr/lib,usr/share/applications,usr/share/icons/hicolor/256x256/apps,usr/share/doc/daily-finds}
cp -r "$work/app" "$deb/usr/lib/daily-finds"
install -m 755 Linux/package/launch.sh "$deb/usr/bin/daily-finds"
sed 's|@PROGRAM@|daily-finds|' Linux/package/desktop.txt > "$deb/usr/share/applications/$id.desktop"
cp Linux/package/icon.png "$deb/usr/share/icons/hicolor/256x256/apps/$id.png"
cp LICENSE "$deb/usr/share/doc/daily-finds/copyright"
cat > "$deb/DEBIAN/control" <<C
Package: daily-finds
Version: $version
Architecture: $debian
Maintainer: shaysters <261081942+shaysters@users.noreply.github.com>
Installed-Size: $(du -sk "$deb/usr" | cut -f1)
Depends: libc6 (>= 2.35), libstdc++6, ca-certificates, libssl3t64 | libssl3, libgtk-3-0t64 | libgtk-3-0, libnotify4, libgstreamer1.0-0, gstreamer1.0-plugins-base, gstreamer1.0-plugins-good, xdg-utils
Recommends: libicu74 | libicu76 | libicu77 | libicu78 | libicu72 | libicu70, gstreamer1.0-libav
Section: sound
Priority: optional
Homepage: https://github.com/shaysters/daily-finds
Description: A song, an artist and an album to discover each day
 Made for screen readers and the keyboard.
C
chmod -R go-w "$deb"
dpkg-deb --root-owner-group --build "$deb" "$out/DailyFinds-Linux-$kind-$version.deb" | tail -1
ls -la "$out"
