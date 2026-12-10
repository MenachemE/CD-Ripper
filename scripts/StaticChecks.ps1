$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$required=@(
  'Build.cmd',
  'Build.ps1',
  'README-FIRST.md',
  'CDRipper.slnx',
  'installer/package/CDRipper.Package.wixproj',
  'installer/package/Package.wxs',
  'installer/bundle/CDRipper.Bundle.wixproj',
  'installer/bundle/Bundle.wxs',
  'src/CDRipper.App/MainWindow.xaml',
  'src/CDRipper.App/Services/CdDriveService.cs'
)
foreach($file in $required){if(-not(Test-Path(Join-Path $root $file))){throw "Required file missing: $file"}}
if(Test-Path(Join-Path $root '.github/workflows')){throw 'This package must not rely on GitHub Actions.'}
if(Get-ChildItem $root -Recurse -File -Filter '*.iss'){throw 'Inno Setup source remains in the WiX-only package.'}

$build=Get-Content -Raw (Join-Path $root 'Build.ps1')
foreach($token in @('AcceptEula','EulaId=wix7','Read-Host','dotnet build $WixPackageProject','dotnet build $WixBundleProject')){
  if($build -notmatch [regex]::Escape($token)){throw "Build.ps1 is missing required WiX behavior: $token"}
}
if($build -match 'Inno|ISCC'){throw 'Build.ps1 still references Inno Setup.'}
foreach($token in @(
  '53f1500f0d6e7c61379d7fee50d4a9f7f504c650009506d9ba015530d76c0dde',
  "Copy-Item -Path (Join-Path `$found.Directory.FullName '*')",
  'Test-FlacEncoder',
  'all adjacent runtime DLLs'
)){
  if($build -notmatch [regex]::Escape($token)){throw "Build.ps1 is missing required complete FLAC x64 preparation behavior: $token"}
}

$packageProject=Get-Content -Raw (Join-Path $root 'installer/package/CDRipper.Package.wixproj')
$bundleProject=Get-Content -Raw (Join-Path $root 'installer/bundle/CDRipper.Bundle.wixproj')
if($packageProject -notmatch 'WixToolset\.Sdk/7\.0\.1'){throw 'The MSI project must use the pinned WiX NuGet MSBuild SDK.'}
if($bundleProject -notmatch 'WixToolset\.Sdk/7\.0\.1' -or $bundleProject -notmatch 'WixToolset\.Bal\.wixext'){throw 'The bundle project must use the pinned WiX SDK and Bal extension.'}

$xmlFiles=Get-ChildItem (Join-Path $root 'installer') -Recurse -File | Where-Object {$_.Extension -in '.wixproj','.wxs'}
foreach($xmlFile in $xmlFiles){
  try{[xml](Get-Content -Raw $xmlFile.FullName)|Out-Null}catch{throw "Invalid installer XML: $($xmlFile.FullName): $($_.Exception.Message)"}
}

$source=Get-ChildItem $root -Recurse -File | Where-Object {$_.Extension -in '.cs','.xaml','.ps1','.cmd','.json','.md','.wxs','.wixproj'} | Get-Content -Raw
$patterns=@('sk-[A-Za-z0-9]{20,}','AIza[0-9A-Za-z_-]{20,}','api[_-]?key\s*[:=]\s*["''][^"'']+["'']')
foreach($pattern in $patterns){if($source -match $pattern){throw "Possible hardcoded secret matched: $pattern"}}
Write-Host 'Static checks passed.' -ForegroundColor Green
