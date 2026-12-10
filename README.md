# CD Ripper

A from-scratch, modern Windows audio CD ripper with a WPF-UI Fluent interface, AI-assisted cover recognition, MusicBrainz/Cover Art Archive matching, FLAC tagging and transactional NFS export.

Start with **[README-FIRST.md](README-FIRST.md)** and double-click **Build.cmd** on Windows.

## Privacy and security

- Cover photos are sent only when the user clicks **Analyze with AI**.
- Provider, endpoint and model are visible and configurable.
- The API key is encrypted using Windows DPAPI for the current Windows user.
- Logs never include the API key or raw authorization headers.
- Metadata and tracks stay local except for the configured AI, MusicBrainz/Cover Art Archive lookups and the requested NFS export.

## Source layout

- `src/CDRipper.App` — WPF-UI desktop application and native CD-DA reader
- `tests/CDRipper.Tests` — deterministic metadata/path/parser tests
- `installer/package` — WiX MSI project using the NuGet MSBuild SDK
- `installer/bundle` — WiX Burn setup EXE with the standard bootstrapper UI
- `Build.cmd` / `Build.ps1` — prerequisite, one-time WiX EULA confirmation and complete local build

Only the .NET 10 SDK must be installed by the builder. WiX 7.0.1 and its bootstrapper extension are pinned in the installer projects and restored automatically from NuGet. The build also downloads the SHA-256-pinned official FLAC 1.5.0 Windows x64 tool set and keeps all DLLs shipped beside `flac.exe`. See **[README-FIRST.md](README-FIRST.md)** for the OSMF EULA and build instructions.

Licensed under GPL-3.0-or-later. See `THIRD-PARTY-NOTICES.md` for bundled/downloaded components.
