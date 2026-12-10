# Building CD Ripper

## You need

- Windows 10 (1809 or later) or Windows 11, x64
- The **.NET 10 SDK** (x64): https://dotnet.microsoft.com/download/dotnet/10.0

Nothing else. The Windows App SDK and WiX come from NuGet automatically, and the official FLAC 1.5.0
encoder is downloaded and checked against its published SHA-256.

## Build

Double-click **Build.cmd**. It will:

1. Check that the .NET 10 SDK is installed (and tell you where to get it if not).
2. Download and verify FLAC into `tools\flac` (first time only).
3. Run the self-tests.
4. Publish the app to `artifacts\app`.
5. Create `artifacts\CD-Ripper-portable.zip`.
6. Ask once whether you accept the WiX v7 EULA, then build `artifacts\CD-Ripper-Setup.msi`.
   If you decline or the installer fails, the portable ZIP is still complete.

Options: `.\Build.ps1 -SkipTests`, `-SkipInstaller`, `-AcceptWixEula` (non-interactive), `-Configuration Debug`.

### Optional: code signing

Signing removes Windows SmartScreen's "unknown publisher" warning. You need a code-signing certificate
(or an Azure Trusted Signing account) and the Windows SDK's `signtool.exe`.

- Certificate in your Windows store: `.\Build.ps1 -SignThumbprint <certificate SHA1 thumbprint>`
- Azure Trusted Signing: `.\Build.ps1 -TrustedSigningMetadata metadata.json -TrustedSigningDlib C:\path\Azure.CodeSigning.Dlib.dll`

The app files and the MSI are signed and timestamped.

## Run

- Without installing: `artifacts\app\CDRipper.exe`
- Installed: run `artifacts\CD-Ripper-Setup.msi`, then start **CD Ripper** from the Start menu.

## First-time setup in the app

1. **Settings → AI cover reading:** pick a provider, select **Get an API key**, paste it, then **Test connection**.
   No key? Choose **Ollama (local)** and install a vision model in Ollama.
2. **Settings → Ripping → Detect:** insert a popular, mass-market CD and select **Detect** to find your drive's
   read offset automatically. Without it, AccurateRip shows "no match". If Detect can't match, look your drive up
   in the AccurateRip drive offset list and type the value.
3. **Settings → Library destination:** a folder, an SMB share (`\\nas\music`) or an NFS export.
4. For MP3 or Opus output, download `lame.exe` or `opusenc.exe` and select it in Settings.
5. **C2 error pointers** are off by default. Only turn them on if your drive is known to report C2 accurately.

## Developing

Open `CDRipper.slnx` in Visual Studio 2026 with the ".NET desktop development" and
"WinUI application development" workloads. Set **CDRipper.App** as the startup project and the platform to **x64**.

## Updating the GitHub repository with this version

This version replaces the old WPF app and removes old folders, so don't just copy it on top:

1. In your local clone, delete everything **except** the `.git` folder and `LICENSE`.
2. Extract this ZIP into the clone.
3. Commit and push (GitHub Desktop: *Commit to main* → *Push origin*). GitHub's CI will build, test and attach the MSI and portable ZIP to the run.
