#!/bin/sh
# Signs a Mac app without an Apple account: every library in it first, then the app itself.
set -e
find "$1/Contents" -type f \( -name "*.dylib" -o -name "*.so" \) -print0 | xargs -0 codesign --force --sign - --timestamp=none
codesign --force --sign - --timestamp=none "$1"
codesign --verify --deep --strict --verbose=2 "$1"
