# Milestone 3 — Visual identity, themes and floating windows

Date: 2026-12-12 · Same reference machine as M0–M2 (Windows 11 build 26300, single monitor 1456×819 logical at 125 %, NVIDIA GPU).
Results come from tests that were actually run, or from manual runs of the Debug build driven on this machine
(marked **manual-verified**). Items marked **manual** have not been run yet.

## 1. Delivered

| Area | Where | Notes |
|---|---|---|
| Brand | `Assets/Brand/Logo.xaml`, `Samaia.ico`, `tools/brand/render_icon.cs` | Vector crescent + star + wave mark; the `.ico` (16–256 px) is rendered from the same XAML geometry by `dotnet run tools/brand/render_icon.cs -- src/Samaia.App/Assets/Brand` |
| Icons | `Assets/Icons.xaml` | 22 vector glyphs (`Icon.*`), stroke/fill styles; no bitmap icons |
| Themes | `Theming/ThemeManager.cs`, `Theming/Themes/*.xaml` | Dark, Light, Glass, Recitation. WPF Fluent `ThemeMode` for controls (experimental API WPF0001, suppressed) + our palette dictionaries. Live switch with no restart |
| Glass | `ThemeManager.ApplyToWindow` | DWM Acrylic (`DWMSBT_TRANSIENTWINDOW`, build ≥ 22621) under an app-owned tint (opacity slider). Falls back to the solid `Brush.WindowFallback` elsewhere. Native caption buttons are used in Glass (`UseAeroCaptionButtons`), custom ones otherwise |
| Artwork accent | `Core/Visuals/AccentColor.cs`, `MainViewModel.ComputeAccent` | Weighted hue histogram on a 32 px thumbnail; lightness/saturation clamped per surface for contrast; greyscale art keeps the theme accent. Cached (256 entries) |
| Living background | `Controls/Starfield.cs`, `Controls/CrossfadeImage.cs`, `Theming/RenderLoop.cs` | Starfield, blurred cover blend, accent glow reacting to output RMS (`RenderMixer.Level`). One render loop, 60 FPS or 30 FPS (low-power); stops when minimized, hidden or nothing needs frames |
| Motion | `MainWindow.xaml.cs` | Launch/exit animation, play/pause morph, queue drawer slide, art crossfade, mode morph. Reduce Motion makes all of them instant |
| Custom title bar | `MainWindow.xaml` (WindowChrome) | Logo, search, mode buttons, settings; maximize margin fixed; resize borders kept |
| Mini player | `Floating/MiniPlayerWindow.*` | 3 sizes, hover controls, progress, ghost badge, wheel = volume with OSD, double-click = full player |
| Pill (“island”) | `Floating/PillWindow.*` | Collapsed 220×38 with marquee title and level-driven mini wave; expands on hover to 360×78 with transport and scrub; collapse delay configurable |
| Floating behaviour | `Floating/FloatingController.cs`, `WindowManager.cs` | ADR-001: layered + no-activate + tool window. Dock to 5 positions, snap (24 DIP), placement saved per mode in **physical pixels with stable monitor ID**, recovers off-screen windows on display/DPI/work-area change (500 ms debounce), monitor picker, always-on-top |
| Ghost mode | `FloatingController.SetGhost` | `WS_EX_TRANSPARENT` click-through + 60 % opacity. Refused in Full mode, and refused unless its exit hotkey registered successfully; turned off automatically if the hotkey is lost |
| Lyrics overlay | `Floating/LyricsOverlayWindow.*` | Always click-through, bottom-centre of the chosen monitor, fades between lines |
| Global hotkeys | `Platform.Windows/Input/HotkeyService.cs`, `Core/Input/HotkeyGesture.cs` | `RegisterHotKey` on a message-only window, `MOD_NOREPEAT`. Editable in Settings → Hotkeys with per-row status (registered / in use by another app / invalid). Defaults: Ctrl+Alt+P/→/←/↑/↓/M/G |
| Settings | `AppSettings`, Settings popup tabs | General / Appearance / Floating / Hotkeys. All new options persist (covered by the settings round-trip test) |
| Font | `Assets/Fonts/`, `App.xaml` (`Font.UI`) | IBM Plex Sans Arabic Regular/SemiBold/Bold (OFL-1.1, unmodified, from github.com/IBM/plex) embedded as resources, Segoe UI fallback. A WPF check confirmed the three files resolve as one family with real weights (no synthetic bold); manual-verified in the running app |
| Strings | `Strings.{ar,en}.xaml` | 166 keys (59 new), identical key sets |

## 2. Commands actually run

```
dotnet build                     → 0 warnings, 0 errors (TreatWarningsAsErrors)
dotnet test --project tests/Samaia.Core.Tests            → 68/68
dotnet test --project tests/Samaia.Infrastructure.Tests  → 18/18
dotnet test --project tests/Samaia.Audio.Tests           → 53/53 (3 consecutive runs)
dotnet test --project tests/Samaia.Integration.Tests     → 15/15 (includes real RegisterHotKey: register, conflict, release on dispose)
```

New automated tests: accent extraction (dominant hue, greyscale → none, surface clamping), hotkey gesture parse/round-trip/rejects,
hotkey service against the real Win32 API, and the extended settings round-trip (theme, mode, placements with negative coordinates, hotkeys).

## 3. Manual-verified on this machine (Debug build, computer-driven)

* Dark, Light, Glass and Recitation themes switched live from Settings; controls, text and accent readable in each. Glass shows the desktop through Acrylic; native caption buttons, no overlap with ours.
* Rendering reported as “hardware (tier 2)”; starfield and glow animate while playing.
* Mini player: docked bottom-right, hover reveals controls, progress bar tracks playback (and is empty when nothing is loaded), expand returns to the full player, its menu (dock / monitor / size / always on top / ghost with its gesture / lyrics overlay / close) opens from the monitor button.
* Pill: collapsed and expanded states, transport and scrub, restored as the start-up mode after restart.
* Ghost: dimmed card with badge, clicks pass to the desktop, hover controls disabled; leaving it by returning to the full player works. Pressing Ctrl+Alt+G in Full mode shows the “ghost needs mini/pill” message.
* Global hotkeys: Ctrl+Alt+P paused playback, Ctrl+Alt+M switched Full → Mini.
* Lyrics overlay shows the synced line at the bottom of the screen; lyrics list stays in sync in the main window.
* Queue drawer opens/closes; a second launch with a file forwards it to the running instance and brings the full player back.
* Transport and timeline render left-to-right in both languages (this settles the M2 open point on RTL slider direction).

## 4. Issues found and fixed during review

* Native DWM caption buttons overlapped the custom ones in Glass → custom buttons hidden while the native backdrop is active.
* Thin progress bar was drawn full when duration was 0 → indicator hidden when `Maximum` is 0.
* Seek sliders put the thumb at the far end when idle (`Maximum == Minimum`) → bound to `SeekMaximum` (≥ 1).
* “Ghost active” status message stayed after ghost was turned off → cleared.
* `CrossfadeImage` could not reset values held by finished animations → animations cleared before setting.
* Lyrics overlay stayed on screen (over other windows) while paused → shown only while playing.
* `WindowManager.Dispose` made idempotent (closing and exit both call it).

## 5. Known limitations (M3)

* **Fluent theme** uses WPF's experimental `ThemeMode` API (WPF0001); it may change in later .NET versions.
* **Glass** uses Acrylic (transient-window material), not Mica; on Windows 10 / builds before 22621 it shows the solid fallback.
* **Snap Layouts** flyout does not appear on the custom maximize button (Dark/Light/Recitation); it does in Glass (native buttons).
* **Floating windows over exclusive-fullscreen games** are not shown (Windows limitation); borderless-windowed apps are fine.
* **Main window position/size** is not persisted yet (floating placements are).
* Ghost could only be exited through the full player in the automated run: the computer-use tool cannot send keys while the desktop shell is in front, so **Ctrl+Alt+G from Ghost** is covered by the hotkey integration test, not by a manual run.
* Starfield, glow and morph are visual effects: verified by eye only, no frame-time measurement yet (planned for M4 performance work).

## 6. Manual checklist for you

1. Mixed-DPI multi-monitor: move the mini player to the second monitor, change its scale, unplug it — the window should come back to a visible place.
2. Ghost over a real app (browser/editor): clicks reach the app; Ctrl+Alt+G brings the controls back.
3. A hotkey already used by another app shows “in use” in Settings → Hotkeys, and Ghost refuses to start if Ctrl+Alt+G is taken.
4. Reduce Motion and Low-power rendering in Settings → Appearance.
5. A track with real cover art: the accent colour and the blurred background follow the art.

## 7. Next milestone (M4)

System Media Transport Controls, tray icon, file associations, publish verification (self-contained single file) and performance measurements.
