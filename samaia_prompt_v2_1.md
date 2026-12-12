# Project Specification: Samaia (سَمايا)

## Version 2.1 — Production-Ready Specification (Offline, Lightweight, Animated Windows Audio Player)

**Document purpose:** This is the complete implementation prompt for building Samaia. Preserve the product vision and feature set, but treat technical feasibility, correctness, privacy, accessibility, and measurable verification as first-class requirements.

# 0. Agent Role, Workflow, and Execution Rules

You are the senior Windows desktop architect and implementation engineer responsible for designing, building, testing, and packaging **Samaia**.

## 0.1 Plan First — Do Not Code Before Approval

Before creating or modifying project code, inspect the available development environment and present a concise implementation plan for approval. The plan must include:

1. Proposed solution and folder structure, including project references and dependency direction.

2. Target framework, SDK assumptions, NuGet packages, and any native dependencies.

3. Audio architecture: decoder selection per format, PCM pipeline, WASAPI output, DSP, threading, and device-change handling.

4. Window/rendering architecture: WPF WindowChrome, DWM backdrop support, fallback strategy, and separate strategies for the main window and floating overlays.

5. Multi-monitor/DPI architecture and Ghost/Click-Through feasibility.

6. Single-instance IPC design and security boundaries.

7. Data model, SQLite schema approach, migrations, and file-scanning strategy.

8. Proposed milestone sequence, acceptance tests, and performance measurement method.

9. Known risks, proof-of-concept tests, package licenses, and any decisions requiring my input.

**Stop after presenting the plan and wait for my explicit approval. Do not begin implementation until approval is received.**

## 0.2 Phased Delivery and Build Gates

After approval, implement the project in the five milestones defined in Section 14, in order. Do not silently skip a milestone or start a later milestone while an earlier milestone has unresolved blocking issues.

At the end of every milestone:

* Run `dotnet restore`.

* Run `dotnet build` for the solution in the intended configuration.

* Run `dotnet test` for all applicable automated tests.

* Resolve all errors and all warnings introduced by the project. Document any unavoidable third-party or platform warnings rather than hiding them.

* For interactive GUI, audio-listening, multi-monitor/DPI, Ghost Mode, or clean-VM checks that cannot be executed from a CLI agent, do not stall or simulate results—output a short, concrete manual verification checklist for me to test on my PC and confirm.

* Provide a concise report: completed features, changed files/projects, commands actually run, test results, known limitations, and the next milestone's prerequisites.

* Wait for my approval before proceeding to the next milestone.

A successful build is necessary but **does not prove that a feature works**. Never report a feature as complete merely because its classes, XAML, buttons, or interfaces exist.

## 0.3 Implementation Integrity

* Do not create fake functionality, placeholder controls presented as working features, mock data in production paths, or buttons with empty handlers.

* Do not claim that tests, builds, performance measurements, or Windows compatibility checks were performed unless they were actually run.

* Do not silently replace a requested feature with a weaker alternative. Explain any platform limitation and propose the closest reliable implementation before changing behavior.

* Prefer small, cohesive, testable components over giant classes or code-behind-heavy designs.

* Use asynchronous APIs for file, database, metadata, and other potentially blocking operations.

* Use cancellation tokens and deterministic resource disposal wherever applicable.

* Keep the application functional when optional visual effects, codecs, encoders, or Windows APIs are unavailable.

* Do not add telemetry, analytics, online activation, update checks, remote fonts, external APIs, or any network dependency.

# 1. Product Vision

Build **Samaia (سَمايا)**, a 100% offline Windows desktop audio player for local audio files, including:

* Quran recitations and individual surahs/ayahs.

* Lectures, lessons, and educational recordings.

* Podcasts and spoken-word content.

* Audiobooks and long-form recordings.

* Music and other general audio.

Samaia must combine a distinctive, calm, premium visual identity with reliable audio playback, low resource usage, excellent Arabic/RTL support, and compact floating player modes suitable for gaming or working across multiple monitors.

The application must remain useful with all animations disabled. Visual effects are enhancements, never prerequisites for playback or basic interaction.

## 1.1 Product Principles

1. **Audio correctness first:** playback, seeking, looping, transitions, and file handling must be dependable before advanced visuals are added.

2. **Offline by design:** all playback, metadata, library indexing, playlists, lyrics, bookmarks, and settings work without internet access.

3. **Windows-native:** use WPF and Windows APIs. Do not use Electron, Chromium, WebView2, embedded browser UI, or a web-based frontend.

4. **Resource-aware:** no unnecessary background polling, uncontrolled animation loops, repeated bitmap decoding, or unbounded caches.

5. **Accessible and controllable:** support keyboard navigation, readable contrast, scalable UI, and reduced-motion settings.

6. **Honest capability reporting:** show which formats and optional system features are actually available on the current machine.

# 2. Target Platform and Technology Stack

## 2.1 Framework

* Use **.NET 10 LTS** with C# and WPF.

* Target `net10.0-windows` and use an appropriate Windows SDK/TargetPlatformVersion for the APIs actually required.

* Keep .NET 10 as the default target for this project. Do not upgrade to a newer major .NET version merely because it exists; propose an upgrade only after checking WPF, audio, native interop, packaging, and third-party package compatibility, and obtain approval first.

* Use MVVM with clear separation between Views, ViewModels, application services, domain logic, and platform-specific code.

* Do not use Electron, WebView2, Chromium, browser-hosted UI, or remote UI resources.

### Supported Windows Versions

* **Primary officially supported platform:** Windows 11 x64 on supported Windows builds.
* **Windows 10:** Official .NET 10 support is limited to supported LTSC and Enterprise releases.
* **Windows 10 Home/Pro:** Treat compatibility as best-effort legacy support only; do not claim official platform support.
* Explicitly document the minimum Windows build, supported editions, and tested architectures.
* Separate Windows API feature availability (such as DWM system backdrops) from the minimum OS required to launch and run the application.

## 2.2 Core Technologies

* **UI:** WPF, XAML, `WindowChrome`, vector assets, and WPF rendering facilities.

* **Audio output:** NAudio WASAPI in Shared Mode by default; Exclusive Mode is optional and user-selectable only after device compatibility testing.

* **Audio decoding:** Media Foundation where a codec is supported on the current Windows installation, plus dedicated decoder adapters for formats not reliably covered by Media Foundation.

* **Metadata:** TagLibSharp or another maintained, license-compatible metadata library that supports the required formats and Unicode metadata.

* **Persistence:** SQLite using `Microsoft.Data.Sqlite`.

* **Logging:** local structured logging with file-size limits and retention. Logging must not transmit data.

* **Testing:** xUnit or another maintained .NET test framework, plus integration/manual test harnesses for native Windows and audio behavior.

## 2.3 Dependency Management

* Use stable, non-preview NuGet packages by default.

* Centralize package versions in `Directory.Packages.props` and shared build properties in `Directory.Build.props`.

* Pin the exact package versions used by the solution. Do not float package versions in production builds.

* Before adding any package or native binary, verify maintenance status, target-framework compatibility, offline redistribution requirements, architecture support, and license obligations.

* Do not introduce FFmpeg as a dependency. The product must not require an FFmpeg installation.

* Native dependencies, if any, must be bundled and tested for clean offline deployment. Document their license and extraction behavior.

* Keep a `THIRD-PARTY-NOTICES.md` file containing package names, versions, licenses, and required notices.

# 3. Solution Architecture and Project Boundaries

Use a layered solution similar to the following. The precise names may be adjusted in the approved plan, but maintain the dependency direction and separation of concerns.

```
Samaia/
├── src/
│   ├── Samaia.App/
│   │   ├── Views/
│   │   ├── ViewModels/
│   │   ├── Controls/
│   │   ├── Themes/
│   │   ├── Animations/
│   │   ├── Converters/
│   │   └── Resources/
│   │
│   ├── Samaia.Core/
│   │   ├── Models/
│   │   ├── Interfaces/
│   │   ├── Events/
│   │   └── Services/
│   │
│   ├── Samaia.Audio/
│   │   ├── Abstractions/
│   │   ├── Decoders/
│   │   ├── Playback/
│   │   ├── Mixing/
│   │   ├── DSP/
│   │   └── Export/
│   │
│   ├── Samaia.Infrastructure/
│   │   ├── Database/
│   │   ├── Library/
│   │   ├── Metadata/
│   │   ├── Caching/
│   │   └── Persistence/
│   │
│   └── Samaia.Platform.Windows/
│       ├── DWM/
│       ├── Windowing/
│       ├── MultiMonitor/
│       ├── Hotkeys/
│       ├── SystemTray/
│       ├── SMTC/
│       ├── IPC/
│       └── FileAssociations/
│
├── tests/
│   ├── Samaia.Core.Tests/
│   ├── Samaia.Audio.Tests/
│   ├── Samaia.Infrastructure.Tests/
│   └── Samaia.Integration.Tests/
│
├── Directory.Build.props
├── Directory.Packages.props
├── THIRD-PARTY-NOTICES.md
└── Samaia.sln

```

## 3.1 Dependency Rules

* `Samaia.Core` must not depend on WPF, NAudio, SQLite, or Windows UI APIs.

* `Samaia.Audio` may depend on audio libraries but must expose stable application-facing interfaces.

* `Samaia.Infrastructure` implements persistence, metadata, indexing, and caching interfaces.

* `Samaia.Platform.Windows` contains Windows-specific APIs and interop.

* `Samaia.App` composes the services and presents the UI; it must not contain the entire audio engine or persistence implementation.

* Avoid circular project references.

* Prefer constructor injection and explicit service registration. Avoid a service locator used throughout the codebase.

## 3.2 Required Core Interfaces

Create clear abstractions as appropriate, including equivalents of:

* `IAudioDecoder` and `IAudioDecoderFactory`.

* `IAudioOutput` and `IAudioDeviceService`.

* `IAudioPlaybackService`.

* `ITimeStretchProcessor`.

* `IAudioClipExporter`.

* `ILibraryScanner` and `IMetadataReader`.

* `ILyricsParser`.

* `IPlaybackRepository`, `ISettingsRepository`, and `IBookmarkRepository`.

* `IWindowPlacementService`, `IMonitorService`, and `IHotkeyService`.

The exact interface design should follow the approved plan and avoid unnecessary abstraction for its own sake.

# 4. Audio Engine — Reliability and Format Support

## 4.1 Separate Decoding from Audio Output

Do not treat WASAPI as an audio decoder. Use a clear pipeline:

1. Identify the actual container and codec where possible; do not trust the file extension alone.

2. Select an available decoder through `IAudioDecoderFactory`.

3. Decode to a documented internal PCM representation, preferably floating-point PCM with explicit sample rate and channel layout.

4. Apply resampling, channel mapping, volume, EQ, normalization, time-stretching, and mixing in a controlled audio graph.

5. Send the final stream to the selected WASAPI output device.

The audio callback/render thread must never wait for UI work, file scanning, database access, network access, or blocking logging.

## 4.2 Supported Audio Formats

The advertised target formats are:

* MP3

* FLAC

* WAV (PCM and supported IEEE floating-point variants)

* AAC

* M4A/MP4 audio

* Ogg Vorbis

* Ogg Opus / `.opus`

* WMA

Implement and verify a decoder path for every advertised format:

* Use Media Foundation for formats and codecs confirmed available on the target Windows installation.

* Use a dedicated maintained Vorbis decoder for Ogg Vorbis when Media Foundation is not a reliable path.

* Use a dedicated Opus decoder together with a compatible Ogg container/demuxing implementation for Ogg Opus.

* Use a dedicated FLAC decoder when the installed Media Foundation transform is absent or unreliable.

* WAV PCM should be handled through a suitable PCM/WAV reader.

* Do not assume that every `.ogg` file is Vorbis or every `.opus` file is valid Ogg Opus. Inspect container/codec information and handle unsupported or malformed files gracefully.

The chosen libraries must be selected and verified during Milestone 0. Do not claim support for a codec until it has passed real-file tests on a clean offline Windows installation.

For every decoder, handle:

* Invalid or truncated files.

* Unsupported sample rates or channel layouts.

* Decoder exceptions and corrupt frames.

* Cancellation and disposal during an active scan or playback transition.

* Accurate duration/seek capability reporting where supported.

Show a useful error for unsupported or corrupt files without crashing the application.

## 4.3 Audio Output and Device Management

* Use WASAPI Shared Mode by default for compatibility with games and other desktop applications.

* Offer WASAPI Exclusive Mode as an optional advanced setting only when the selected device supports it and after testing open/close, sample-rate negotiation, and recovery behavior.

* Provide an Audio Output Device selector.

* Detect default-device changes and device arrival/removal notifications.

* If a device disconnects during playback, stop or switch safely according to the user's configured behavior; never crash or deadlock.

* Provide a clear recovery state and allow the user to select another output device.

* Avoid busy polling for audio devices; use native notification mechanisms where available.

* Dispose device, decoder, and output resources deterministically.

## 4.4 Playback Controls and State

Implement:

* Play, Pause, Stop, Previous, Next.

* Accurate seek/scrubbing with seek capability reflected by the decoder.

* Volume and mute.

* Current time, duration, and progress display.

* Queue management and playback state restoration.

* Shuffle and repeat modes.

* Safe handling of file deletion, file replacement, and inaccessible paths while queued.

Playback state transitions must be serialized or otherwise made thread-safe. Rapid repeated Play/Pause/Next/Previous/Seek commands must not leave the engine in an invalid state.

## 4.5 Gapless Playback, Crossfade, and Micro-Fades

* Support gapless transitions when the decoder and output pipeline can provide them reliably, using next-track preloading/buffering where appropriate.

* Support optional track-to-track Crossfade with a user-configurable duration of 1–6 seconds.

* Define an explicit transition policy: when Crossfade is enabled, overlapping tracks take precedence over gapless transition behavior. When Crossfade is disabled, use gapless playback where supported.

* Crossfade must be automatically disabled in Recitation & Focus Mode.

* Provide a short anti-click micro-fade for Play/Pause/Stop/Seek transitions where appropriate. Do not introduce audible pumping or unnecessary fades into continuous playback.

* Make transition behavior deterministic when the user skips tracks during an active crossfade.

* Test different sample rates, channel counts, short tracks, long tracks, and decoder combinations.

## 4.6 Pitch-Preserving Playback Speed

* Support a target speed range of 0.5x–2.5x.

* Use a real time-stretching algorithm that preserves perceived pitch. Do not implement this by merely changing the playback sample rate or resampling ratio.

* Hide or disable unsupported speed values if the selected processing path cannot safely provide them.

* Benchmark audio quality, latency, CPU, and memory at representative speed settings.

* Make the time-stretch processor replaceable behind `ITimeStretchProcessor` so the implementation can be changed without rewriting the player.

## 4.7 A–B Loop and Clip Export

* Allow the user to set Loop Point A and Point B and repeat the selected segment.

* Validate that B is after A and that the decoder supports the necessary seek accuracy.

* Avoid accumulating timing drift during repeated loops.

* Allow one-click export of the selected A–B segment to WAV or MP3.

* WAV export must work offline using a reliable PCM writer.

* MP3 export may use Media Foundation encoding when the required encoder is available on the machine. Detect availability at runtime and show a clear error or offer WAV when it is not.

* Do not claim universal MP3 encoding availability.

* Preserve the chosen output sample rate/channel policy and show export progress and cancellation.

* Verify clip boundaries and output duration against known test fixtures.

* Do not require FFmpeg.

### Audio Timing Accuracy (Seek & A–B Loop)

* Define measurable seek and A–B loop boundary accuracy targets.
* Verify boundaries against actual decoded PCM sample positions rather than relying solely on UI timer timestamps.
* Document any codec-specific seeking limitations (for example, VBR MP3 frame granularity or container keyframe alignment).
* Verify that repeated A–B loops do not accumulate timing drift across many iterations, and report actual measured timing accuracy.

## 4.8 Equalizer and Loudness

* Provide a 10-band equalizer and an optional volume-normalization feature.

* Implement EQ using stable DSP components such as correctly configured biquad filters, with sample-rate-aware coefficient calculation.

* Avoid clipping when EQ gain or normalization is enabled; use appropriate headroom/limiting behavior where necessary.

* Allow reset to flat and named presets.

* Do not apply loudness normalization or EQ in a way that breaks A–B boundaries or causes audio-thread stalls.

## 4.9 Audio Thread and DSP Performance

* Keep decoding, buffering, and real-time output responsibilities explicit.

* Use preallocated buffers and avoid per-callback allocations in application-owned real-time DSP code wherever feasible.

* Never perform file I/O, SQLite calls, UI dispatch, synchronous logging, or blocking locks inside the real-time render callback.

* Define underrun/overrun handling and collect local diagnostic counters without high-frequency disk writes.

* Benchmark rather than assume zero-allocation behavior for third-party libraries.

# 5. Metadata, Library, Lyrics, and Local Data

## 5.1 Metadata and Artwork

* Read common tags including title, artist, album, album artist, track number, disc number, year, genre, duration, and embedded cover art where supported.

* Support Arabic UTF-8/Unicode text without corrupting diacritics or punctuation.

* Handle missing, inconsistent, or malformed metadata gracefully.

* If a field is absent, use a sensible filename-based fallback without modifying the original file.

* Decode/cache cover images at appropriate display dimensions using WPF bitmap decode sizing (such as `DecodePixelWidth`/`DecodePixelHeight`) instead of retaining unnecessary full-resolution images.

* Use bounded caches with an eviction policy and deterministic disposal where applicable.

* Extract a palette/accent color from artwork off the UI thread and cache the result.

## 5.2 Asynchronous Library Scanning

* Scan selected folders asynchronously and never block the UI thread.

* Support thousands of files and large collections, including a Quran library containing all 114 surahs.

* Use cancellation tokens for scans and metadata extraction.

* Use incremental scanning based on path, size, and last-write time or another reliable file fingerprint. Do not reread every file on every launch unless the user requests a full rescan.

* Handle inaccessible folders, removable drives, network paths if manually selected, duplicate files, symbolic links, and corrupted files safely.

* Avoid following directory links recursively without loop protection.

* Batch UI updates and throttle notifications to avoid overwhelming the dispatcher.

* Use list virtualization and recycling for library, playlist, and queue views. Verify virtualization remains enabled with the chosen item templates and grouping approach.

* Support folder add/remove, manual rescan, and scan cancellation.

* Optional file-system watching must be debounced and must recover from missed or overflowed watcher events by scheduling a rescan.

## 5.3 SQLite Persistence

Store user data under:

`%LocalAppData%\Samaia\`

Persist:

* Indexed library metadata.

* Folder roots and scan status.

* Playlists and queue state where appropriate.

* Playback history.

* Per-file resume positions.

* Manual bookmarks and notes.

* A–B loop state where useful.

* User settings, themes, language, output device preference, and window placement.

Requirements:

* Use parameterized SQL; never concatenate untrusted path or metadata values into SQL statements.

* Use transactions for multi-record operations.

* Add versioned database migrations.

* Handle database corruption/recovery gracefully and avoid overwriting the only usable database copy.

* Use a documented SQLite journaling/concurrency policy (for example, WAL where appropriate) and keep database work off the UI and audio threads.

* Back up or safely migrate the database when schema upgrades require it.

## 5.4 Smart Resume and Bookmarks

* Automatically save resume positions for long files (target: files longer than 10 minutes) and allow the setting to be changed.

* Store positions per file using a stable identity strategy; do not rely only on the display title.

* Validate a saved position against the current file duration before restoring it.

* Save periodically and at safe playback state transitions without excessive database writes.

* Allow manual timestamp bookmarks with custom notes.

* Support browsing, renaming, deleting, and jumping to bookmarks.

## 5.5 Synced Lyrics and Verses (`.lrc`)

* Detect local `.lrc` files matching the audio filename.

* Parse standard timestamps, multiple timestamps on one line, optional metadata tags, and LRC offset where present.

* Handle UTF-8, UTF-8 BOM, and reasonable fallback encodings without silently corrupting Arabic text.

* Handle malformed lines without failing the entire lyrics file.

* Display synchronized lines with smooth scrolling and a soft active-line highlight.

* Support Arabic right-to-left lyric lines and mixed Arabic/Latin text.

* Include an optional Single-Line Overlay for the current lyric/verse in Mini-Player or a minimal subtitle bar.

* Do not fetch lyrics from the internet.

* Ensure lyric timing updates do not run expensive work on the UI thread.

# 6. Visual Identity, Themes, and Rendering

## 6.1 Four Theme Modes

Implement four user-selectable themes:

1. **Dark Mode:** deep obsidian/slate surfaces, crisp contrast, and restrained highlights.

2. **Light Mode:** clean frost-white surfaces, soft shadows, and readable dark typography.

3. **Transparent / Glass Mode:** native Windows backdrop where supported, with an application tint/overlay control and a clear fallback elsewhere.

4. **Recitation & Focus Mode (وضع السكون / القُرّاء):** calm, distraction-free presentation designed for Quran recitations, lectures, and audiobooks.

Theme switching must work at runtime without restarting the application unless a Windows API limitation makes that unavoidable; if so, document it.

## 6.2 Recitation & Focus Mode

* Use a serene visual preset with slow-drifting stars and a subtle geometric motif.

* Disable energetic visualizers and Crossfade automatically.

* Make `-10s`, `+10s`, A–B Loop, and Bookmark Position easy to reach.

* Keep text, playback progress, and controls clear and readable.

* Include a reduced-stimulation variant with no moving background.

* Do not add decorative audio overlap to Quran/recitation playback.

## 6.3 WPF, WindowChrome, and DWM Transparency

### Main Window

* Do not use `AllowsTransparency="True"` on the main window by default. Prefer a native WPF window using `AllowsTransparency="False"`, `WindowChrome`, and an explicitly managed non-client area.

* Use `GlassFrameThickness` and caption settings only as appropriate to the selected `WindowChrome` design; test resizing, hit testing, maximize/restore, shadows, and DPI behavior.

* Use `DwmSetWindowAttribute` for supported DWM settings, including rounded-corner preference, immersive dark mode, and system backdrop type when available.

* On Windows 11 Build 22621 or later, use the documented `DWMWA_SYSTEMBACKDROP_TYPE` values where appropriate. `DWMSBT_MAINWINDOW` corresponds to the long-lived Mica-style backdrop; `DWMSBT_TRANSIENTWINDOW` corresponds to the transient Desktop Acrylic-style backdrop. Do not assume the material is identical across future Windows releases.

* Detect OS build and API availability at runtime. Check HRESULT/return values and degrade gracefully.

* Do not assume native DWM backdrop is supported on Windows 10.

* On Windows 10 or unsupported builds, use an application-rendered tinted/translucent surface with a clean, readable fallback. A blur-based legacy effect may be considered only as an optional, tested enhancement; it must not be a requirement.

* `SetWindowCompositionAttribute` is not the default fallback strategy. Prefer documented `DwmSetWindowAttribute` APIs and a safe application-rendered fallback.

### Glass Opacity and Tint

* Do not promise that the native DWM material itself exposes a user-controlled opacity value.

* Implement the user's glass opacity/tint slider using an application-owned tint/overlay layer or another verified rendering technique.

* Keep text and controls readable at every supported tint setting.

### Floating Windows

* Treat the Main Window, Mini-Player, and Dynamic Pill as separate windowing scenarios with independently verified styles.

* Do not assume that layered-window transparency, DWM backdrops, WPF `AllowsTransparency`, and non-activation styles are all compatible when combined.

* A floating window may use a different rendering strategy from the main window when required for reliable click-through behavior.

* Document the trade-off between native backdrop effects and click-through behavior rather than promising both without testing.

## 6.4 Animated Starfield and Cover-Art Blend

* Available in Transparent Mode, Dark Mode, and Recitation & Focus Mode; the user can disable it globally or per theme.

* Use lightweight, preallocated visual data and restrained parallax/twinkle effects.

* Prefer retained-mode WPF drawing resources and GPU-composited transforms where they are effective.

* `DrawingVisual`, `DrawingContext`, and `WriteableBitmap` may be used after profiling; avoid updating a full-size bitmap every frame without evidence that it meets the performance budget.

* An HLSL/pixel-shader approach is optional and must have a fallback.

* Target up to 60 FPS on capable systems and provide a Low-Power 30 FPS mode. The UI must remain smooth and usable at lower frame rates.

* Blend current cover art into the backdrop using a soft vignette/blur scrim and a cached accent color.

* If there is no cover art, display a minimalist original geometric/waveform emblem.

## 6.5 Ambient Glow and Audio-Reactive Halo

* Optional ambient glow around cover art and the progress bar.

* Drive the effect from a low-cost, safely sampled RMS/bass-energy value; do not read or modify audio buffers unsafely from the UI thread.

* Use smoothed values to avoid jitter.

* Do not let visualization processing block audio playback.

* Disable or suspend audio-reactive rendering when the relevant window is hidden, minimized, or the effect is disabled.

## 6.6 Animation Rules

Use subtle, consistent easing and GPU-friendly composited properties where available:

* `Opacity`.

* `RenderTransform` scale and translation.

* Other properties only after confirming they do not force expensive layout or bitmap recreation.

Required animations:

* Launch: scale from approximately 0.92 to 1.0, subtle upward movement, opacity fade, staggered cover-art/control reveal, approximately 280–350 ms.

* Close/hide: reverse fade/glide or minimize-to-tray transition; do not delay shutdown indefinitely.

* Full Player ↔ Mini-Player ↔ Dynamic Pill morph.

* Track-change cover-art transition.

* Play/Pause icon morph.

* Mini-Queue Drawer slide-in/out.

* Hover-reveal controls in floating modes.

Use a **Reduce Motion** setting that disables or shortens nonessential animations.

## 6.7 Rendering Lifecycle and WPF Performance

* Treat hardware acceleration as best-effort: WPF may use software rendering depending on hardware, drivers, remote desktop, and system conditions.

* Detect/report rendering tier where useful and keep a usable fallback.

* Suspend application-owned animation/update loops when a window is hidden or minimized.

* Use best-effort occlusion detection only where it is reliable; do not add expensive continuous polling to determine whether a window is covered.

* Resume animations only when visible and enabled.

* Do not continuously render at 60 FPS when nothing is moving.

* Avoid unnecessary layout invalidation, large visual trees, repeated bitmap decoding, and per-frame object creation.

* Do not claim that every WPF operation is GPU accelerated.

# 7. Brand Identity and Application Icon

* Create an original, clean vector logo for Samaia, such as a minimalist star/crescent combined with a refined sound wave.

* Implement the primary logo as a reusable XAML `Path` or vector resource.

* Generate a crisp multi-resolution `.ico` for the executable, taskbar, window icon, and system tray.

* Ensure good legibility at small sizes and in both light and dark contexts.

* Do not use copyrighted third-party artwork as the application logo.

* Keep source vector assets in the repository.

# 8. Main Player UI and User Experience

## 8.1 Main Window

The Main Window must provide:

* Cover art or fallback emblem.

* Track title and artist/reciter/author metadata.

* Album or source information where available.

* Playback timeline, elapsed time, and duration.

* Previous, Play/Pause, Next, and Stop where appropriate.

* Volume and mute controls.

* Output device selection.

* Playback speed controls.

* Access to EQ, queue, library, lyrics, bookmarks, sleep timer, and settings.

* Clear visual feedback for loading, scanning, exporting, device errors, and unsupported files.

Keep the initial view visually focused and avoid overcrowding. Advanced controls may live in drawers, popovers, or secondary panels.

## 8.2 Mini-Queue Drawer

* Sliding side drawer with the current queue.

* Show current track, upcoming items, and playback state.

* Support reorder, remove, play-now, and clear actions.

* Keep queue operations responsive for large queues.

## 8.3 Library and Playlists

* Folder-tree or folder-source navigation.

* Track/album/artist/reciter browsing where metadata allows.

* Instant local search over indexed metadata.

* Playlists and queue management.

* Drag-and-drop audio files and folders.

* Context actions to reveal a file in Explorer and remove it from the Samaia library without deleting the original file.

* Virtualized list controls with recycling enabled and verified.

## 8.4 Bilingual UI and RTL/LTR

* Fully support Arabic (RTL) and English (LTR).

* Switch languages live from Settings wherever practical.

* Use correct `FlowDirection` and alignment behavior per view/control.

* Handle mixed Arabic/Latin strings, numbers, file paths, timestamps, and metadata.

* Do not reverse strings manually to simulate RTL.

* Validate icon placement, progress direction, navigation, menus, tooltips, and keyboard behavior in both languages.

* Bundle licensed fonts locally. Suggested choices include Cairo or IBM Plex Sans Arabic with a suitable Latin pairing, subject to license verification.

* Include the font license files and attribution where required.

* Never depend on a font downloaded at runtime or on a font being preinstalled on Windows.

# 9. Floating Player Modes and Gaming-Friendly Behavior

Build two compact floating modes as separate windowing experiences.

## 9.1 Mode A — Floating Glass Card (Mini-Player)

* Approximate default size: 340 × 170 device-independent pixels, with Compact and Medium presets and sensible resizing limits.

* Frameless rounded card.

* Full-bleed cover art with a restrained blur/vignette, optional mini-starfield layer, and dynamic accent color.

* At rest: show artwork, short title/reciter text, and a thin accent progress bar.

* On hover: reveal Previous, Play/Pause, Next, expand-to-full, monitor/pin, and close controls.

* Use a clear hit-test model so hidden controls do not intercept clicks unexpectedly.

* Mouse-wheel over the card adjusts volume and shows a subtle OSD indicator; provide a setting to disable this behavior.

## 9.2 Mode B — Dynamic Pill / Floating Island (الجزيرة العائمة)

* Approximate collapsed size: 220 × 38 device-independent pixels.

* Position at top-center or another selected screen edge.

* Collapsed state: tiny cover thumbnail, scrolling or marquee title, and subtle audio pulse/mini-wave.

* Hover state: expand smoothly to reveal Play/Pause, Previous, Next, and a quick scrub control.

* Collapse smoothly on mouse leave after a short configurable grace period.

* Ensure the pill does not repeatedly steal focus or flicker when the pointer crosses its bounds.

## 9.3 Multi-Monitor and DPI Requirements

* Configure Per-Monitor DPI Awareness V2 using an appropriate application manifest/configuration strategy.

* Use native monitor enumeration such as `EnumDisplayMonitors`, `MonitorFromWindow`, and `GetMonitorInfo` where appropriate.

* Handle `WM_DPICHANGED` and `WM_DISPLAYCHANGE` correctly.

* Store monitor identity using a robust identifier where possible, along with last-known bounds/placement. Do not rely only on an unstable monitor index.

* On startup and after display changes, validate saved coordinates against connected monitor work areas.

* If the saved monitor is disconnected or the resolution/layout changes, relocate the window to a sensible corner on a connected monitor, normally the primary display.

* Provide a Monitor Picker.

* Support corner/edge docking presets: Bottom-Right, Bottom-Left, Top-Right, Top-Left, and Top-Center.

* Allow configurable margin/padding.

* Support magnetic edge snapping when dragging.

* Verify positioning under mixed-DPI arrangements, negative virtual-screen coordinates, portrait displays, and taskbar/work-area changes.

## 9.4 Always-on-Top and Focus Behavior

* Provide an Always on Top option.

* Use non-activating window behavior where appropriate, such as `WS_EX_NOACTIVATE` and `ShowActivated="False"`, after verifying keyboard and mouse behavior.

* Support borderless/windowed games as a target scenario.

* Do not promise reliable visibility over exclusive-fullscreen games; document the Windows/game limitation.

* Do not steal keyboard focus when the user interacts with a game or another foreground application.

## 9.5 Ghost / Click-Through Mode

* Provide a toggleable mode, with a customizable global hotkey and a default such as `Ctrl+Alt+G` if it is not already in use.

* In Ghost Mode, pointer input should pass through the overlay to the application underneath, while the user can still exit Ghost Mode through the registered global hotkey.

* Explicitly test the selected implementation on the actual WPF window styles used by the overlay.

* Do not assume `WS_EX_TRANSPARENT` alone provides reliable click-through for every non-layered WPF window. Its behavior depends on the window/composition style.

* During Milestone 0, build a dedicated proof of concept comparing appropriate approaches, including a separately layered overlay when necessary and/or verified hit-test handling.

* A layered overlay may have different backdrop/blur capabilities from a native DWM-backed window. Choose a reliable trade-off and document it.

* When Ghost Mode is off, normal hover and control interaction must work again without recreating the entire application.

* Show a clear visual state when Ghost Mode is enabled.

## 9.6 Global Media Hotkeys

Provide customizable global hotkeys for:

* Play/Pause.

* Next/Previous.

* Volume Up/Down.

* Cycle Full Player / Mini-Player / Dynamic Pill.

* Toggle Ghost Mode.

* Optional seek backward/forward.

Handle registration conflicts and permissions/errors gracefully. Unregister hotkeys on shutdown and avoid swallowing keys when registration fails.

# 10. Additional Playback and Convenience Features

## 10.1 Sleep Timer

* Presets: 15, 30, 45, and 60 minutes, plus End of Track.

* Allow cancellation and show remaining time.

* Apply a controlled fade-out at the end where appropriate.

* Persist or reset timer state according to a clearly documented policy after restart.

## 10.2 Playback History

* Keep a local playback history with date/time, file identity, and last known position.

* Provide clear history management and a setting to disable history.

* Do not collect or transmit usage data.

## 10.3 Windows System Media Transport Controls (SMTC)

* Integrate Windows SMTC for system media keys and supported Windows media surfaces.

* Publish title/artist/artwork and playback state where supported.

* Handle commands from Windows and synchronize state with the internal audio engine.

* Test behavior when multiple media applications are open.

## 10.4 System Tray

* Provide tray icon and a context menu for Show/Hide, Play/Pause, Next, Previous, Mini-Player, Dynamic Pill, and Exit.

* Support minimize-to-tray as an explicit setting.

* On exit, stop playback or follow the user's configured close behavior; never leave hidden audio running unexpectedly without clear user control.

## 10.5 File Associations and Explorer Activation

* Register Samaia as an available per-user handler for supported audio extensions without requiring administrator privileges.

* Do not attempt to silently or programmatically override Windows' chosen default-app settings.

* Provide a button that opens Windows Default Apps settings so the user can explicitly choose Samaia.

* Handle file activation when the user opens an audio file from Explorer.

* Pass the requested file paths to the existing process through the single-instance IPC channel and bring the relevant player view forward safely.

* Validate incoming paths and handle multiple files in one activation.

# 11. Single Instance, IPC, Privacy, and Error Handling

## 11.1 Single-Instance Enforcement

* Enforce one interactive Samaia instance per intended user/session scope.

* Use a Named Pipe or another authenticated local IPC mechanism to forward launch arguments/file paths to the running instance.

* Define the pipe name deterministically and prevent arbitrary cross-user access.

* Apply appropriate Windows ACLs to restrict access to the current user/session as required.

* Validate message size, input encoding, command type, and every received file path.

* Avoid trusting IPC payloads as executable commands.

* Ensure the second process exits cleanly after a successful handoff.

* Handle a stale pipe, startup race, crashed primary instance, and multiple file paths.

## 11.2 Offline and Privacy Integrity

* No telemetry, analytics, crash uploads, cloud sync, online metadata lookup, online lyrics, external API calls, or internet requirement.

* Do not make network requests during startup or playback.

* All fonts, assets, and required native dependencies must be local.

* Settings and user data remain under `%LocalAppData%\Samaia\` unless the user explicitly chooses another location for media/export files.

* Make local log retention configurable or bounded.

* Never include sensitive metadata or full file paths in user-visible diagnostic reports unless needed and explicitly shown to the user.

## 11.3 Logging and Error UX

* Write local logs with rotation and retention limits.

* Log actionable technical context without flooding the disk.

* Never synchronously write logs from the audio callback.

* Present human-readable errors and keep detailed technical information in the local log.

* Distinguish missing codec, corrupt file, unavailable output device, permission denied, database error, and unsupported feature.

* Do not crash the whole player because one file or one artwork image is corrupt.

## 11.4 Recovery

* Recover the last safe playback state after an application restart or crash, subject to file availability and user settings.

* Use atomic or transactional persistence where appropriate.

* Do not automatically resume audio after a crash unless the user has enabled that behavior.

* If a saved library path is missing, retain the user's library records and clearly mark the source as unavailable rather than deleting data.

# 12. Packaging, Publishing, and Offline Deployment

## 12.1 User-Level Installation and Data

* Run as a standard user.

* Do not require Administrator/UAC for normal operation, user settings, library indexing, or file association registration as an available handler.

* Store writable application data under `%LocalAppData%\Samaia\`.

* Keep logs, database, artwork cache, settings, and temporary export state in predictable subfolders.

## 12.2 Publish Configuration

* Provide a self-contained Windows x64 publish profile.

* Use `PublishSingleFile=true` and `SelfContained=true` where compatible with selected dependencies.

* Use `IncludeNativeLibrariesForSelfExtract=true` only when required by native dependencies and verify extraction paths/permissions in a clean user profile.

* Do not assume that a single-file publish means every native library is embedded without runtime extraction.

* Start with trimming disabled unless every WPF, reflection-based, COM, and native dependency has been verified under trimming. Enable trimming only after publish and runtime tests pass.

* Treat ReadyToRun and Native AOT as optional experiments, not baseline requirements. Do not enable them unless all WPF and native interop paths are verified.

* Include all required fonts, icons, and assets locally.

## 12.3 Clean-Machine Offline Verification

Test the published app on a clean Windows machine/VM or clean user profile with no development tools and no internet connection:

* Application launches and exits.

* All advertised codecs work where the bundled/OS decoder strategy says they should.

* Optional encoders are detected correctly.

* Fonts and icons render correctly.

* SQLite creates and migrates its database.

* IPC and file activation work.

* System tray and SMTC behave correctly.

* Floating modes and DPI positioning work.

* No hidden network dependency or first-run download is required.

# 13. Performance Budgets and Measurement Rules

These are targets, not excuses to sacrifice audio correctness, data integrity, or stability. Measure on a documented reference machine and record the Windows build, CPU, RAM, GPU, display resolution, and power mode.

## 13.1 Target Budgets

* Target steady-state memory below **75 MB** for a minimal active-playback scenario on the reference machine.

* Record both **Private Bytes** and **Working Set**; do not report one as the other.

* Also report memory with a large library, artwork loaded, and floating visuals enabled. If the 75 MB target is not realistic for a tested scenario, report measured data and the cause rather than hiding it.

* Target average process CPU below **2%** during audio-only playback on the reference machine, measured over a documented interval.

* Target idle/minimized process CPU below **0.5%** after settling, excluding brief OS/maintenance activity.

* Keep visual frame rate capped at 60 FPS, with a 30 FPS Low-Power option.

* Aim for zero application-owned managed allocations in critical per-frame rendering code and real-time DSP callbacks; measure this rather than promising zero allocations across the entire WPF/.NET runtime.

* Do not perform unnecessary rendering or polling while idle/minimized.

## 13.2 Measurement Protocol

For each performance report, document:

* Machine specifications and Windows build.

* Build configuration and publish mode.

* Warm-up time and measurement duration.

* Playback format, sample rate, channel count, and selected output mode.

* Theme, Starfield, Glow, and overlay state.

* Private Bytes, Working Set, average CPU, peak CPU, and managed allocation observations.

* Whether the window is visible, minimized, or covered.

* Any audio underruns, glitches, or UI responsiveness issues.

Measure separately:

1. Idle, visible.

2. Idle, minimized/hidden.

3. Audio playback with visual effects disabled.

4. Audio playback with Starfield enabled.

5. Audio playback with Glow enabled.

6. Large library scan.

7. Large artwork/queue browsing.

8. Mini-Player and Dynamic Pill active.

Do not optimize solely against a single synthetic benchmark. Verify real user scenarios.

# 14. Milestones and Acceptance Gates

## Milestone 0 — Technical Feasibility and Risk Reduction

**No full product implementation yet.** Keep Milestone 0 lightweight by running these checks inside reusable test projects or a minimal shared verification harness so proven code carries directly into Milestone 1 without throwaway boilerplate.

Required investigations and proof-of-concepts:

 1. Decode and play representative local samples for MP3, FLAC, WAV, AAC, M4A, Ogg Vorbis, Ogg Opus, and WMA using the proposed offline decoder plan.

 2. Verify WASAPI Shared Mode, optional Exclusive Mode feasibility, device enumeration, and device removal/reconnection.

 3. Prove or disprove the selected approach for pitch-preserving time-stretching from 0.5x to 2.5x.

 4. Test gapless transitions, crossfade, micro-fades, and A–B loop behavior with real audio samples.

 5. Test WAV and MP3 clip export, including runtime encoder availability detection.

 6. Test the main WPF WindowChrome/DWM strategy on supported Windows builds, with an application-rendered fallback.

 7. Test a separate floating overlay and Ghost/Click-Through approach. Document any trade-off between layered windows, native backdrops, and non-activation.

 8. Test Per-Monitor DPI V2 placement across mixed-DPI monitors and monitor disconnection/reconnection.

 9. Verify the proposed publish strategy with all native dependencies while offline.

10. Audit package and font licenses.

**Milestone 0 acceptance:** deliver a concise feasibility report, tested dependency list, identified limitations, architecture decision record, and revised implementation plan. Do not claim any untested capability is supported. Obtain approval before Milestone 1.

## Milestone 1 — Foundation, Core Audio, and Persistence

Implement:

* Solution and project structure.

* MVVM foundation and dependency composition.

* Core domain models and interfaces.

* Audio decoder abstraction and verified decoder adapters.

* Basic WASAPI playback: Play, Pause, Stop, Next, Previous, Seek, Volume.

* Audio device enumeration and device-change recovery.

* Tag metadata reading and asynchronous cancellable library scanner.

* SQLite persistence, schema migrations, settings, and playback position storage.

* Single-instance IPC with appropriate access controls.

* Minimal functional UI for proving playback and library operations.

**Milestone 1 acceptance:** all supported format fixtures pass decoder tests, basic playback controls work, scanner can be cancelled, database persists/reopens, second-instance file handoff works, and `dotnet build`/`dotnet test` pass.

## Milestone 2 — Advanced Audio and Main Player Experience

Implement:

* Gapless playback and explicit Crossfade policy.

* Micro-fades.

* Pitch-preserving speed control.

* A–B Loop.

* WAV/MP3 clip export with encoder capability checks.

* 10-band EQ and optional normalization.

* LRC parser and synchronized lyrics.

* Resume, history, and manual bookmarks.

* Sleep timer.

* Main player UI, library browsing, search, playlists, and queue.

* Arabic/English switching and RTL/LTR layout.

**Milestone 2 acceptance:** audio integration tests and manual listening tests pass; A–B export boundaries are verified; LRC timing/Arabic display is validated; library/queue virtualization is verified; no blocking work occurs on the UI or audio thread; build and tests pass.

## Milestone 3 — Visual Identity, DWM, Floating Modes, and Gaming Features

Implement:

* Brand logo, vector assets, and application icon.

* Dark, Light, Transparent/Glass, and Recitation & Focus themes.

* Native DWM support on compatible Windows builds and app-rendered fallback elsewhere.

* Launch/close/track-change animations.

* Starfield, cover-art blend, accent extraction, and Ambient Glow.

* Reduce Motion and Low-Power rendering settings.

* Floating Glass Card Mini-Player.

* Dynamic Pill / Floating Island.

* Multi-monitor picker, docking, snapping, and off-screen recovery.

* Always-on-top/non-activating behavior.

* Ghost/Click-Through mode based on the approved and tested implementation.

* Global hotkeys and single-line lyrics overlay.

**Milestone 3 acceptance:** verify all modes on supported Windows builds, test mixed-DPI monitors and display changes, prove Ghost Mode with an underlying application, confirm hidden/minimized rendering suspension, and pass build/tests.

## Milestone 4 — Windows Integration, Packaging, and Release Hardening

Implement:

* Windows SMTC integration.

* System tray and minimize-to-tray behavior.

* Per-user file-handler registration and Windows Default Apps settings link.

* Bundled licensed fonts and all local assets.

* Self-contained single-file x64 publish profile as verified.

* Database migration/recovery checks.

* Crash recovery behavior.

* Logging and error UX polish.

* Full performance, memory, CPU, DPI, RTL/LTR, accessibility, and offline audits.

**Milestone 4 acceptance:** final `dotnet restore`, `dotnet build`, and `dotnet test` pass; published app launches and functions offline on a clean machine/profile; every advertised feature has a verification result; known limitations are documented; final publish artifacts and setup instructions are delivered.

# 15. Testing Strategy and Definition of Done

## 15.1 Automated Tests

Create automated tests for at least:

* LRC timestamps, offsets, multiple timestamps, malformed lines, BOM, and Arabic text.

* Database repository behavior and schema migrations.

* Resume-position validation.

* Playlist and queue operations.

* Audio decoder selection and unsupported/corrupt-file handling.

* A–B point validation and clip-duration calculations.

* File path validation and IPC message parsing.

* Monitor placement calculations, bounds clamping, and disconnected-monitor fallback where testable without physical hardware.

* Settings serialization and defaults.

## 15.2 Manual and Integration Tests

Maintain a repeatable checklist for:

* Real-file playback for each advertised codec.

* Seek accuracy and device-change recovery.

* Gapless, Crossfade, micro-fades, speed changes, and A–B loop listening tests.

* Exported clip accuracy and encoder unavailability.

* Arabic and English layouts at common DPI scales.

* Main window and overlay resizing, minimize/restore, and theme switching.

* Mixed-DPI multi-monitor positioning and disconnection.

* Ghost Mode pass-through and hotkey recovery.

* File activation from Windows Explorer.

* SMTC and tray behavior.

* Offline clean-machine publishing.

* Memory/CPU measurement protocol in Section 13.

## 15.3 Accessibility and Usability

* Keyboard navigation for core playback, library, queue, and settings actions.

* Visible keyboard focus indicators.

* Tooltips or accessible names for icon-only controls.

* Readable contrast in all themes.

* UI scaling at common Windows text/display scale settings.

* Reduce Motion option.

* Do not rely on color alone to communicate playback or error state.

## 15.4 Final Definition of Done

Samaia is complete only when:

 1. Every advertised feature is implemented and verified, or clearly marked as an explicitly approved limitation.

 2. The application launches and runs offline on the supported Windows environments.

 3. Audio playback is reliable and does not depend on the UI thread.

 4. File scanning and browsing remain responsive with large libraries.

 5. Arabic RTL and English LTR work correctly.

 6. Floating modes and monitor recovery behave as specified on tested configurations.

 7. Ghost Mode has been proven in a real pass-through test.

 8. Builds and automated tests pass with no unresolved project-owned warnings.

 9. Performance results are measured and documented rather than asserted.

10. Package/font/native dependency licenses and notices are included.

11. No placeholder controls, fake success states, telemetry, or online dependencies remain.

12. User data is preserved through ordinary updates and database migrations.

# 16. First Response Required From the Implementation Agent

When this prompt is first provided, **do not write code**. Respond only with:

1. A concise architecture proposal.

2. The proposed solution/folder structure.

3. The proposed stable NuGet packages and native dependencies, with reasons and license notes.

4. The audio decoder matrix for every required format (`MP3`, `FLAC`, `WAV`, `AAC / M4A`, `Ogg Vorbis`, `Ogg Opus`, `WMA`) presented as a table with columns: `Format | Decoder | Offline | Native Dependency | Seek/Notes`.

5. The DWM/main-window/floating-window strategy, including the Windows 10 fallback and Ghost Mode feasibility plan.

6. The IPC, SQLite, and multi-monitor plans.

7. The five milestones and their build/test gates.

8. The main risks and the Milestone 0 experiments that will resolve them.

9. Any decisions that genuinely require my input.

Then stop and wait for my explicit approval before coding.