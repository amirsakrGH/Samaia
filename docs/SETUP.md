# Samaia — build, run, install and remove

## Build from source

Requirements: Windows 10 2004 (19041) or later, x64, and the .NET 10 SDK.

```
dotnet build
dotnet test --project tests/Samaia.Core.Tests
dotnet publish src/Samaia.App -p:PublishProfile=win-x64
```

The publish output goes to `artifacts/publish/win-x64/` and contains:
* `Samaia.exe`: self-contained, includes the .NET runtime.
* `SoundTouch.Net.dll` and `TagLibSharp.dll`: kept as separate files so they can be replaced (LGPL).

Copy the whole folder to any location, for example `%LocalAppData%\Programs\Samaia\`, and run `Samaia.exe`.
Nothing needs to be installed, and the app needs no admin rights and no internet connection to play. Its only network use is the
update check (GitHub "latest release", at start and daily), which can be turned off in Settings → General → Updates.

## Installer and updates

The installer is built with Inno Setup 6 from `installer/Samaia.iss` after publishing:

```
dotnet publish src/Samaia.App -p:PublishProfile=win-x64
ISCC.exe /DAppVersion=1.1.0 installer\Samaia.iss
```

It installs per user into `%LocalAppData%\Programs\Samaia` (no admin rights) and writes `artifacts\Samaia-Setup-x64.exe`.
Keep the version in `Directory.Build.props` and the `/DAppVersion` value the same.

To publish an update, create a GitHub release tagged `vX.Y.Z` with two assets named exactly `Samaia-Setup-x64.exe` and
`Samaia-win-x64.zip`. Installed copies find it through the GitHub API, download the installer, check it against the SHA-256
digest GitHub publishes for the asset, run it with `/VERYSILENT` and restart. Portable copies open the release page.
Uninstalling keeps `%LocalAppData%\Samaia` (library, settings, history) and removes the "Open with" registrations.

## Where Samaia keeps data

| Path | Contents |
|---|---|
| `%LocalAppData%\Samaia\samaia.db` | Library, queue, settings, playback session |
| `%LocalAppData%\Samaia\logs\` | Daily rolling logs, last 7 files kept |
| `%TEMP%\.net\Samaia\<hash>\` | Native DLLs extracted from the single-file exe on first run |

## Windows integration (optional, per user)

Open Settings → General → Windows integration:
* **Add Samaia to “Open with”**: adds Samaia to "Open with" for the supported audio types. It never changes your current default app.
* **Choose default player…**: opens Windows Settings, where you can choose Samaia as the default yourself.
* If Samaia is not listed there, which happens on some recent Windows 11 builds: in an "Open with" dialog, choose **Choose an app on your PC** and select `Samaia.exe`.
* **Minimize to tray**: optional. Closing the window always exits.

If you move `Samaia.exe` to another folder, register the file types again. The page shows "not registered" when the stored path no longer matches.

## Uninstall

1. In Samaia, go to Settings → General and click **Remove registration**, if you registered the file types.
2. Exit Samaia and delete its folder.
3. Optional: delete `%LocalAppData%\Samaia` (your library and settings) and `%TEMP%\.net\Samaia`.

If you deleted the exe before removing the registration, delete these per-user registry keys:
* `HKCU\Software\Classes\Samaia.AudioFile`
* `HKCU\Software\Classes\Applications\Samaia.exe`
* `HKCU\Software\Clients\Media\Samaia`
* the `Samaia` value under `HKCU\Software\RegisteredApplications`
* the `Samaia.AudioFile` values under `HKCU\Software\Classes\<.ext>\OpenWithProgids`

## Diagnostics

Set `SAMAIA_DIAG=1` before starting the app to log allocation and GC counters every 10 seconds.
`tools/perf/measure.py` reproduces the CPU and memory measurements in `docs/M4-report.md`. It needs only the Python standard library.
