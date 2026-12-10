[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [switch]$SkipTests,
    [switch]$NoPause
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Artifacts = Join-Path $Root 'artifacts'
$Publish = Join-Path $Artifacts 'publish'
$Tools = Join-Path $Root 'tools'
$AppVersion = '1.0.0'
$WixPackageProject = Join-Path $Root 'installer\package\CDRipper.Package.wixproj'
$WixBundleProject = Join-Path $Root 'installer\bundle\CDRipper.Bundle.wixproj'
$WixAcceptanceDirectory = Join-Path $Tools 'wix'
$WixAcceptanceMarker = Join-Path $WixAcceptanceDirectory 'wix7-eula-accepted.txt'

function Fail([string]$Message) {
    Write-Host "`nERROR: $Message" -ForegroundColor Red
    throw $Message
}
function Step([string]$Message) { Write-Host "`n==> $Message" -ForegroundColor Cyan }

function Test-FlacEncoder([string]$Path, [switch]$Quiet) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        $startInfo = New-Object System.Diagnostics.ProcessStartInfo
        $startInfo.FileName = $Path
        $startInfo.Arguments = '--version'
        $startInfo.UseShellExecute = $false
        $startInfo.CreateNoWindow = $true
        $startInfo.RedirectStandardOutput = $true
        $startInfo.RedirectStandardError = $true
        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $startInfo
        if (-not $process.Start()) { return $false }
        $stdout = $process.StandardOutput.ReadToEnd()
        $stderr = $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        $exitCode = $process.ExitCode
        $process.Dispose()
        $versionText = ($stdout + "`n" + $stderr).Trim()
        if ($exitCode -eq 0 -and $versionText -match '(?i)flac') {
            if (-not $Quiet) { Write-Host $versionText -ForegroundColor Green }
            return $true
        }
        if (-not $Quiet) { Write-Warning "flac.exe exited with code $exitCode. $versionText" }
    } catch {
        if (-not $Quiet) { Write-Warning "flac.exe could not start: $($_.Exception.Message)" }
    }
    return $false
}

Step 'Checking this PC'
if ($env:OS -ne 'Windows_NT') { Fail 'Build.cmd must be run on a Windows 10/11 x64 PC.' }
if (-not [Environment]::Is64BitOperatingSystem) { Fail 'A 64-bit Windows installation is required.' }

$dotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Fail ".NET 10 SDK (x64) is missing. Download it from https://dotnet.microsoft.com/download/dotnet/10.0 then rerun Build.cmd. Install the SDK, not only the Desktop Runtime."
}
$sdks = & dotnet --list-sdks
$hasNet10 = @($sdks | Where-Object { $_ -match '^10\.' }).Count -gt 0
if (-not $hasNet10) {
    Fail ".NET 10 SDK (x64) is required. Download it from https://dotnet.microsoft.com/download/dotnet/10.0 and rerun Build.cmd. Installed SDKs: $($sdks -join ', ')"
}
Write-Host "Found .NET SDK: $((& dotnet --version) | Out-String)" -ForegroundColor Green

if (-not (Test-Path $WixAcceptanceMarker)) {
    Step 'Confirming the WiX Toolset OSMF EULA'
    Write-Host 'WiX Toolset 7 is restored automatically from NuGet; it is not installed separately.'
    Write-Host 'Before the first build, WiX requires acceptance of its Open Source Maintenance Fee (OSMF) EULA.' -ForegroundColor Yellow
    Write-Host 'Read the terms and sponsorship requirements here:'
    Write-Host '  https://docs.firegiant.com/wix/osmf/' -ForegroundColor Cyan
    Write-Host 'Organizations with more than US$10,000 in annual revenue must satisfy the OSMF sponsorship requirement.' -ForegroundColor Yellow
    Write-Host ''
    $answer = Read-Host 'Type YES to confirm that you accept the WiX Toolset 7 OSMF EULA'
    if ($answer.Trim() -ine 'YES') {
        Fail 'WiX EULA acceptance was not confirmed. Nothing was built. Review the terms, then rerun Build.cmd when ready.'
    }

    Write-Host 'Downloading the WiX MSBuild SDK from NuGet and recording the official per-user acceptance...'
    & dotnet msbuild $WixPackageProject -nologo -t:AcceptEula -p:EulaId=wix7
    if ($LASTEXITCODE -ne 0) {
        Fail 'WiX could not record the EULA acceptance. Check Internet access to nuget.org, read the error above, and rerun Build.cmd.'
    }
    New-Item -ItemType Directory -Force -Path $WixAcceptanceDirectory | Out-Null
    Set-Content -Encoding ascii -Path $WixAcceptanceMarker -Value @(
        'WiX Toolset 7 OSMF EULA accepted through the official MSBuild AcceptEula target.'
        "Accepted for this extracted source tree at: $([DateTimeOffset]::Now.ToString('O'))"
        'Terms: https://docs.firegiant.com/wix/osmf/'
    )
    Write-Host 'WiX EULA acceptance recorded. This prompt will not appear again for this extracted source tree.' -ForegroundColor Green
} else {
    Write-Host 'WiX Toolset 7 OSMF EULA was already accepted for this source tree.' -ForegroundColor Green
}

Step 'Preparing the official FLAC encoder'
$flacDir = Join-Path $Tools 'flac'
$flacExe = Join-Path $flacDir 'flac.exe'
$flacVersion = '1.5.0'
$flacArchiveSha256 = '53f1500f0d6e7c61379d7fee50d4a9f7f504c650009506d9ba015530d76c0dde'
$flacPreparedMarker = Join-Path $flacDir "flac-$flacVersion-x64-complete.txt"
$prepareFlac = -not (Test-Path $flacExe) -or -not (Test-Path $flacPreparedMarker)
if (-not $prepareFlac -and -not (Test-FlacEncoder -Path $flacExe -Quiet)) {
    Write-Warning 'The existing FLAC files are incomplete or cannot run. They will be replaced automatically.'
    $prepareFlac = $true
}
if ($prepareFlac) {
    if (Test-Path $flacDir) { Remove-Item $flacDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $flacDir | Out-Null
    $downloadUrl = "https://github.com/xiph/flac/releases/download/$flacVersion/flac-$flacVersion-win.zip"
    $zip = Join-Path $env:TEMP ("flac-$flacVersion-win-" + [Guid]::NewGuid().ToString('N') + '.zip')
    $extract = Join-Path $env:TEMP ('flac-extract-' + [Guid]::NewGuid().ToString('N'))
    Write-Host 'Downloading FLAC 1.5.0 from the official xiph/flac GitHub release...'
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $downloadUrl -OutFile $zip -Headers @{ 'User-Agent'='CD-Ripper-Local-Build/1.1' }
        $actual = (Get-FileHash -Algorithm SHA256 $zip).Hash.ToLowerInvariant()
        if ($actual -ne $flacArchiveSha256) {
            throw "FLAC archive checksum mismatch. Expected $flacArchiveSha256 but received $actual."
        }
        Write-Host "Verified FLAC archive SHA-256: $actual" -ForegroundColor Green
        Expand-Archive -LiteralPath $zip -DestinationPath $extract -Force
        $candidates = @(Get-ChildItem -Path $extract -Recurse -File -Filter flac.exe)
        $found = $candidates | Where-Object {
            $_.FullName -match '(?i)(^|[\\/])(win64|x64|x86_64|amd64)([\\/]|$)' -and
            $_.FullName -notmatch '(?i)(^|[\\/])(arm|arm64|aarch64)([\\/]|$)'
        } | Select-Object -First 1
        if (-not $found) { throw 'A Windows x64 flac.exe was not present in the downloaded archive.' }

        # FLAC 1.5.0's Windows command-line tools use DLLs shipped beside the EXE.
        # Copy the complete x64 directory, not only flac.exe, so Windows can load it.
        Copy-Item -Path (Join-Path $found.Directory.FullName '*') -Destination $flacDir -Recurse -Force
        if (-not (Test-Path $flacExe)) { throw 'The selected x64 FLAC directory was copied, but tools\flac\flac.exe is missing.' }
        $license = Get-ChildItem -Path $extract -Recurse -File | Where-Object { $_.Name -match '^(COPYING|LICENSE)' } | Select-Object -First 1
        if ($license) { Copy-Item $license.FullName (Join-Path $flacDir 'FLAC-LICENSE.txt') -Force }
    } catch {
        Fail "Could not prepare the official FLAC encoder. Check Internet access to github.com and rerun Build.cmd. Details: $($_.Exception.Message)"
    } finally {
        Remove-Item $extract -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $zip -Force -ErrorAction SilentlyContinue
    }
}
if (-not (Test-FlacEncoder -Path $flacExe)) {
    Remove-Item $flacPreparedMarker -Force -ErrorAction SilentlyContinue
    Fail 'The complete official FLAC x64 tool set could not run on this PC. Delete the tools\flac folder, check that antivirus did not quarantine a DLL, and rerun Build.cmd.'
}
Set-Content -Encoding ascii -Path $flacPreparedMarker -Value @(
    "FLAC $flacVersion Windows x64 tool set prepared with all adjacent runtime DLLs."
    "Archive SHA-256: $flacArchiveSha256"
)

Step 'Running source checks'
& (Join-Path $Root 'scripts\StaticChecks.ps1')

Step 'Restoring packages'
& dotnet restore (Join-Path $Root 'CDRipper.slnx')
if ($LASTEXITCODE -ne 0) { Fail 'Package restore failed. Check Internet/NuGet access and rerun Build.cmd.' }

if (-not $SkipTests) {
    Step 'Running automated tests'
    & dotnet run --project (Join-Path $Root 'tests\CDRipper.Tests\CDRipper.Tests.csproj') -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { Fail 'Self-tests failed; no installer was produced.' }
}

Step 'Publishing a self-contained Windows application'
if (Test-Path $Publish) { Remove-Item $Publish -Recurse -Force }
New-Item -ItemType Directory -Force -Path $Publish | Out-Null
& dotnet publish (Join-Path $Root 'src\CDRipper.App\CDRipper.App.csproj') -c $Configuration -r win-x64 --self-contained true -o $Publish
if ($LASTEXITCODE -ne 0) { Fail 'Application publish failed.' }
$publishTools = Join-Path $Publish 'tools'
New-Item -ItemType Directory -Force -Path $publishTools | Out-Null
# Preserve flac.exe and every DLL that the official x64 build ships beside it.
Copy-Item -Path (Join-Path $flacDir '*') -Destination $publishTools -Recurse -Force
Copy-Item (Join-Path $Root 'THIRD-PARTY-NOTICES.md') (Join-Path $Publish 'THIRD-PARTY-NOTICES.md') -Force
Copy-Item (Join-Path $Root 'LICENSE') (Join-Path $Publish 'LICENSE.txt') -Force

Step 'Building the WiX MSI package'
New-Item -ItemType Directory -Force -Path $Artifacts | Out-Null
Remove-Item (Join-Path $Root 'installer\package\bin') -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $Root 'installer\package\obj') -Recurse -Force -ErrorAction SilentlyContinue
& dotnet build $WixPackageProject -c $Configuration -p:SourceDir="$Publish" -p:AppVersion=$AppVersion
if ($LASTEXITCODE -ne 0) { Fail 'WiX could not create the MSI package.' }
$msi = Get-ChildItem (Join-Path $Root 'installer\package\bin') -Recurse -Filter 'CD-Ripper-*-x64.msi' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $msi) { Fail 'WiX reported a successful package build, but no MSI was found.' }

Step 'Building the self-contained WiX installer EXE'
Remove-Item (Join-Path $Root 'installer\bundle\bin') -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $Root 'installer\bundle\obj') -Recurse -Force -ErrorAction SilentlyContinue
& dotnet build $WixBundleProject -c $Configuration "-p:MsiPath=$($msi.FullName)" -p:AppVersion=$AppVersion
if ($LASTEXITCODE -ne 0) { Fail 'WiX could not create the installer EXE.' }
$builtInstaller = Get-ChildItem (Join-Path $Root 'installer\bundle\bin') -Recurse -Filter "CD-Ripper-Setup-$AppVersion.exe" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $builtInstaller) { Fail 'WiX reported a successful bundle build, but no installer EXE was found.' }

$installerPath = Join-Path $Artifacts $builtInstaller.Name
Copy-Item $builtInstaller.FullName $installerPath -Force
$msiCopy = Join-Path $Artifacts $msi.Name
Copy-Item $msi.FullName $msiCopy -Force
$hash = (Get-FileHash -Algorithm SHA256 $installerPath).Hash
Set-Content -Encoding ascii -Path ($installerPath + '.sha256') -Value "$hash  $($builtInstaller.Name)"
Write-Host "`nSUCCESS" -ForegroundColor Green
Write-Host "Installer: $installerPath"
Write-Host "MSI copy:  $msiCopy"
Write-Host "SHA-256:  $hash"
