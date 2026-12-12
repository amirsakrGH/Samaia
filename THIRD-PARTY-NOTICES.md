# Third-Party Notices

Samaia ships the following third-party components. Versions are pinned in `Directory.Packages.props`.
No component performs network access in Samaia's usage.

| Component | Version | License | Use | Notes |
|---|---|---|---|---|
| NAudio (Core, Wasapi, WinMM, Midi) | 3.3.0 | MIT | WASAPI output, device notifications, WAV I/O, ACM MP3 frame decoding, MF MP3 encoding | © Mark Heath & contributors |
| NVorbis | 0.10.5 | MIT | Ogg Vorbis decoding | © Andrew Ward |
| Concentus | 2.2.3 | BSD-3-Clause (Opus license) | Opus decoding (managed; native libopus disabled) | © Xiph.Org Foundation, Skype Ltd, CSIRO, Microsoft, Jean-Marc Valin, Gregory Maxwell, Mark Borgerding, Timothy B. Terriberry, Logan Stromberg |
| SoundTouch.Net | 2.3.2 | **LGPL-2.1-or-later** | Pitch-preserving tempo | Shipped as a separate `SoundTouch.Net.dll` next to `Samaia.exe` (not bundled), so it can be replaced. Source: https://github.com/owoudenberg/soundtouch.net |
| TagLibSharp | 2.3.0 | **LGPL-2.1-only** | Metadata/artwork reading | Shipped as a separate `TagLibSharp.dll` (not bundled), replaceable. Source: https://github.com/mono/taglib-sharp |
| Microsoft.Data.Sqlite | 10.0.16 | MIT | SQLite access | © .NET Foundation |
| SQLitePCLRaw (bundle_e_sqlite3, core, provider, lib) | 2.1.14 | Apache-2.0 | SQLite native binding | Bundles `e_sqlite3.dll` built from SQLite (public domain) |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | MIT | Service composition | © .NET Foundation |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | MVVM helpers | © .NET Foundation |
| H.NotifyIcon.Wpf | 2.4.1 | MIT | System tray icon | © havendv |
| Serilog, Serilog.Sinks.File, Serilog.Sinks.Async | 4.4.2 / 8.0.0 / 2.2.0 | Apache-2.0 | Local rotating logs | © Serilog contributors |
| IBM Plex Sans Arabic (Regular, SemiBold, Bold) | 1.005 | SIL OFL-1.1 | UI font, embedded as a WPF resource | © 2017 IBM Corp., Reserved Font Name "Plex". License text: `src/Samaia.App/Assets/Fonts/OFL-IBM-Plex.txt`. Source: https://github.com/IBM/plex |
| .NET 10 runtime + WPF (self-contained) | 10.0 | MIT | Runtime | © .NET Foundation |

Test-only (not shipped): xunit.v3.mtp-v2 4.0.4 (Apache-2.0). Fixture generation only (not shipped): libsndfile via the
`soundfile` Python package (LGPL-2.1), used offline to create `tests/fixtures`.

Fonts live in `src/Samaia.App/Assets/Fonts/` next to their OFL license file; they are unmodified.

## LGPL compliance

Samaia uses the LGPL libraries unmodified and as separate dynamically loaded assemblies. Users may replace
`SoundTouch.Net.dll` or `TagLibSharp.dll` with compatible builds. The full LGPL-2.1 text is at
https://www.gnu.org/licenses/old-licenses/lgpl-2.1.txt and will be included in the release package.
