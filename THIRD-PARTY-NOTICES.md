# Third-party notices

## WPF-UI

Modern Fluent UI framework for WPF. Package: `WPF-UI` 4.3.0.  
Project: https://github.com/lepoco/wpfui  
License: MIT.

## FLAC

`Build.ps1` downloads the official FLAC 1.5.0 Windows archive from https://github.com/xiph/flac/releases/tag/1.5.0, verifies SHA-256 `53f1500f0d6e7c61379d7fee50d4a9f7f504c650009506d9ba015530d76c0dde`, selects the x64 directory, and includes `flac.exe` together with the adjacent runtime DLLs it requires. FLAC's command-line programs are distributed under GPL terms; the release source is available from that page. The build copies the upstream license when present.

## WiX Toolset

The installer is built with `WixToolset.Sdk` 7.0.1 and `WixToolset.Bal.wixext` 7.0.1, restored from NuGet. WiX is not installed globally and is not required on the target computer. WiX Toolset 7 participates in the Open Source Maintenance Fee and requires acceptance of its OSMF EULA before use. Terms and sponsorship requirements: https://docs.firegiant.com/wix/osmf/

## MusicBrainz and Cover Art Archive

The application accesses public web services operated by MetaBrainz. Data and artwork have their own licenses and terms. No database or artwork is bundled with this source package.

## WPF and .NET

The application targets Microsoft .NET 10 for Windows and is published self-contained using Microsoft's SDK and runtime license terms.
