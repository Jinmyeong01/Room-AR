#!/bin/sh
# Use Android SDK 35 build tools and platform android.jar with a JDK 17+.
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
: "${ANDROID_JAR:?Set ANDROID_JAR to platforms/android-35/android.jar}"
: "${ANDROID_BUILD_TOOLS:?Set ANDROID_BUILD_TOOLS to build-tools/35.0.0}"
: "${ROOM_AR_KEYSTORE:?Set ROOM_AR_KEYSTORE outside the project}"
: "${ROOM_AR_KEYSTORE_PASS:?Set ROOM_AR_KEYSTORE_PASS for alias roomar}"
out=${1:-"$root/../server/Room-AR-Camera-Demo.apk"}
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/assets" "$tmp/classes" "$tmp/dex"
cp "$root/../server/android_ar.html" "$tmp/assets/"
"$ANDROID_BUILD_TOOLS/aapt2" link -I "$ANDROID_JAR" --manifest "$root/AndroidManifest.xml" -A "$tmp/assets" -o "$tmp/base.apk"
javac -encoding UTF-8 --release 8 -classpath "$ANDROID_JAR" -d "$tmp/classes" "$root"/src/kr/roomar/camera/*.java
jar cf "$tmp/classes.jar" -C "$tmp/classes" .
"$ANDROID_BUILD_TOOLS/d8" --release --min-api 26 --lib "$ANDROID_JAR" --output "$tmp/dex" "$tmp/classes.jar"
(cd "$tmp/dex" && zip -q "$tmp/base.apk" classes.dex)
"$ANDROID_BUILD_TOOLS/zipalign" -p -f 4 "$tmp/base.apk" "$tmp/aligned.apk"
"$ANDROID_BUILD_TOOLS/apksigner" sign --ks "$ROOM_AR_KEYSTORE" --ks-key-alias roomar --ks-pass env:ROOM_AR_KEYSTORE_PASS --out "$tmp/signed.apk" "$tmp/aligned.apk"
"$ANDROID_BUILD_TOOLS/apksigner" verify --verbose "$tmp/signed.apk"
cp "$tmp/signed.apk" "$out"
