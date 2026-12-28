#!/bin/sh
# Signs a Mac app without an Apple account: every library in it that has no good signature first, then the app itself.
set -e
find "$1/Contents" -type f \( -name "*.dylib" -o -name "*.so" \) | while read -r library; do
  codesign --verify --strict "$library" 2>/dev/null && continue
  codesign --remove-signature "$library" || true
  codesign --force --sign - --timestamp=none "$library"
done
codesign --force --sign - --timestamp=none "$1"
codesign --verify --deep --strict --verbose=2 "$1"
