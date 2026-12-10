#!/bin/sh
# Wraps a published macOS build in an .app bundle.
#
# Without one, macOS treats the program as a faceless process: it gets a Dock icon named after whatever started it,
# an entry in Cmd-Tab, and no identity to activate, so the usage card can be hidden the moment it appears. The
# bundle's LSUIElement makes it a proper menu bar app instead.
set -eu

if [ $# -ne 3 ]; then
    echo "usage: make-bundle.sh <published-binary> <version> <output-directory>" >&2
    exit 2
fi

BINARY=$1
VERSION=$2
OUTPUT=$3
HERE=$(cd "$(dirname "$0")" && pwd)
APP="$OUTPUT/AiUsageWidget.app"

# CFBundleVersion takes digits and dots only, so "1.2.3-beta.1" has to lose its suffix. The app reads its own
# version from the build, not from here.
NUMBER=$(printf '%s' "$VERSION" | sed 's/[-+].*$//')
[ -n "$NUMBER" ] || NUMBER=0.0.0

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
sed "s/__VERSION__/$NUMBER/g" "$HERE/Info.plist" > "$APP/Contents/Info.plist"
printf 'APPL????' > "$APP/Contents/PkgInfo"
cp "$BINARY" "$APP/Contents/MacOS/AiUsageWidget"
chmod +x "$APP/Contents/MacOS/AiUsageWidget"

echo "$APP"
