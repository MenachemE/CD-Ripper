# Changelog

## 2.1.0

### New
- **Automatic drive offset detection.** Settings → Ripping → Detect reads one track of a popular CD and slides it
  sample by sample (−3000 to +3000) until its AccurateRip checksum matches. The offset and drive model are saved, and
  you are warned if you later rip with a different drive.
- **Drive model** is read from Windows and shown in the Disc card and `rip.log`.
- **C2 error pointers** (optional, off by default): secure mode reads a block once when the drive reports no C2 errors,
  and falls back to double reads automatically if the drive or Windows refuses C2 reads.
- **Hidden track one audio (HTOA):** audio hidden before track 1 is detected, ripped as track 00 (if your drive can
  read it and it isn't silence), noted in `rip.log`, and placed in track 1's pregap in `album.cue`.
- **Batch mode:** eject after each rip, wait for the next disc, and rip it automatically when MusicBrainz recognises it.
- **Optional code signing** in Build.ps1: Windows certificate store thumbprint or Azure Trusted Signing; signs the app
  and the MSI with a timestamp.
- 50 self-tests (offset detection, HTOA, C2 request layout, drive descriptor parsing, cue sheet pregap, silence detection).

## 2.0.0

- **WinUI 3 interface** (Windows App SDK 1.8): Mica window, navigation pane, cover-art hero tinted with the album's colour,
  drag-and-drop cover photos, inline-editable track list, progress stepper, in-app notifications.
- Multiple cover photos per AI request; MP3 and Opus output; folder/SMB/NFS destinations with verified atomic copies;
  MusicBrainz fallback search from the AI-read barcode or artist/album; update checker; portable ZIP.
- All logic moved to `CDRipper.Core`; image handling moved to Windows' built-in WIC APIs.
- 11 AI provider presets, Test connection, HTTPS enforcement, key redaction, EXIF stripping.
- AccurateRip v1/v2, secure mode, Enhanced CD support, rip.log / album.cue.

### Not done yet
- CUETools database (CTDB) verification and repair.
