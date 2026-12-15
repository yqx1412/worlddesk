<#
.SYNOPSIS
  Builds, packages and signs the WorldDesk MSIX installer.

.DESCRIPTION
  Steps:
    1. dotnet publish (self-contained x64)
    2. Generate a dev self-signed certificate (first run only)
    3. makeappx pack  -> WorldDesk_1.0.0.0_x64.msix
    4. signtool sign  -> signed with the dev cert

  Requires: Windows SDK 10.0.19041+ (makeappx.exe / signtool.exe)
  Install:  winget install Microsoft.WindowsSDK.10.0.22000

.PARAMETER Version
  Package version, default "1.0.0.0"

.PARAMETER Sign
  Skip code-signing for a quick layout test: -Sign:$false
#>
param(
    [string]$Version = "1.0.0.0",
    [bool]  $Sign    = $true
)
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$root      = Split-Path $PSScriptRoot
$installer = $PSScriptRoot
$publish   = "$installer\publish"
$layout    = "$installer\layout"
$out       = "$installer\out"
$cert      = "$installer\WorldDesk-Dev.pfx"
$certPass  = "worlddesk-dev"
$msix      = "$out\WorldDesk_${Version}_x64.msix"

# ── Find SDK tools ─────────────────────────────────────────────────────────────
function Find-SdkTool([string]$name) {
    $tool = Get-Command $name -ErrorAction SilentlyContinue
    if ($tool) { return $tool.Source }
    # Windows SDK in Program Files
    $found = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" `
        -Recurse -Filter "$name.exe" -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match "x64" } | Select-Object -First 1
    if ($found) { return $found.FullName }
    # NuGet package cache (Microsoft.Windows.SDK.BuildTools)
    $nuget = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools" `
        -Recurse -Filter "$name.exe" -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match "x64" } | Select-Object -First 1
    if ($nuget) { return $nuget.FullName }
    throw "Cannot find $name.exe -- install Windows SDK: winget install Microsoft.WindowsSDK.10.0.22000"
}

$makeappx = Find-SdkTool "makeappx"
$signtool = Find-SdkTool "signtool"
Write-Host "makeappx: $makeappx" -ForegroundColor Cyan
Write-Host "signtool: $signtool" -ForegroundColor Cyan

# ── 1. Publish ─────────────────────────────────────────────────────────────────
Write-Host "`n[1/4] Publishing app..." -ForegroundColor Green
Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish "$root\WorldDesk\WorldDesk.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# ── 2. Build package layout ─────────────────────────────────────────────────────
Write-Host "`n[2/4] Building layout..." -ForegroundColor Green
Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $layout | Out-Null

# Update manifest version
$manifest = Get-Content "$installer\Package.appxmanifest" -Raw
$manifest  = $manifest -creplace '(<Identity[^>]+Version=")[^"]+(")', "`${1}$Version`${2}"
[System.IO.File]::WriteAllText("$layout\AppxManifest.xml", $manifest, [System.Text.UTF8Encoding]::new($false))

# Copy all published binaries
Copy-Item "$publish\*" "$layout\" -Recurse

# Copy and flatten logo assets into layout root (makeappx needs them alongside manifest)
$layoutAssets = "$layout\Assets"
New-Item -ItemType Directory $layoutAssets | Out-Null
Copy-Item "$installer\Assets\*" $layoutAssets -Recurse

# ── 3. Pack ────────────────────────────────────────────────────────────────────
Write-Host "`n[3/4] Packing MSIX..." -ForegroundColor Green
New-Item -ItemType Directory $out -Force | Out-Null
Remove-Item $msix -Force -ErrorAction SilentlyContinue
& $makeappx pack /d $layout /p $msix /nv
if ($LASTEXITCODE -ne 0) { throw "makeappx failed" }
Write-Host "  -> $msix" -ForegroundColor Cyan

# ── 4. Sign ────────────────────────────────────────────────────────────────────
if ($Sign) {
    if (-not (Test-Path $cert)) {
        Write-Host "`n[4/4] Creating dev certificate..." -ForegroundColor Green
        $certSubject = "CN=WorldDesk Dev"
        $newCert = New-SelfSignedCertificate `
            -Subject $certSubject `
            -Type CodeSigningCert `
            -KeySpec Signature `
            -KeyUsage DigitalSignature `
            -FriendlyName "WorldDesk Dev" `
            -NotAfter (Get-Date).AddYears(5) `
            -CertStoreLocation "Cert:\CurrentUser\My"
        $pw = ConvertTo-SecureString $certPass -AsPlainText -Force
        Export-PfxCertificate -Cert $newCert -FilePath $cert -Password $pw | Out-Null
        # Also install to Trusted People for sideloading
        Import-PfxCertificate -FilePath $cert -Password $pw `
            -CertStoreLocation "Cert:\LocalMachine\TrustedPeople" | Out-Null
        Write-Host "  Certificate: $cert" -ForegroundColor Cyan
        Write-Host "  Installed to TrustedPeople (sideloading enabled)" -ForegroundColor Cyan
    }
    Write-Host "`n[4/4] Signing MSIX..." -ForegroundColor Green
    & $signtool sign /fd SHA256 /a /f $cert /p $certPass $msix
    if ($LASTEXITCODE -ne 0) { throw "signtool failed" }
    Write-Host "  Signed: $msix" -ForegroundColor Green
}

Write-Host "`n✓ Done: $msix" -ForegroundColor Green
Write-Host "  Install: Add-AppxPackage '$msix'" -ForegroundColor Yellow
