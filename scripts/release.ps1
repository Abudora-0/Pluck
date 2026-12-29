<#
Builds the three downloads for the version in Directory.Build.props into dist\ and prints their size and SHA-256.

Installed copies update themselves only from an installer signed with the update key (see scripts\sign-update.cs).
Attach the .sig file to the GitHub release next to the installer.

Signing: set PLUCK_SIGN_THUMBPRINT to the SHA-1 thumbprint of a code signing certificate in your certificate
store (certificates on a hardware token or in a cloud HSM show up there too) and every exe is signed and
timestamped. PLUCK_SIGN_TIMESTAMP picks another timestamp server. Without a thumbprint the files stay unsigned.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version
$dist = Join-Path $root 'dist'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Publish([string]$out, [string[]]$options) {
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet publish "$root\src\Pluck" -c Release -r win-x64 -o $out @options
    if ($LASTEXITCODE) { throw "Publishing $out failed" }
}

function Sign([string]$file) {
    $thumbprint = $env:PLUCK_SIGN_THUMBPRINT
    if (-not $thumbprint) {
        Write-Warning "Not signed, PLUCK_SIGN_THUMBPRINT is not set: $file"
        return
    }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (-not $signtool) { throw 'signtool.exe was not found. Install the signing tools from the Windows SDK.' }
    $timestamp = if ($env:PLUCK_SIGN_TIMESTAMP) { $env:PLUCK_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' }
    & $signtool.FullName sign /sha1 $thumbprint /fd SHA256 /tr $timestamp /td SHA256 /d Pluck /du https://pluck-ochre.vercel.app $file
    if ($LASTEXITCODE) { throw "Signing $file failed" }
    $status = (Get-AuthenticodeSignature $file).Status
    if ($status -ne 'Valid') { throw "The signature on $file is $status" }
}

$single = '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true'

$small = "$dist\Pluck-$version-win-x64"
Publish $small '--self-contained', 'false'
Sign "$small\Pluck.exe"

$standalone = "$dist\Pluck-$version-win-x64-standalone"
Publish $standalone (@('--self-contained', 'true') + $single)
Sign "$standalone\Pluck.exe"

# Setup is the standalone build with the pages packed inside. Publish it last, so its packed pages
# never end up in the other two.
Publish "$dist\setup-build" (@('--self-contained', 'true') + $single + '-p:EnableCompressionInSingleFile=true', '-p:Installer=true')
Sign "$dist\setup-build\Pluck.exe"
$setup = "$dist\Pluck-Setup-$version-win-x64.exe"
Copy-Item "$dist\setup-build\Pluck.exe" $setup -Force
dotnet run "$root\scripts\sign-update.cs" -- $setup
if ($LASTEXITCODE) { throw 'The installer could not be signed for updates' }

Compress-Archive -Path $small -DestinationPath "$small.zip" -Force
Compress-Archive -Path $standalone -DestinationPath "$standalone.zip" -Force

Get-Item $setup, "$standalone.zip", "$small.zip" | ForEach-Object {
    [pscustomobject]@{
        File = $_.Name
        MB = [math]::Round($_.Length / 1MB)
        SHA256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash
        Signed = if ($_.Extension -eq ".exe") { (Get-AuthenticodeSignature $_.FullName).Status } else { "-" }
    }
} | Format-Table -AutoSize

# The winget manifest for this version, ready to send to microsoft/winget-pkgs. It points at the GitHub
# release, as the site's download links do.
$manifests = "$root\packaging\winget\manifests\a\Abudora\Pluck\$version"
New-Item -ItemType Directory -Force $manifests | Out-Null
$schema = '1.28.0'
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
$common = "PackageIdentifier: Abudora.Pluck`nPackageVersion: $version"
$files = @{
    'Abudora.Pluck.yaml' = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$schema.schema.json
$common
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@
    'Abudora.Pluck.installer.yaml' = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$schema.schema.json
$common
InstallerType: exe
Scope: user
InstallModes:
- interactive
- silent
- silentWithProgress
InstallerSwitches:
  Silent: --install --silent
  SilentWithProgress: --install --silent
  Interactive: --install
  InstallLocation: --dir "<INSTALLPATH>"
UpgradeBehavior: install
ProductCode: Pluck
MinimumOSVersion: 10.0.17763.0
ReleaseDate: $(Get-Date -Format yyyy-MM-dd)
Installers:
- Architecture: x64
  InstallerUrl: https://github.com/Abudora-0/Pluck/releases/download/v$version/Pluck-Setup-$version-win-x64.exe
  InstallerSha256: $hash
ManifestType: installer
ManifestVersion: $schema
"@
    'Abudora.Pluck.locale.en-US.yaml' = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$schema.schema.json
$common
PackageLocale: en-US
Publisher: Abudora
PublisherUrl: https://github.com/Abudora-0
PackageName: Pluck
PackageUrl: https://pluck-ochre.vercel.app
License: PolyForm-Noncommercial-1.0.0
LicenseUrl: https://github.com/Abudora-0/Pluck/blob/main/LICENSE
PrivacyUrl: https://pluck-ochre.vercel.app/#privacy
ShortDescription: Search beside every Open and Save dialog.
Description: Pluck sits in the tray and shows a search panel beside Open, Save and Select Folder dialogs, so you can find a file or folder by name and pick it with Enter. Everything stays on your PC.
Tags:
- file-dialog
- file-search
- launcher
- productivity
ReleaseNotesUrl: https://github.com/Abudora-0/Pluck/releases/tag/v$version
ManifestType: defaultLocale
ManifestVersion: $schema
"@
}
foreach ($name in $files.Keys) {
    [IO.File]::WriteAllText("$manifests\$name", $files[$name].Replace("`r`n", "`n") + "`n", [Text.UTF8Encoding]::new($false))
}
Write-Host "winget manifest: $manifests"
