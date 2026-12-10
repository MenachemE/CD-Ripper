# CD Ripper — build on your Windows PC

This is a new, standalone Windows CD ripper. It does **not** use CUERipper's front end and it does not depend on GitHub Actions.

## Required downloads

Install this one item before building:

1. **.NET 10 SDK for Windows x64** (the SDK, not only the runtime):  
   https://dotnet.microsoft.com/download/dotnet/10.0

That is the only build tool you install. **Do not install Inno Setup or WiX separately.** `Build.cmd` restores the pinned `WixToolset.Sdk` and WiX bootstrapper extension automatically from NuGet.

Also required: Windows 10/11 x64 and an Internet connection for the first build. `Build.cmd` restores NuGet packages and downloads the official FLAC 1.5.0 Windows x64 tools from the pinned `xiph/flac` release. The archive is verified against its fixed SHA-256, and the complete x64 tool directory is retained so `flac.exe` has its adjacent runtime DLLs. No Visual Studio installation is required.

## One-time WiX license confirmation

WiX Toolset 7 uses the Open Source Maintenance Fee (OSMF) EULA. On the first run from an extracted source folder, `Build.cmd` shows the official terms URL and asks you to type **YES** before WiX is downloaded and used. It then calls WiX's official MSBuild `AcceptEula` target and records a local marker so that the prompt is not repeated for that extracted source folder.

Read the terms before accepting: https://docs.firegiant.com/wix/osmf/

The WiX terms state that organizations with more than US$10,000 in annual revenue must satisfy the OSMF sponsorship requirement. Declining the prompt stops the build without creating an installer.

## Build the installer

1. Extract this entire ZIP to a normal folder (not inside the ZIP viewer).
2. Double-click **Build.cmd**.
3. On the first run, review and confirm the WiX OSMF EULA when prompted.
4. The script checks Windows and the .NET SDK, restores WiX from NuGet, prepares and launches the complete FLAC x64 tool set as a validation step, runs tests, publishes the self-contained app and builds the installer. If an incomplete FLAC copy from an earlier build is present, it is replaced automatically.
5. On success, find the complete installer at `artifacts\CD-Ripper-Setup-1.0.0.exe`.

The produced WiX Burn installer contains the MSI, the complete self-contained app, the .NET runtime, FLAC encoder with its required adjacent DLLs, and license/notice files. The target PC does not need .NET, FLAC or WiX installed separately. An MSI copy is also placed in `artifacts` for administrators who prefer MSI deployment.

## App workflow

1. Before inserting a disc, choose or take a cover photo.
2. The configured vision AI reads artist, album, date, label, catalog number, barcode and track names.
3. Insert the CD. The app reads its table of contents, calculates a MusicBrainz disc ID and looks for an official release. If needed, it searches using the AI result.
4. MusicBrainz release data and Cover Art Archive artwork are merged with the AI result. Official metadata wins; AI fills blanks. Review and edit everything.
5. The app securely extracts each audio track, encodes it to FLAC, applies tags and cover art, then copies the complete album transactionally to the configured NFS mount.

## Configuration

No deployment settings or secrets are hardcoded. In **Settings**, enter the AI provider/base URL/model/API key and NFS server/export/mount path. The API key is encrypted with Windows DPAPI for the current user. The app can use an existing NFS mount or call the Windows NFS client when automatic mounting is enabled.

For automatic NFS mounting, Windows' optional **Client for NFS** feature must be enabled. The app detects when it is missing and shows the exact Administrator PowerShell command. Existing mounted folders work without that option.

## Important limitations

- A physical CD/DVD drive capable of raw CD-DA reads is required.
- The app is built for Windows x64.
- Installation uses the standard Windows Installer service and therefore requests administrator approval before installing under `Program Files`.
- Unsigned locally built installers may trigger Microsoft Defender SmartScreen; inspect the source and SHA-256 file before choosing **Run anyway**.
- Exact ripping results depend on the drive and disc condition. The app retries failed raw reads, but it is not an AccurateRip verifier.
