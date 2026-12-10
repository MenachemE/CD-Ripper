<#
.SYNOPSIS
  Builds CD Ripper end to end: FLAC download, tests, app publish, optional code signing, portable ZIP and MSI.

.DESCRIPTION
  Only the .NET 10 SDK has to be installed. Everything else (Windows App SDK, WiX) comes from NuGet,
  and the official FLAC encoder is downloaded and checked against its published SHA-256.

  Output (in .\artifacts):
    app\                      the ready-to-run app folder
    CD-Ripper-portable.zip    zip of that folder (no install needed)
    CD-Ripper-Setup.msi       Windows installer (unless -SkipInstaller)

  Code signing (optional; removes the SmartScreen "unknown publisher" warning):
    -SignThumbprint <SHA1>          a code-signing certificate in your Windows certificate store, or
    -TrustedSigningMetadata <json>  Azure Trusted Signing (also needs -TrustedSigningDlib <path to Azure.CodeSigning.Dlib.dll>)
  The same values can come from the environment variables CDRIPPER_SIGN_THUMBPRINT,
  CDRIPPER_TRUSTED_SIGNING_METADATA and CDRIPPER_TRUSTED_SIGNING_DLIB (handy for CI secrets).

.EXAMPLE
  .\Build.ps1
  .\Build.ps1 -SkipInstaller
  .\Build.ps1 -AcceptWixEula -SignThumbprint 0123456789ABCDEF0123456789ABCDEF01234567
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')] [string] $Configuration = 'Release',
    [switch] $SkipTests,
    [switch] $SkipInstaller,
    [switch] $AcceptWixEula,
    [string] $SignThumbprint = $env:CDRIPPER_SIGN_THUMBPRINT,
    [string] $TrustedSigningMetadata = $env:CDRIPPER_TRUSTED_SIGNING_METADATA,
    [string] $TrustedSigningDlib = $env:CDRIPPER_TRUSTED_SIGNING_DLIB,
    [string] $TimestampUrl = 'http://timestamp.acs.microsoft.com'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Set-Location -LiteralPath $PSScriptRoot

$Root = $PSScriptRoot
$Artifacts = Join-Path $Root 'artifacts'
$AppOut = Join-Path $Artifacts 'app'
$FlacDir = Join-Path $Root 'tools\flac'
$Downloads = Join-Path $Root 'tools\downloads'

# Official FLAC 1.5.0 Windows build and its SHA-256 from the release notes.
$FlacVersion = '1.5.0'
$FlacSha256 = '53f1500f0d6e7c61379d7fee50d4a9f7f504c650009506d9ba015530d76c0dde'
$FlacUrls = @(
    "https://downloads.xiph.org/releases/flac/flac-$FlacVersion-win.zip",
    "https://github.com/xiph/flac/releases/download/$FlacVersion/flac-$FlacVersion-win.zip"
)

function Step([string] $Text) { Write-Host ''; Write-Host "==> $Text" -ForegroundColor Cyan }
function Fail([string] $Text) { Write-Host ''; Write-Host "BUILD FAILED: $Text" -ForegroundColor Red; exit 1 }
function Run([string] $What, [scriptblock] $Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { Fail "$What (exit code $LASTEXITCODE). Scroll up for the first error." }
}

# ---------------------------------------------------------------------------
# Code signing helpers
$SigningEnabled = [bool]($SignThumbprint -or $TrustedSigningMetadata)

function Find-SignTool {
    $onPath = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path $kits) {
        $found = Get-ChildItem -Path $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.DirectoryName -match '\\x64$' } | Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    return $null
}

function Sign-Files([string[]] $Files) {
    if (-not $SigningEnabled -or $Files.Count -eq 0) { return }
    $signtool = Find-SignTool
    if (-not $signtool) { Fail 'Code signing was requested but signtool.exe was not found. Install the Windows SDK (Signing Tools for Desktop Apps).' }
    $common = @('sign', '/fd', 'SHA256', '/tr', $TimestampUrl, '/td', 'SHA256')
    if ($TrustedSigningMetadata) {
        if (-not (Test-Path $TrustedSigningDlib)) { Fail 'Azure Trusted Signing needs -TrustedSigningDlib pointing to Azure.CodeSigning.Dlib.dll.' }
        $signArgs = $common + @('/dlib', $TrustedSigningDlib, '/dmdf', $TrustedSigningMetadata) + $Files
    } else {
        $signArgs = $common + @('/sha1', $SignThumbprint) + $Files
    }
    & $signtool @signArgs
    if ($LASTEXITCODE -ne 0) { Fail "Code signing failed (exit code $LASTEXITCODE)." }
    Write-Host "Signed $($Files.Count) file(s)."
}

# ---------------------------------------------------------------------------
Step 'Checking prerequisites'
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { Fail 'CD Ripper must be built on Windows 10 or 11.' }
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Fail ".NET SDK not found. Install the .NET 10 SDK (x64) from https://dotnet.microsoft.com/download/dotnet/10.0 then run Build.cmd again."
}
$sdks = & dotnet --list-sdks
if (-not ($sdks | Where-Object { $_ -match '^10\.' })) {
    Fail ".NET 10 SDK not found (found: $($sdks -join ', ')). Install it from https://dotnet.microsoft.com/download/dotnet/10.0"
}
Write-Host "Using .NET SDK $((& dotnet --version))"
if ($SigningEnabled) { Write-Host 'Code signing: enabled' } else { Write-Host 'Code signing: off (optional; see Build.ps1 -?)' }

# ---------------------------------------------------------------------------
Step "Preparing the official FLAC $FlacVersion encoder"
if (Test-Path (Join-Path $FlacDir 'flac.exe')) {
    Write-Host 'Already present in tools\flac.'
} else {
    New-Item -ItemType Directory -Force -Path $Downloads | Out-Null
    $zip = Join-Path $Downloads "flac-$FlacVersion-win.zip"
    $ok = $false
    foreach ($url in $FlacUrls) {
        try {
            if (-not (Test-Path $zip)) { Write-Host "Downloading $url"; Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing }
            $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
            if ($hash -eq $FlacSha256) { $ok = $true; break }
            Write-Warning "Checksum mismatch for $url (got $hash). Trying the next mirror."
            Remove-Item -LiteralPath $zip -Force
        } catch {
            Write-Warning "Download failed from ${url}: $($_.Exception.Message)"
            if (Test-Path $zip) { Remove-Item -LiteralPath $zip -Force }
        }
    }
    if (-not $ok) { Fail 'Could not download a verified copy of FLAC. Check your internet connection, or place flac.exe and its DLLs in tools\flac yourself.' }
    Write-Host "SHA-256 verified: $FlacSha256"

    $extract = Join-Path $Downloads "flac-$FlacVersion"
    if (Test-Path $extract) { Remove-Item -Recurse -Force $extract }
    Expand-Archive -LiteralPath $zip -DestinationPath $extract
    $exe = Get-ChildItem -Path $extract -Recurse -Filter flac.exe | Where-Object { $_.DirectoryName -match '64' } | Select-Object -First 1
    if (-not $exe) { $exe = Get-ChildItem -Path $extract -Recurse -Filter flac.exe | Select-Object -First 1 }
    if (-not $exe) { Fail 'flac.exe was not found inside the FLAC download.' }
    New-Item -ItemType Directory -Force -Path $FlacDir | Out-Null
    # Keep every DLL shipped beside flac.exe.
    Get-ChildItem -LiteralPath $exe.DirectoryName -File | Copy-Item -Destination $FlacDir -Force
    Write-Host "Installed FLAC from $($exe.DirectoryName) into tools\flac"
}

# ---------------------------------------------------------------------------
Step 'Restoring packages'
Run 'Restore of CDRipper.Core' { dotnet restore src\CDRipper.Core\CDRipper.Core.csproj }
Run 'Restore of the tests' { dotnet restore tests\CDRipper.Tests\CDRipper.Tests.csproj }
Run 'Restore of the app' { dotnet restore src\CDRipper.App\CDRipper.App.csproj -r win-x64 }

if (-not $SkipTests) {
    Step 'Running self-tests'
    Run 'Self-tests' { dotnet run --project tests\CDRipper.Tests\CDRipper.Tests.csproj -c $Configuration --no-restore }
}

# ---------------------------------------------------------------------------
Step 'Publishing the app'
if (Test-Path $AppOut) { Remove-Item -Recurse -Force $AppOut }
Run 'Publishing CDRipper.App' {
    dotnet publish src\CDRipper.App\CDRipper.App.csproj -c $Configuration -r win-x64 --self-contained true -p:Platform=x64 -o $AppOut
}
if (-not (Test-Path (Join-Path $AppOut 'CDRipper.exe'))) { Fail 'Publish finished but CDRipper.exe is missing.' }
if (-not (Test-Path (Join-Path $AppOut 'tools\flac.exe'))) { Fail 'The FLAC encoder was not copied into the app (tools\flac.exe missing).' }

if ($SigningEnabled) {
    Step 'Signing the app'
    Sign-Files @((Join-Path $AppOut 'CDRipper.exe'), (Join-Path $AppOut 'CDRipper.dll'), (Join-Path $AppOut 'CDRipper.Core.dll') | Where-Object { Test-Path $_ })
}

Step 'Creating the portable ZIP'
$portable = Join-Path $Artifacts 'CD-Ripper-portable.zip'
if (Test-Path $portable) { Remove-Item -Force $portable }
Compress-Archive -Path (Join-Path $AppOut '*') -DestinationPath $portable
Write-Host "Created $portable"

# ---------------------------------------------------------------------------
if (-not $SkipInstaller) {
    Step 'Building the MSI installer (WiX v7)'
    $eulaMarker = Join-Path $Root '.wix-eula-accepted'
    if (-not $AcceptWixEula -and -not (Test-Path $eulaMarker)) {
        Write-Host ''
        Write-Host 'WiX v7 asks you to accept its EULA, which includes the Open Source Maintenance Fee.'
        Write-Host 'The fee only applies to organisations with more than US$10,000 annual revenue.'
        Write-Host 'Details: https://docs.firegiant.com/wix/osmf/'
        $answer = Read-Host 'Type Y to accept and build the installer, or anything else to skip it'
        if ($answer -match '^(y|yes)$') { Set-Content -LiteralPath $eulaMarker -Value "Accepted wix7 on $(Get-Date -Format s)"; $AcceptWixEula = $true }
    } elseif (Test-Path $eulaMarker) {
        $AcceptWixEula = $true
    }

    if ($AcceptWixEula) {
        $version = ([xml](Get-Content (Join-Path $Root 'Directory.Build.props'))).Project.PropertyGroup.Version
        & dotnet build installer\CDRipper.Installer.wixproj -c $Configuration -p:AcceptEula=wix7 -p:AppPublishDir=$AppOut -p:ProductVersion=$version -o $Artifacts
        if ($LASTEXITCODE -ne 0) {
            Write-Warning 'The installer could not be built (see the errors above). The portable ZIP is still ready to use.'
        } else {
            $msi = Join-Path $Artifacts 'CD-Ripper-Setup.msi'
            if ($SigningEnabled -and (Test-Path $msi)) { Sign-Files @($msi) }
            Write-Host "Created $msi"
        }
    } else {
        Write-Host 'Skipped the installer. The portable ZIP is ready to use.'
    }
}

Step 'Done'
Get-ChildItem -LiteralPath $Artifacts -File | ForEach-Object { Write-Host ("  {0,-30} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
Write-Host ''
Write-Host 'Run the app now with: artifacts\app\CDRipper.exe' -ForegroundColor Green
