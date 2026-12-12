# Milestone 1 — Foundation, Core Audio, and Persistence

Date: 2026-12-12 · Same reference machine as M0. Results come from tests that were actually run, or from manual runs of the
Debug build driven on this machine (marked **manual-verified**). Items marked **manual** have not been run yet.

## 1. Delivered

| Area | Where | Notes |
|---|---|---|
| MVVM + composition | `Samaia.App` (`App.xaml.cs`, `ViewModels/MainViewModel.cs`) | CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, all singletons |
| Playback control | `Samaia.Core/Playback/PlayerController.cs` | queue ↔ engine: gapless pre-roll (`TryPeekNext`), cursor sync on natural advance, skip of an unopenable next file, Previous restarts after 3 s |
| Smart resume | `PlayerController` + `ResumePolicy` | saved on pause/stop/track switch/10 s checkpoint; keyed by content fingerprint; cleared when finished; dropped if the real duration differs |
| Session | `IPlaybackRepository` queue state | queue + index + position restored at start, **paused** unless `AutoResumePlaybackOnStart` |
| Engine | `Samaia.Audio/Playback/*` | WASAPI shared, ring buffer, gapless, fades, device switch/recovery (from M0, hardened) |
| Devices | `WasapiDeviceService` + device picker | live refresh on add/remove/default change; a missing saved device falls back to the Windows default |
| Library | `LibraryScanner`, `TagLibMetadataReader`, SQLite repos | incremental, cancellable, missing files marked unavailable (greyed in the list), never deleted |
| Persistence | `SamaiaDatabase` | WAL, migrations with backup, corrupt-DB quarantine |
| Single instance | `Samaia.Platform.Windows/IPC/SingleInstance.cs` | `Local\` mutex per user SID; pipe per SID+session, ACL = current user only, `FirstPipeInstance` (anti-squatting), client `CurrentUserOnly`; messages are length-prefixed, size-capped, paths validated (`IpcMessage`, `PathValidator`) |
| Logging | Serilog async file sink | `%LocalAppData%\Samaia\logs`, daily, 7 files, 5 MB cap; UI/AppDomain/Task unhandled exceptions logged |
| Minimal UI | `MainWindow.xaml` | RTL Arabic, open files, add folder, rescan/cancel, device, virtualized library + queue, seek, volume, mute, error banner, Ctrl+Space/←/→/O |

## 2. Commands actually run

```
dotnet restore
dotnet build                     → 0 warnings, 0 errors (TreatWarningsAsErrors)
dotnet test --project tests/Samaia.Core.Tests            → 48/48
dotnet test --project tests/Samaia.Infrastructure.Tests  → 14/14
dotnet test --project tests/Samaia.Audio.Tests           → 38/38 (8 consecutive runs)
dotnet test --project tests/Samaia.Integration.Tests     → 10/10 (real WASAPI device, real named pipe)
```

## 3. Manual-verified on this machine (Debug build)

* Start with an Arabic-named MP3 on the command line → it is queued and plays (position advances, 6 s duration).
* Second instance with `tone.flac` → the second process exits in 0.23 s, and the first window appends and plays the file (logged "Handed 1 file(s)").
* Pause holds the position (0:02 stays 0:02).
* Graceful close, then restart → the queue, current item and 0:02 position come back, paused.
* Playing past the last item ends cleanly ("لا يوجد تشغيل").

## 4. Issues found and fixed during review

* **Engine seek race.** The new position was published before its audio was buffered. If the device pulled in that window, it got one period of silence; the Audio tests failed intermittently with a constant 10 ms onset shift. The marker is now published after the fill (`PlaybackEngine.DoSeek`).
* **Relative command-line paths** were rejected, which is correct for IPC. The app now resolves them against the current directory before validating.
* **Queue selection** was lost when the list was rebuilt with an unchanged index. A change notification is now forced.

## 5. Known limitations (M1)

* UI strings are inline Arabic. Localization resources, English, themes, fonts and the full RTL pass are M2/M3.
* The seek bar runs left-to-right in the RTL window; its direction is decided in the M2 RTL review.
* The resume fingerprint is cached per path for the session; a file rewritten in place keeps its old key until restart.
* A secondary instance that starts while the primary is hung waits 5 s, then opens a standalone window without a server.
* Two processes writing the log at the same moment produce a second, suffixed log file for that day (the Serilog file sink is not shared).

## 6. Manual checklist for you

1. Add a large real music folder with **إضافة مجلد…**. Check that scan progress updates and **إلغاء الفحص** stops it promptly. (The automated agent cannot type into the system folder dialog.)
2. Double-click library rows; check Next/Previous/Stop, seek by dragging and by clicking, volume and mute.
3. Unplug the headphones or USB DAC while playing, then pick another device in the list.
4. Double-click an audio file in Explorer while Samaia is open (full file associations are in M4; use **Open with → Samaia.exe**).
5. Play a file over 10 minutes, stop it in the middle, play another, then come back: it should resume where you left it.

## 7. Next milestone prerequisites (M2)

Crossfade/EQ/normalization go into the render path that M0/M1 already verified. The LRC parser, history/bookmarks (schema v2 + FTS), sleep timer, and the main player UI with full RTL/localization are next.
