# Milestone 4 — Windows integration, packaging and release hardening

Date: 2026-12-13. Results come from tests that were actually run, or from manual runs driven on this machine
(marked **manual-verified**). Items marked **manual** have not been run yet.

**Reference machine:** Intel Core i5-12400 (6C/12T), 16 GB RAM, NVIDIA GeForce GTX 1650 + Intel UHD 730 (WPF render tier 2),
Windows 11 build 26300, Balanced power plan, two monitors (primary 1456×819 logical at 125 %).

## 1. Delivered

| Area | Where | Notes |
|---|---|---|
| SMTC | `Platform.Windows/Media/MediaSession.cs`, `App/Shell/ShellIntegration.cs` | `SystemMediaTransportControlsInterop.GetForWindow` on the main window. Publishes title, artist, album, artwork (embedded cover bytes) and Playing/Paused/Stopped/Closed. Play, Pause, Stop, Next and Previous from Windows go to the same commands as the UI. Track updates are coalesced, so a track change publishes once |
| Tray | `App/Shell/ShellIntegration.cs` (H.NotifyIcon 2.4.1) | Icon visible while Samaia runs. Left click shows or hides the window. Menu: Show/Hide, Play/Pause, Next, Previous, Mini-player, Pill, Exit. Exit goes through the normal save-and-close path. Created with Efficiency Mode **off**, because Efficiency Mode lowers priority and would hurt audio. Removed on exit |
| Minimize to tray | `AppSettings.MinimizeToTray`, Settings → General | Off by default. When on, minimizing hides the window from the taskbar. Closing (×) still exits, so audio never keeps running hidden unless the user chose this |
| File types | `Platform.Windows/Shell/FileAssociations.cs`, Settings → General | Per-user (HKCU) ProgID `Samaia.AudioFile`, `OpenWithProgids` entries, `Applications\Samaia.exe` and Default-Apps capabilities. Never writes UserChoice or the extension default, and needs no admin rights. Buttons: register, remove, and open Default Apps (`ms-settings:defaultapps?registeredAppUser=Samaia`). Detects when the app was moved (needs re-registering) |
| Explorer activation | `App.OnInstanceMessage` | Paths are validated and forwarded over the existing ACL'd named pipe. When Explorer starts one process per selected file, the first file plays and the rest of the burst (within 1 s) is queued after it |
| Fonts/assets | M3 + this milestone | IBM Plex Sans Arabic bundled (OFL), icon and vector assets embedded; verified in the published build on a fresh profile |
| Publish | `Properties/PublishProfiles/win-x64.pubxml` | Self-contained, single-file, x64. Trimming, ReadyToRun and AOT stay off (spec 12.2) |
| Diagnostics | `App.StartDiagnostics` | Opt-in with `SAMAIA_DIAG=1`: every 10 s it logs allocations and GC counts. The library scan logs its duration and counts |
| Keyboard | `MainWindow.xaml` | Ctrl+Space play/pause. Ctrl+←/→ previous/next, now matching the left-to-right transport (they were mirrored for the RTL layout of M2). Ctrl+O, Ctrl+B, Ctrl+Q, Ctrl+M as before |
| Idle rendering fix | `MainWindow.StarsAnimated`, `MiniPlayerWindow` | The starfield used to drift whenever a window was visible, even with nothing playing. It now animates only while audio plays, and stays drawn but frozen otherwise. Idle CPU went from 2.47 % to 0.05 % |

## 2. Commands actually run

```
dotnet restore                   → ok (offline cache)
dotnet build                     → 0 warnings, 0 errors (TreatWarningsAsErrors)
dotnet test --project tests/Samaia.Core.Tests            → 68/68
dotnet test --project tests/Samaia.Infrastructure.Tests  → 18/18 (settings round-trip now includes MinimizeToTray)
dotnet test --project tests/Samaia.Audio.Tests           → 53/53 (2 consecutive runs)
dotnet test --project tests/Samaia.Integration.Tests     → 16/16 (new: file registration against a throw-away HKCU key)
dotnet publish src/Samaia.App -p:PublishProfile=win-x64  → artifacts/publish/win-x64/
python -I tools/perf/measure.py <exe> <90 s WAV> 15 45   → table in section 4
```

Publish output: `Samaia.exe` 163.2 MB (runtime + WPF, uncompressed), plus `SoundTouch.Net.dll` and `TagLibSharp.dll` kept
separate for LGPL replaceability. At first run, the native WPF/SQLite DLLs are extracted to `%TEMP%\.net\Samaia\<hash>\`
(observed: `wpfgfx_cor3`, `PresentationNative_cor3`, `D3DCompiler_47_cor3`, `PenImc_cor3`, `vcruntime140_cor3`, `e_sqlite3`).

## 3. Verification results

| Check | Result |
|---|---|
| SMTC session | **manual-verified** with an external `GlobalSystemMediaTransportControlsSessionManager` probe: Windows lists `Samaia.exe`, with the Arabic title, artist, album and a thumbnail for a file with embedded art, and the Playing state. Pause and Play sent from outside change the player. After the queue ends, the metadata is cleared and the state is Stopped |
| Several media apps open | **manual**: not run (only Samaia was playing) |
| Tray | **manual-verified**: icon appears; a left click hides and restores the window; minimize-to-tray hides the taskbar button and the tray restores it (a restore bug was found and fixed, see section 5); the icon is removed on close (no ghost icon after restart). **Context menu: manual**, because the automation tool cannot right-click the shell |
| File registration | **Integration test**: registers, leaves the existing default and other apps' OpenWith entries intact, unregisters only its own keys. **manual-verified** on the real HKCU: the UI switched to "registered", the keys were present, the .mp3 default stayed unchanged, and the keys were removed afterwards |
| Default Apps link | **manual-verified**: opens Settings → Default apps. **Limitation:** on this build (26300), Settings and the .mp3 picker did not list the per-user registration (see section 6) |
| Explorer-style activation | **manual-verified** by running the registered command line for two files 0.3 s apart: the first played, the second was queued after it |
| Clean profile + offline | **manual-verified** with the published exe and an empty `%LocalAppData%\Samaia`: database and logs created, Plex font and icons render, WAV/FLAC play, SMTC works, no warnings in the log, and `netstat` shows **no sockets** owned by the process. The source has no networking APIs (audited by search) |
| Crash recovery | **manual-verified**: forced kill (`taskkill /F`) during playback at about 1:17, then restart: same track restored at 1:19, **paused** (auto-resume is off by default). The session is saved every 10 s while playing |
| Database recovery | Covered since M1 (integrity check, corrupt DB quarantined, migrations tested in `DatabaseTests`) |
| Missing library folder | Covered since M2: records are kept and marked unavailable (`ScanResult.MarkedUnavailable`) |
| Accessibility | Audit: every icon-only button has `AutomationProperties.Name` and a tooltip, and text buttons name themselves. Keyboard shortcuts for core playback exist. Fluent focus visuals are used on standard controls. **manual**: a Narrator pass and text scaling at 150 % and 200 % were not run |
| RTL/LTR | Verified in M2/M3 for both languages; unchanged here |
| DPI | Mixed-DPI and hot-plug are **manual** (checklist in M3) |

## 4. Performance (Release, single-file publish)

Protocol: launch, settle for 15 s, then sample every 1 s for 45 s through `GetProcessTimes` and `GetProcessMemoryInfo`.
CPU is the share of the **whole machine (12 logical CPUs)**; one fully busy core = 8.3 %. Audio: 44.1 kHz stereo
16-bit WAV, WASAPI shared, Dark theme, 1× speed, EQ and normalization off. Window 960×600 DIP, not covered.

| Scenario | Private bytes avg | Working set avg | CPU avg | CPU peak (1 s) |
|---|---|---|---|---|
| 1 Idle, visible, nothing loaded — **after the fix** | 91.0 MB | 163.7 MB | **0.05 %** | 0.26 % |
| 1 Idle, visible — before the fix (for reference) | 109.6 MB | 170.1 MB | 2.47 % | 3.52 % |
| 2 Idle, minimized | 102.8 MB | 164.8 MB | 0.04 % | — |
| 3 Playback, effects off | 104.6 MB | 185.5 MB | **0.76 %** | 1.82 % |
| 4 Playback, Starfield only (60 FPS) | 105.8 MB | — | 2.67 % | — |
| 5 Playback, Glow only (60 FPS) | 108.2 MB | — | 2.25 % | — |
| 5b Playback, all effects (default) | 115.3 MB | 186.2 MB | 3.18 % | 4.56 % |
| 5c Playback, all effects, Low-power 30 FPS | 106.3 MB | — | 2.22 % | — |
| 5d Playback, minimized | 114.8 MB | — | 0.57 % | — |
| 6 Library scan, 3000 FLAC in 30 folders, first scan | — | — | 773 ms total | — |
| 6b Incremental rescan of the same 3000 files | 112 MB | — | 0.95 % (22 ms scan) | 6.38 % |
| 7 Scrolling the 3000-row library | 112.9 MB | — | 0.37 % | 3.52 % |
| 7b Idle, 3000-entry queue restored, cover shown, 30 s (2 runs) | 139.7 / 153.8 MB | 183 / 202 MB | 0.04–0.05 % | 0.26 % |
| 7c Artwork browsing: Next ×200, one every 250 ms, each track with its own 500×500 cover, 50 s (2 runs) | 169.4 / 176.3 MB (max 184.9) | 216 MB | 4.2–4.4 % | 9.11 % |
| 8a Mini-player, playing (starfield on), 2 runs | 120.6 / 124.0 MB | — | 2.43 / 2.44 % | — |
| 8b Pill, playing | 119.7 MB | — | 1.70 % | — |

"—" means the value was not recorded.

**Scenario 7b/7c setup:** 3000 generated FLACs, each with its own embedded 500×500 PNG cover (about 260 KB) and its own title, artist and album. Startup with the 3000-entry queue: the window appears after **0.81 s**, the same as with an empty queue (2 runs each; a first cold-disk launch took 5.45 s). Each track change allocates about 12 MB of managed memory: the tag and cover read, the decoder, and the accent and blur work. During rapid skipping (4 tracks/s) this triggers frequent gen2 collections. Private bytes then swing between 230 and 400 MB because the GC keeps freed memory reserved; the swing stops when skipping stops. The managed heap stays at 10–19 MB, so this is not a leak. At normal listening (one track change every few minutes) it does not show up. The test tracks are a few seconds long, so after the 200 skips the player kept auto-advancing; this is why the settle phase is not reported as "idle".

**GC settings tried for the memory target** (scenario 1 / 3, private bytes): default 91.7 / 103.8 MB; `GCConserveMemory=5` 91.1 / 103.9 MB (no effect); `GCgen0size=4 MB` 88.4 / 97.3 MB (−3 to −6 MB). Neither gets near 75 MB, so neither is adopted.

**Against the budgets (spec 13.1):**
* Audio-only playback below 2 %: **met** (0.76 % visible with effects off, 0.57 % minimized).
* Idle/minimized below 0.5 %: **met** (0.04–0.05 %).
* Memory below 75 MB: **not met**. Minimal case: 91 MB private, 164 MB working set. The managed heap is only about 12 MB (DIAG log). The rest is native and runtime: WPF/milcore and Direct3D, the Fluent theme resources, JIT-compiled code (ReadyToRun is off by spec), font caches, and the WASAPI and decoder buffers while playing. Lowering it further would take ReadyToRun or trimming experiments, which spec 12.2 defers.
* Visual effects at 60 FPS cost about 1.5–2.4 % of the machine each (measured before the starfield change in section 5b, which brings all effects to about 2.2 %) (about 20–30 % of one core). Most of this is WPF composing a full window frame at 60 FPS, not our per-frame code, which only sets a few properties or draws 140 ellipses. Low-power (30 FPS) saves about 1 percentage point. These scenarios have no separate budget. Users who want the minimum can turn effects off or use Low-power; the numbers above let them judge.
* Allocations (`SAMAIA_DIAG`): idle about 5 KB/s. During playback with effects, about 172 KB/s on average (about 450 KB/s at most), mostly WPF render data from the starfield's `OnRender`. During the measured playback there were 5 gen0 collections and none in gen1 or gen2. The audio callback allocates nothing (M0/M1 design, unchanged). No playback errors or warnings were logged.

## 4b. Interpretation notes

* Peaks of 3.5–9 % are single 1-second samples (startup work, scan bursts, the first frames after showing a window).
* The large-library test used 3000 copies of one tagged FLAC, so all tags are identical. Scan speed therefore reflects the file system, TagLib and SQLite, not unusual tag content.

## 5. Issues found and fixed during M4

* Restoring from the tray after minimize-to-tray showed only a taskbar button. The window was hidden while minimized, and setting `WindowState` on a hidden window is not applied to the native window. Fix: show first, then restore the state (`MainWindow.BringToFront`).
* The starfield drew frames while idle in the main window and in the mini-player (idle CPU 2.47 %). It now animates only during playback.
* Ctrl+←/→ were still mirrored from the M2 RTL transport.
* The file registration format was aligned with other per-user apps: empty `REG_SZ` OpenWith values, `Software\Clients\Media\Samaia\Capabilities`, and an unquoted icon path.

* **Main window placement** is now persisted: position and size of the last normal state, plus maximized. It is restored on the same monitor, or on the primary monitor if that monitor is gone (same calculator as the floating windows). Verified by a script: a normal window on the primary monitor, a window on the second monitor, and maximize → restart → restore all come back to the exact pixel rectangle. A first version saved the maximized origin as the normal position, because `LocationChanged` fires before `WindowState` changes; tracking is now deferred until the state has settled.
* **Measurement tool bug, found during this work:** `tools/perf/measure.py` used `with sqlite3.connect()`, which commits but does not close. It held the database open while the app ran. A scratch script with the same mistake restored a backup over the database while a write-ahead log was still pending, and the development database ended up malformed. The app then tried to quarantine the file, as designed, and could not, because the script held it open. The tool now closes its connections. The app's recovery path was rechecked with the actual damaged file (quarantined, fresh database created), and a regression test for damaged inner pages was added. The development profile's data was salvaged; 145 of 412 play-history rows could not be read.

## 5b. Real-file pass (an MP3 from the user, 2026-12-13)

File: MP3, 192 kbps, 48 kHz joint stereo, 2:17, ID3v2.3, Latin title, an artist and no album, 362 KB PNG front cover. Published build.

| Check | Result |
|---|---|
| Playback, duration | Plays; shows 2:17 (matches the frame count). Title, artist and cover shown |
| Windows media card (SMTC) | Probe: title, artist, empty album, thumbnail, Playing, Next enabled |
| Seek | Click at 70 % of the bar → 1:36, read 1:38 two seconds later |
| Pause / resume after restart | Ctrl+Space paused at 1:39. Graceful close, then reopen without arguments: same track restored at 1:39, paused, window in the same place |
| A–B loop | A 1:40, B 1:46: playback wraps back to A |
| Clip export | Save dialog proposes `<title> 1.40-1.46.wav`. Result: 6.36 s, 48 kHz stereo 16-bit WAV, RMS −15.7 dBFS (real audio, not silence) |
| Arabic title after this file | Still right-to-left |
| Open from outside while in the mini player | The file plays and the full window comes back |

| Scenario (MP3, 15 s warm-up, 45 s) | Private bytes avg (max) | Working set | CPU avg | CPU peak |
|---|---|---|---|---|
| 3 Effects off | 106.4 MB (111.8) | 190.4 MB | 0.60 % | 1.95 % |
| 5b All effects, **before the fix below** | 275.5 MB (382.7) | 190.0 MB | 3.30 % | 4.82 % |
| 5b All effects, after the fix | **120.6 MB (123.9)** | 189.3 MB | 3.32 % | 4.30 % |
| 5d Minimized | 179.5 MB (182.4) | 192.7 MB | 0.39 % | 0.91 % |
| 8a Mini-player, after the fix | 132.3 MB (135.4) | 193.2 MB | 2.22 % | 3.52 % |

5d was measured before the fix, right after 5b in the same run. It was not re-measured; while minimized nothing is drawn.

**Bugs found with this file and fixed:**
* **Blurred cover re-rendered on every animation frame.** The full-window cover blend (blur radius 70) was redrawn for every starfield and glow frame. With a real cover, private bytes reached 275–383 MB. The earlier WAV measurements had no cover, so they did not show it. The managed heap stayed at about 12 MB: these were native WPF render surfaces. Fix: `BitmapCache` on the cover layer in the main window and in the mini player, so the blur is rendered once per cover. Starfield only and Glow only without the cover blend measured 108 and 112 MB, confirming the cause. Pixel samples of the title bar show the cover tint still changes with the track.
* **Latin titles in the Arabic UI were trimmed at the wrong end** (shown as "…Alexander rybak … tren"). Titles and artists now take their direction from their first strong letter (`TextDirection`, unit-tested), so a Latin title trims at its own end. Arabic titles are unchanged.
* **The two-line title showed only one line.** `MaxHeight` 54 (mini player: 44) was smaller than two lines of IBM Plex Sans Arabic, which has tall line spacing. It is now 64 (54) and the full title fits on two lines.

Seen, not changed: a 16:9 cover is shown cropped to the square cover frame (fill), as in most players.

**Speed:** 1.25× moved the position from 0:12 to 0:25 in about 10.3 s (a ratio of about 1.26). Reset to 1.00× afterwards; no warnings in the log for the whole session.

**Starfield redraw rate (follow-up):** the stars drift at most about 4 px/s and twinkle in 8 brightness steps, so redrawing them 60 times a second produced nearly identical frames. They now redraw at most 20 times a second (under 0.2 px of movement per step); the glow and the rest of the UI keep 60 FPS. Same MP3, 15 s warm-up, 45 s:

| Scenario | CPU before | CPU after |
|---|---|---|
| 4 Starfield only | 2.84 % | **1.60 %** |
| 5b All effects (default) | 2.96 % | **2.23 %** |
| 8a Mini-player | 2.22 % | **1.37 %** |

Tried and reverted: caching the cover card's drop shadow (2.84 → 2.55 % and 2.96 → 2.85 %, within run-to-run noise). Smoothness at 20 redraws/s was judged from the arithmetic, not by eye; worth a look on your screen.

## 5c. ReadyToRun experiment (spec 12.2: optional)

Same profile plus `-p:PublishReadyToRun=true`, published to a separate folder; same MP3. The .NET and WPF framework assemblies already ship precompiled, so R2R only precompiles Samaia's own assemblies and the two libraries.

| | Current (JIT) | ReadyToRun |
|---|---|---|
| Exe size | 163 MB | 228 MB |
| Window visible, median of 5 alternating launches | 0.81 s | **0.66 s** |
| CPU time used in the first 6 s | 2.00 s | 1.64 s |
| 1 Idle, visible: private / working set | **92.1 / 163.5 MB** | 103.6 / 171.2 MB |
| 3 Playback, effects off: private / CPU | **107.9 MB / 0.65 %** | 117.7 MB / 0.76 % |
| 5b All effects: private / CPU | 157.1 MB / 2.50 % | 151.4 MB / 2.39 % |

**Decision: not adopted.** R2R adds about 10 MB of private memory, which moves away from the 75 MB target. CPU is the same within run-to-run noise, and the only gain is 0.15 s at startup. It would also ship R2R-rewritten copies of the LGPL DLLs instead of the original files. Trimming was not tried: WPF trimming is unsupported, and the memory is native, not managed code. Run-to-run spread for 5b private bytes is large (120–157 MB across today's runs) because it depends on when the GC runs.

## 6. Known limitations (M4)

* **Default Apps listing on Windows 11 build 26300:** the per-user registration is correct and complete: the keys are present and the integration test passes. Even so, this build listed neither Samaia in Settings → Default apps nor Samaia in the .mp3 picker, even after restarting Settings and sending `SHCNE_ASSOCCHANGED`. Other projects report the same behaviour for HKCU-only registrations on recent Windows 11 builds; an HKLM (per-machine) registration is the usual workaround, but it needs administrator rights, which the spec rules out. Workaround for users: in the picker, use **"Choose an app on your PC"** and select `Samaia.exe`.
* **Memory** is above the 75 MB target (see section 4).
* **Single-file size** is 163 MB, because compression is off: `EnableCompressionInSingleFile` would roughly halve the size but add startup decompression time and memory. Not enabled.
* The SMTC timeline (position/seek bar in the Windows media flyout) is not published. Title, artwork, state and buttons are.
* **Manual items** still open: the tray context menu, Narrator and text scaling, multiple media apps at once, mixed-DPI and display hot-plug, and a truly clean machine or VM without development tools. This run used a clean *profile*, not a clean machine.
* Sliders use the Windows system accent, not the artwork accent (seen in M3).

## 7. Manual checklist for you

1. Right-click the tray icon: every menu item works, and Exit saves and closes.
2. Open an .mp3 with "Open with → Choose an app on your PC → Samaia.exe", then select 3 files in Explorer and press Enter.
3. Play in Samaia and in a browser at the same time; check that the media keys and the volume-flyout card follow the last active player.
4. Copy `artifacts/publish/win-x64/` to a machine or VM without .NET and without internet; run the checks in spec 12.3.
5. Narrator: move through the transport, library and settings; set text size to 150 % in Windows and check the layout.
