#!/usr/bin/env bash
# Signs, notarizes, and staples a macOS player. Must run on a Mac.
# Requires a Developer ID Application certificate. Ad-hoc signing does not
# stop Gatekeeper for friends who download the app.
#
# Required:
#   MAC_SIGN_IDENTITY   e.g. "Developer ID Application: Name (TEAMID)"
#   MAC_NOTARY_PROFILE  notarytool keychain profile name
#
# Create the profile once:
#   xcrun notarytool store-credentials "catan-notary" --apple-id "you@example.com" --team-id "TEAMID" --password "app-specific-password"
#
# Usage:
#   MAC_SIGN_IDENTITY="Developer ID Application: Name (TEAMID)" \
#   MAC_NOTARY_PROFILE="catan-notary" \
#   tools/signing/sign-and-notarize-mac.sh Builds/CatanRoguelike.app

set -euo pipefail

APP="${1:-}"
if [[ -z "$APP" || ! -d "$APP" ]]; then
  echo "Usage: $0 path/to/CatanRoguelike.app" >&2
  exit 1
fi

if [[ "$(uname -s)" != "Darwin" ]]; then
  echo "Mac signing must run on macOS." >&2
  exit 1
fi

if [[ -z "${MAC_SIGN_IDENTITY:-}" || -z "${MAC_NOTARY_PROFILE:-}" ]]; then
  echo "Set MAC_SIGN_IDENTITY and MAC_NOTARY_PROFILE." >&2
  exit 1
fi

ROOT="$(cd "$(dirname "$0")" && pwd)"
ENTITLEMENTS="$ROOT/macos-entitlements.plist"
ZIP="$(mktemp -t catan-notarize).zip"

# Sign nested binaries first, then the app bundle.
while IFS= read -r -d '' item; do
  codesign --force --options runtime --timestamp --entitlements "$ENTITLEMENTS" --sign "$MAC_SIGN_IDENTITY" "$item"
done < <(find "$APP/Contents" \( -name "*.dylib" -o -name "*.so" -o -name "*.bundle" \) -print0)

if [[ -d "$APP/Contents/MacOS" ]]; then
  while IFS= read -r -d '' item; do
    codesign --force --options runtime --timestamp --entitlements "$ENTITLEMENTS" --sign "$MAC_SIGN_IDENTITY" "$item"
  done < <(find "$APP/Contents/MacOS" -type f -print0)
fi

codesign --force --options runtime --timestamp --entitlements "$ENTITLEMENTS" --sign "$MAC_SIGN_IDENTITY" "$APP"
codesign --verify --deep --strict --verbose=2 "$APP"

ditto -c -k --keepParent "$APP" "$ZIP"
xcrun notarytool submit "$ZIP" --keychain-profile "$MAC_NOTARY_PROFILE" --wait
xcrun stapler staple "$APP"
spctl --assess --type execute --verbose=4 "$APP"
rm -f "$ZIP"

echo "Signed, notarized, and stapled $APP"
