#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# A single device build. No simulator, credentials, network profile or signing.
set -euo pipefail
cd "$(dirname "$0")/.."
out=${1:?Choose a new empty build directory}
mkdir -p "$out"
out=$(cd "$out" && pwd -P)
if [ -n "$(ls -A "$out")" ]; then echo "Use an empty build directory" >&2; exit 2; fi
export GOTOOLCHAIN=local GOWORK=off
xcodebuild -version
xcrun --sdk iphoneos --show-sdk-version
go version
rev=$(cd mobile && python3 -c 'import prepare_ios;print(prepare_ios.REV)')
python3 mobile/build-net.py ios --out "$out/net" &
net_pid=$!
git init -q "$out/upstream"
git -C "$out/upstream" remote add origin https://github.com/moonlight-stream/moonlight-ios.git
git -C "$out/upstream" fetch --no-tags --depth 1 origin "$rev"
git -C "$out/upstream" checkout --detach -q "$rev"
git -C "$out/upstream" -c protocol.file.allow=never submodule update --init --depth 1 --recursive --jobs 3
# The pinned setup script checks the SHA-256 of the prebuilt dependencies.
python3 "$out/upstream/setup-deps.py" &
dep_pid=$!
wait "$dep_pid"
wait "$net_pid"
python3 mobile/prepare_ios.py --upstream "$out/upstream" --dest "$out/project" --net "$out/net/ios"
mv "$out/upstream/libs" "$out/project/libs"
cd "$out/project"
plutil -lint Moonlight.xcodeproj/project.pbxproj Limelight/Limelight-Info.plist
if ! xcodebuild -project Moonlight.xcodeproj -scheme Moonlight -configuration Release \
    -destination 'generic/platform=iOS' -sdk iphoneos -derivedDataPath "$out/derived" \
    ONLY_ACTIVE_ARCH=NO ARCHS=arm64 CODE_SIGN_IDENTITY="" CODE_SIGNING_ALLOWED=NO \
    CODE_SIGNING_REQUIRED=NO DEVELOPMENT_TEAM="" COMPILER_INDEX_STORE_ENABLE=NO \
    IPHONEOS_DEPLOYMENT_TARGET=16.0 DEBUG_INFORMATION_FORMAT=dwarf build > "$out/build.log" 2>&1; then
    grep -E -i 'error:|error |ld: |undefined symbol|build failed|could not|no such file' "$out/build.log" | cut -c1-420 | head -100 || true
    tail -12 "$out/build.log" | cut -c1-360
    exit 1
fi
grep -E 'MLHome.inc:|MLToolbar.inc:|BUILD SUCCEEDED' "$out/build.log" | cut -c1-260 | head -40 || true
cd "$out"
mkdir Payload
mv derived/Build/Products/Release-iphoneos/MoonLink.app Payload/
app=Payload/MoonLink.app
test -x "$app/MoonLink" && test -f "$app/moon.html"
test "$(cat "$app/MoonLink.network")" = ML_PROFILE_PENDING
test ! -e "$app/embedded.mobileprovision"
test ! -e "$app/_CodeSignature"
lipo -verify_arch arm64 "$app/MoonLink"
xcrun vtool -show-build "$app/MoonLink"
COPYFILE_DISABLE=1 zip -qry MoonLink-template.ipa Payload -x '*.DS_Store'
unzip -tq MoonLink-template.ipa
