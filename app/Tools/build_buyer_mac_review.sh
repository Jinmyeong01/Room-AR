#!/bin/sh
set -eu
if [ "$#" -ne 1 ] || [ ! -d "$1/Contents" ]; then
    echo 'Usage: build_buyer_mac_review.sh /path/to/Room-AR-Demo.app' >&2
    exit 2
fi
src=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
plugins="$1/Contents/PlugIns"
mkdir -p "$plugins"
temporary=$(mktemp -d "$plugins/.buyer-review.XXXXXXXX")
trap 'rm -rf "$temporary"' EXIT
binary="$temporary/RoomBuyerReview.dylib"
/usr/bin/xcrun --sdk macosx clang -O2 -Wall -Wextra -Werror -arch arm64 -arch x86_64 -mmacosx-version-min=12.0 \
    -dynamiclib -fobjc-arc -fvisibility=hidden -install_name @rpath/RoomBuyerReview.dylib \
    -framework AppKit -framework WebKit -framework UniformTypeIdentifiers "$src/RoomBuyerMacReview.m" -o "$binary"
/usr/bin/codesign --force --sign - --timestamp=none "$binary"
/bin/mv -f "$binary" "$plugins/RoomBuyerReview.dylib"
# WebKit needs permission for the app's on-demand HTTP registry on this Mac.
plist="$1/Contents/Info.plist"
if [ -f "$plist" ]; then
    buddy=/usr/libexec/PlistBuddy
    ats=:NSAppTransportSecurity
    "$buddy" -c "Print $ats" "$plist" >/dev/null 2>&1 || "$buddy" -c "Add $ats dict" "$plist"
    "$buddy" -c "Set $ats:NSAllowsLocalNetworking true" "$plist" 2>/dev/null || "$buddy" -c "Add $ats:NSAllowsLocalNetworking bool true" "$plist"
    domains="$ats:NSExceptionDomains"
    "$buddy" -c "Print $domains" "$plist" >/dev/null 2>&1 || "$buddy" -c "Add $domains dict" "$plist"
    # macOS Sonoma and later support exceptions keyed by IP address.
    domain="$domains:127.0.0.1"
    "$buddy" -c "Print $domain" "$plist" >/dev/null 2>&1 || "$buddy" -c "Add $domain dict" "$plist"
    setting="$domain:NSExceptionAllowsInsecureHTTPLoads"
    "$buddy" -c "Set $setting true" "$plist" 2>/dev/null || "$buddy" -c "Add $setting bool true" "$plist"
fi
