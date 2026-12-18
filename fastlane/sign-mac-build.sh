#!/bin/sh
set -eu

app="${MAC_BUILD_PATH}/${PROJECT_NAME}.app"
identity="Apple Distribution: ${APPLE_TEAM_NAME} (${APPLE_TEAM_ID})"
mv "${MAC_BUILD_PATH}/StandaloneOSX.app" "$app"
python3 "$(dirname "$0")/prepare-mac-build.py" "$app"
chmod -R a+xr "$app"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
security cms -D -i "$app/Contents/embedded.provisionprofile" -o "$work/profile.plist"
python3 - "$app" "$work" "$(dirname "$0")/${PROJECT_NAME}.entitlements" <<'PY'
import os, plistlib, sys
from pathlib import Path

app, work, template = map(Path, sys.argv[1:])
profile = plistlib.loads((work / 'profile.plist').read_bytes())['Entitlements']
bundle = plistlib.loads((app / 'Contents/Info.plist').read_bytes())['CFBundleIdentifier']
identifier = profile['com.apple.application-identifier']
team = profile['com.apple.developer.team-identifier']
if bundle != os.environ['MAC_BUNDLE_ID'] or identifier.partition('.')[2] != bundle or team != os.environ['APPLE_TEAM_ID']:
    sys.exit('Mac provisioning profile does not match the built application or team.')
entitlements = plistlib.loads(template.read_bytes())
entitlements['com.apple.application-identifier'] = identifier
entitlements['com.apple.developer.team-identifier'] = team
(work / 'app.plist').write_bytes(plistlib.dumps(entitlements))
PY

codesign --deep --force --verbose --sign "$identity" "$app/Contents/PlugIns/StandaloneFileBrowser.bundle"
codesign --deep --force --verbose --sign "$identity" --entitlements "$work/app.plist" "$app"
codesign --verify --deep --strict "$app"
productbuild --component "$app" /Applications --sign "3rd Party Mac Developer Installer: ${APPLE_TEAM_NAME} (${APPLE_TEAM_ID})" "${MAC_BUILD_PATH}/${PROJECT_NAME}.pkg"
