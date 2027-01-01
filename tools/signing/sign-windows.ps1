# Signs a Windows player folder. Requires a real code-signing certificate.
# A self-signed certificate does not stop SmartScreen for friends.
#
# Examples:
#   $env:WINDOWS_CERT_THUMBPRINT = "ABC..."
#   .\tools\signing\sign-windows.ps1 -PlayerDir .\Builds\CatanRoguelike
#
#   $env:WINDOWS_CERT_PFX = "C:\certs\codesign.pfx"
#   $env:WINDOWS_CERT_PASSWORD = "..."
#   .\tools\signing\sign-windows.ps1 -PlayerDir .\Builds\CatanRoguelike

param(
    [Parameter(Mandatory = $true)]
    [string]$PlayerDir
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $PlayerDir)) {
    throw "Player folder not found: $PlayerDir"
}

$signtool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match "\\x64\\signtool.exe$" } |
    Sort-Object FullName -Descending |
    Select-Object -First 1

if (-not $signtool) {
    throw "signtool.exe was not found. Install the Windows SDK."
}

$timestamp = "http://timestamp.digicert.com"
$files = Get-ChildItem $PlayerDir -Recurse -File | Where-Object { $_.Extension -in ".exe", ".dll" }
if ($files.Count -eq 0) {
    throw "No .exe or .dll files found in $PlayerDir"
}

foreach ($file in $files) {
    if ($env:WINDOWS_CERT_THUMBPRINT) {
        & $signtool.FullName sign /sha1 $env:WINDOWS_CERT_THUMBPRINT /fd SHA256 /td SHA256 /tr $timestamp /d "Catan Roguelike" $file.FullName
    }
    elseif ($env:WINDOWS_CERT_PFX) {
        if (-not $env:WINDOWS_CERT_PASSWORD) {
            throw "WINDOWS_CERT_PASSWORD is required when WINDOWS_CERT_PFX is set."
        }
        & $signtool.FullName sign /f $env:WINDOWS_CERT_PFX /p $env:WINDOWS_CERT_PASSWORD /fd SHA256 /td SHA256 /tr $timestamp /d "Catan Roguelike" $file.FullName
    }
    else {
        throw "Set WINDOWS_CERT_THUMBPRINT or WINDOWS_CERT_PFX before signing."
    }

    if ($LASTEXITCODE -ne 0) {
        throw "Signing failed for $($file.FullName)"
    }
}

Write-Host "Signed $($files.Count) files in $PlayerDir"
