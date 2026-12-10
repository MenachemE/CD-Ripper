# Third-party notices

CD Ripper is licensed under GPL-3.0-or-later. It includes or downloads the following components.

| Component | Use | License |
|---|---|---|
| FLAC 1.5.0 (`flac.exe` and its DLLs), Xiph.Org Foundation | FLAC encoding; downloaded by Build.ps1 and shipped in `tools\` | Command-line tools: GPL-2.0-or-later. Libraries: BSD-3-Clause (Xiph) |
| .NET runtime, Microsoft | Self-contained runtime | MIT |
| Windows App SDK / WinUI 3, Microsoft | User interface | MIT (see the package license) |
| WiX Toolset v7, .NET Foundation / FireGiant | Builds the MSI (build time only) | MS-RL, plus the WiX EULA / Open Source Maintenance Fee |

Optional, not shipped: LAME (`lame.exe`, LGPL) and opus-tools (`opusenc.exe`, BSD) if you choose MP3 or Opus output.

Online services used at run time: MusicBrainz and Cover Art Archive (MetaBrainz Foundation), AccurateRip
(Illustrate; free for non-commercial use), and the AI provider you configure. Their terms apply to your use of them.
