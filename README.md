# CD Ripper

A modern Windows audio CD ripper with a WinUI 3 interface, AI-assisted cover reading, AccurateRip verification and MusicBrainz tagging.

## What it does

1. **Cover first.** Drop or pick photos of the front, back or booklet. Your chosen AI provider reads the artist, album and track list.
2. **Insert the disc.** CD Ripper reads the table of contents, looks the disc up on MusicBrainz and downloads the official cover. MusicBrainz data wins; the AI reading fills gaps.
3. **Review.** Every field and track title is editable.
4. **Rip and verify.** Audio is read directly from the drive, checked against AccurateRip, encoded (FLAC, MP3, Opus or WAV), tagged, logged (`rip.log`, `album.cue`) and copied to your library (any folder, an SMB share or NFS).

## Accuracy features

- **Secure mode:** every block is read twice; mismatches are re-read until two reads agree.
- **C2 error pointers (optional):** on drives that report errors reliably, a block is read once when the drive reports no errors.
- **Drive offset detection:** insert a popular CD and select **Detect**; CD Ripper finds the offset that matches AccurateRip.
- **AccurateRip:** every track is compared with other people's rips of the same pressing.
- **Hidden track one audio:** audio hidden before track 1 is saved as track 00 and placed in the cue sheet's pregap.
- **Enhanced CDs:** the data session is skipped and the disc ID is calculated correctly.

## Batch mode

Turn on **Batch mode** on the Rip page: after each rip the tray opens, and each new disc that MusicBrainz recognises is read, matched and ripped automatically. Discs it does not recognise wait for you.

## AI providers

OpenAI, Anthropic (Claude), Google Gemini, Azure OpenAI, Mistral, xAI, Groq, OpenRouter, Ollama (local, free), LM Studio (local, free), or any OpenAI-compatible server. Pick one in Settings, paste a key, and use **Test connection** to list the models your key can use.

## Building

Double-click **Build.cmd** (or run `.\Build.ps1`). Only the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) is required. See [README-FIRST.md](README-FIRST.md).

## Privacy and security

- Cover photos are sent only when you select **Read cover with AI**, after being resized and stripped of EXIF/GPS data.
- The API key is encrypted with Windows DPAPI for your account, sent in request headers (never in URLs) and redacted from error messages.
- AI endpoints must use HTTPS; plain HTTP is allowed only for servers on your own PC (Ollama, LM Studio).
- MusicBrainz, Cover Art Archive and AccurateRip receive only disc identifiers. No analytics.
- Optional code signing in the build (certificate or Azure Trusted Signing).

## Source layout

| Path | Contents |
|---|---|
| `src/CDRipper.Core` | Ripping, AccurateRip, offset detection, AI, MusicBrainz, encoding and export logic (no UI dependency) |
| `src/CDRipper.App` | WinUI 3 desktop app (Windows App SDK, unpackaged, self-contained) |
| `tests/CDRipper.Tests` | Self-checking test runner (`dotnet run`) |
| `installer` | WiX v7 MSI project |
| `Build.cmd` / `Build.ps1` | One-step build: FLAC download, tests, publish, signing, portable ZIP, MSI |

Licensed under GPL-3.0-or-later. See `THIRD-PARTY-NOTICES.md`.
