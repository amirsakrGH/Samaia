# Milestone 2 — Advanced Audio and Main Player Experience

Date: 2026-12-12 · Same reference machine as M0/M1. Results come from tests that were actually run, or from manual runs of
the Debug build driven on this machine (marked **manual-verified**). Items marked **manual** have not been run yet.

## 1. Delivered

| Area | Where | Notes |
|---|---|---|
| Crossfade policy | `PlaybackEngine.MaybeStartCrossfade` / `MixCrossfade` | Off by default (gapless). 1–12 s equal-power, starts on an exact frame, capped at half of each track. Disabled automatically in Recitation mode (`AppSettings.EffectiveCrossfadeSeconds`) |
| Micro-fades | engine (M0/M1) + `ApplyLoopEdges` | Pause/stop/seek fades, plus 4 ms edge fades at the A–B wrap |
| Pitch-preserving speed | `TrackPipeline` + SoundTouch WSOLA | 0.5×–2.5×. Bypassed entirely at 1× (bit-exact path). Position mapping stays exact through `SourcePerOutputFrame` |
| A–B loop | `PlaybackEngine.DoSetLoop/WrapLoop`, `TrackPipeline.OutputFramesUntil` | Cut exactly at B, computed from the seek base so it never drifts. Cleared on track change or when seeking outside the loop |
| Clip export | `AudioClipExporter` (`TimeSpan` overload) | WAV always. MP3 is offered only when the Media Foundation encoder is present (`IsMp3EncoderAvailable`) |
| 10-band EQ + limiter | `Samaia.Audio/DSP/Equalizer.cs`, `RenderMixer` | RBJ peaking, Q=√2, ±12 dB, automatic pre-amp (−max boost), stereo-linked peak limiter (ceiling 0.98). Presets: flat/bass/treble/voice/loudness |
| Normalization | `Samaia.Audio/DSP/Loudness.cs` | EBU R128 / BS.1770-4 integrated loudness (libebur128 K-weighting), target −18 LUFS, limited by sample-peak headroom, ±12 dB clamp. Measured in the background at lowest priority, cached in SQLite (`loudness`) |
| LRC lyrics | `Samaia.Core/Lyrics/Lrc.cs` + now-playing panel | Multi-timestamp lines, `[offset:]`, enhanced word-time tags stripped. Encoding detection: BOM → strict UTF-8 → Windows-1256. Active line highlighted and kept in view; double-click a line seeks to it |
| Resume / history / bookmarks | `PlayerController` (M1), `Sqlite*Repository` (v2 schema) | History capped at 5000, can be disabled or cleared. Bookmarks have editable notes and jump-to |
| Sleep timer | `Samaia.Core/Playback/SleepTimer.cs` | 15/30/45/60 min or end of track. 10 s volume fade, then pause. Not persisted across restarts (by design) |
| Library UI | `MainWindow.xaml`, `MainViewModel.Library.cs` | Browse by all/artist/album/genre/folder, virtualized ListView, context menu (play/queue/reveal/remove), drag-drop of files/folders |
| Search | FTS5 `tracks_fts` + `samaia_norm` | Arabic folding (diacritics, tatweel, alef/yaa/taa-marbuta forms), prefix AND, 150 ms debounce, kept current by triggers |
| Playlists / queue | `SqlitePlaylistRepository`, queue tab | Save queue as playlist, play/append/rename/delete. Queue reorder (Alt+↑/↓), remove (Del), play (Enter), stop-after-current |
| Language / direction | `Localization/Strings.{ar,en}.xaml`, `Loc` | 107 keys, live switch with no restart, `FlowDirection` bound for the whole window. Times and numbers render LTR in both languages |

## 2. Commands actually run

```
dotnet build                     → 0 warnings, 0 errors (TreatWarningsAsErrors)
dotnet test --project tests/Samaia.Core.Tests            → 57/57
dotnet test --project tests/Samaia.Infrastructure.Tests  → 18/18
dotnet test --project tests/Samaia.Audio.Tests           → 53/53 (4 consecutive runs)
dotnet test --project tests/Samaia.Integration.Tests     → 10/10
```

## 3. Measured accuracy (automated, real engine on the real WASAPI device)

* **A–B loop:** with A=0.9 s and B=1.4 s, the burst at 1.0 s recurs every 500 ms ±0.05 ms over 10 passes, and the total drift after 4.5 s stays within ±0.05 ms. Before the fix, frame truncation (`1.4*44100 → 61739`) gave 1 frame of jitter; `Math.Round` fixed it.
* **Crossfade (2 s):** the incoming track's bursts land at 7.000 s and 9.000 s (tolerance −1/+3 ms), which means the overlap is exactly the configured 2 s. The start is computed to the exact frame (it used to be up to 21 ms late, at block granularity).
* **Speed:** the reported position is within ±10 ms of tempo × elapsed at 2.0× and 0.5×, and a burst is heard within ±30 ms of its expected time. With WSOLA the *audible* content may lead or lag by tens of ms (probe: about −60 ms at 0.5×, about +7 ms at 2×). Very short transients can be skipped at 1.5×/2.5×. This is inherent to time-stretching and is not corrected.
* **EQ:** a +6 dB band with its −6 dB pre-amp passes at unity (±5 %), and an untouched band gets only the pre-amp (−6 dB), so a boost never clips. **Limiter:** a sine at 2.0 (+6 dBFS) stays ≤ 0.9801 peak.
* **Normalization:** a −6.02 dB track gain halves the output peak (±3 %).
* **Loudness:** reference sines read within ±0.15 LU of their theoretical value (0 / −20 LUFS at 48 kHz and 44.1 kHz, mono weighting). Silence is gated out (−70). Gain rules: turn-down, peak-limited boost, ±12 dB clamp.
* **Clip export (A–B boundaries):** WAV clips contain exactly `B−A` frames, and the onset lands at 100 ms ±0.3 ms (FLAC/MP3/Opus sources). MP3 clips carry the encoder delay (about 15 ms) and up to one frame of padding, because the MF encoder writes no gapless header. This is a documented limitation.
* **LRC:** parsing, offsets, encodings (UTF-8 BOM / no BOM / CP-1256) and `IndexAt` are covered by `LrcTests`.

## 4. Manual-verified on this machine (Debug build, computer-driven)

* Arabic MP3 with tags (title with tashkeel, reciter, album) shows in the now-playing panel. The synced Arabic LRC highlights the active line, and a mixed Arabic/Latin line renders correctly.
* A–B from the transport: the status shows "تكرار 0:01 ← 0:03", playback loops, and "Clear loop" and "Export clip…" appear.
* Language switch Arabic ⇄ English: the whole window mirrors (RTL ⇄ LTR) live, and the choice persists across restarts.
* EQ popup: presets apply (bass → +6/+5/+4/+2, flat → 0). Normalization, crossfade and recitation controls are present. Preset names are localized.
* Sleep popup: "15 min" shows "Stops in 14:57" counting down, and "Cancel timer" clears it.
* History tab lists plays. Bookmark position adds "0:03 — <title>" with a jump button and delete.

## 5. Issues found and fixed during review

* `SetLoop` raised an error when nothing was playing → now a no-op.
* Dispose raced the worker on the wake handle (ObjectDisposedException) → the worker owns disposal.
* Crossfade started up to one block late → reads are limited to the exact start frame.
* Limiter peak reached 0.98012 (recovery ran after the clamp) → recover first, then clamp.
* Loudness read 0.25 dB low with the textbook RBJ shelf → libebur128 coefficients.
* XAML `BasedOn` on an implicit ListViewItem style crashed window creation → removed. Window creation now logs and shows a message instead of leaving a windowless process.
* Found by UI review: the loop status stayed in the old language after a switch, EQ preset names were not localized, and the History position column didn't update after a checkpoint → all fixed.
* Settings round-trip test compared the EQ array by reference → the test now compares it by value.

## 6. Known limitations (M2)

* Speed: WSOLA content offset of tens of ms against the reported position, and transients may be skipped at high speeds (see §3).
* MP3 export: encoder delay and padding as above. WAV is exact.
* The sleep timer is intentionally not persisted.
* The visual design uses a plain light palette. Themes, Mica/Acrylic, fonts (IBM Plex Sans Arabic), animations and floating modes are M3.
* If a track ends naturally, its history row keeps the last 10 s checkpoint rather than the exact end.

## 7. Manual checklist for you

1. **Listening:** gapless album transition (no click), crossfade 4 s between two songs, speed 0.75×/1.5× on speech (no pitch change), EQ bass preset with and without the limiter audibly clipping, normalization between a quiet and a loud file.
2. **A–B export:** loop a phrase, "Export clip…", save as WAV and as MP3, and play both back.
3. **Library:** "Add folder…" on a real music folder, then cancel a scan mid-way, rescan, and search in Arabic with and without diacritics.
4. **Large library:** 10 000+ files, then scroll the library and the queue (should stay smooth through virtualization).
5. Right-click → "Show in Explorer" selects the file. Drag files and a folder onto the window.
6. Unplug or switch the output device while playing (from M1, still valid).

## 8. Next milestone prerequisites (M3)

Themes (light/dark/system plus the recitation preset), DWM Mica/Acrylic with WindowChrome, floating modes and Ghost, global hotkeys, bundled IBM Plex Sans Arabic (OFL), and reduced-motion handling.
