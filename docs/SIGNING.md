# Signing Windows and Mac builds

Friends who download the game are stopped by Windows SmartScreen or macOS Gatekeeper until the build is signed with a certificate those systems trust. A self-signed certificate is not enough.

The game project uses Unity **6000.3.15f1**. Mac Build Support must be installed on that same editor version. A Mac module installed on another Unity version cannot build this project.

## What you need

### Windows

1. A code-signing certificate from a public certificate authority, or Microsoft Trusted Signing.
2. The Windows SDK, which provides `signtool.exe`.
3. Either the certificate thumbprint in the Windows certificate store, or a `.pfx` file.

Then, on the Windows machine:

```powershell
$env:WINDOWS_CERT_THUMBPRINT = "YOUR_THUMBPRINT"
.\tools\signing\sign-windows.ps1 -PlayerDir .\Builds\CatanRoguelike
```

Sign the player before zipping it. Send the zip only after `Get-AuthenticodeSignature` reports `Valid` for `CatanRoguelike.exe`.

### Mac

Mac signing and notarization must run on a Mac.

1. An Apple Developer Program membership.
2. A **Developer ID Application** certificate installed in the Mac keychain.
3. A notarytool keychain profile.

Then:

```bash
MAC_SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" \
MAC_NOTARY_PROFILE="catan-notary" \
tools/signing/sign-and-notarize-mac.sh Builds/CatanRoguelike.app
```

The script signs with the hardened runtime, submits the app to Apple, and staples the notarization ticket. After that, `spctl --assess` should accept the app.

A Mac `.app` built on Windows still has to be copied to a Mac for this step.

## What is already prepared

- Bundle identifier: `com.defaultcompany.catanroguelike`
- Mac entitlements: `tools/signing/macos-entitlements.plist`
- Windows signing script: `tools/signing/sign-windows.ps1`
- Mac signing script: `tools/signing/sign-and-notarize-mac.sh`

The certificates themselves cannot be created from this repository. They have to come from Apple and from a Windows code-signing provider.
