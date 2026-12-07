#!/bin/zsh
set -eu
repo="${0:A:h:h}"
editor="/Applications/Unity/Hub/Editor/6000.3.19f1/Unity.app/Contents/MacOS/Unity"
dest="${1:-$repo/app/Builds/Demo}"
mkdir -p "$dest"
dest="${dest:A}"
if [[ ! -x "$editor" ]]; then print "Unity Hub에서 6000.3.19f1을 설치해 주세요."; exit 1; fi
builddir=$(mktemp -d "${TMPDIR:-/tmp}/RoomARDemoProject.XXXXXX")
print "별도 빌드 프로젝트: $builddir"
for component in Assets Packages ProjectSettings UserSettings Tools; do
  if [[ -d "$repo/app/$component" ]]; then ditto "$repo/app/$component" "$builddir/$component"; fi
done
export ROOM_AR_PHONE_RESOURCES="$repo/server"
print "Mac 데모를 빌드하는 중입니다. 기록: $dest/build.log"
"$editor" -batchmode -quit -projectPath "$builddir" -buildTarget StandaloneOSX -executeMethod MacDemoBuild.Build --demo-output "$dest/Room-AR-Demo.app" -logFile "$dest/build.log"
[[ -x "$dest/Room-AR-Demo.app/Contents/MacOS/Room AR Prototype" || -d "$dest/Room-AR-Demo.app/Contents/MacOS" ]] || { print "빌드 로그를 확인해 주세요."; exit 1; }
bundle="$dest/Room-AR-Demo.app"
simulation="$bundle/Contents/PlugIns/XRSimulationSubsystem.bundle"
# Some AR Foundation builds ship a Mac simulation binary whose embedded signature fails strict validation.
if [[ -e "$simulation" ]] && ! /usr/bin/codesign --verify --all-architectures --deep --strict "$bundle" 2>/dev/null; then
  /usr/bin/codesign --force --sign - --timestamp=none "$simulation"
  /usr/bin/codesign --force --sign - --timestamp=none --preserve-metadata=identifier,entitlements "$bundle"
fi
/usr/bin/codesign --verify --all-architectures --deep --strict "$bundle"
print "완성된 Mac 앱: $bundle"
if [[ -f "$builddir/UserSettings/floorplan-ai.json" ]]; then
  mkdir -p "$dest/Play"
  extra=()
  if [[ "${ROOM_AR_TEST_PHONE:-0}" == 1 ]]; then extra+=(--phone-ar-check); fi
  "$editor" -projectPath "$builddir" -executeMethod LightweightMeshPlayCheck.Run --mesh-check-output "$dest/Play" --mesh-check-quit "${extra[@]}" -logFile "$dest/Play.log"
  print "Unity Play 결과: $dest/Play/result.json"
fi
print "완료. 임시 빌드 폴더는 필요할 때 정리할 수 있습니다: $builddir"

