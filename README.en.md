<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="104" height="104" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>A fast, native task manager and lightweight diagnostics console for Windows</strong></p>
  <p>Native performance · Single file · Standard privileges · No service or driver · Offline by default · Zero telemetry</p>
  <p>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg?branch=main&style=flat-square" alt="CI" /></a>
    <img src="https://img.shields.io/badge/.NET-11.0-512BD4?style=flat-square" alt=".NET 11" />
    <img src="https://img.shields.io/badge/NativeAOT-single%20exe-2563EB?style=flat-square" alt="NativeAOT" />
    <img src="https://img.shields.io/badge/AwAUI-0.3.3-0EA5E9?style=flat-square" alt="AwAUI 0.3.3" />
    <img src="https://img.shields.io/badge/Windows-10%2022H2%20%7C%2011-0078D4?style=flat-square" alt="Windows 10 22H2 | Windows 11" />
    <img src="https://img.shields.io/badge/License-MIT-22C55E?style=flat-square" alt="MIT License" />
  </p>
  <p><a href="README.md">简体中文</a> · <strong>English</strong></p>
</div>

> **0.1.0 release candidate**
> Local features, 108 tests, the NativeAOT single-file build, performance gates and installer validation are complete. Public release awaits EV code signing and production update-channel configuration. Per ADR-0014, 0.1.0 skips the idle working-set gate, 72 h soak and VM testing.

WinTask rebuilds Windows Task Manager with **C# 15 / .NET 11 NativeAOT + AwAUI**: one `WinTask.exe` of about **17.8 MB** that starts fast, scrolls smoothly, reports honest numbers and stays out of the system's way by default.

## Why WinTask

| | |
|---|---|
| **Fast and steady** | Columnar SoA snapshots + pooled immutable leases + a self-rendered virtualized process table. Cold start P95 **118 ms**, warm start **75 ms**; 1000-row sort **1.16 ms**, smooth scroll **2.39 ms**, UI tick **3.2–3.5 ms**. |
| **Native Windows feel** | Borderless custom title bar with transparent resize hit zones, Win11 Mica (solid fallback on Win10), Snap Layouts hit regions, responsive 960×600–1600×900 layouts; the app, installer and tray share one W-Pulse icon. |
| **Complete process and performance views** | Apps / tree / list views, 8 columns, frozen name column, header summaries, semantic heatmaps, detail sheet, multi-select batch actions and context menus; CPU, memory, disk, network, multiple GPUs, battery and NPU with per-core, NUMA, SMART, hardware details and draggable splitters. |
| **Secure and private by default** | Standard privileges with a per-action UAC Helper; no service or driver; offline by default with zero telemetry; IFEO off by default with one-click restore; update manifests verified with ECDSA P-256, SHA-256 and Authenticode. |
| **Honest and verifiable** | 0, N/A, estimated and stale values stay distinct; charts break on missing samples instead of interpolating; 108/108 tests, 28/28 golden screenshots, gitleaks, dependency vulnerability audit, AOT smoke and NSIS install/uninstall validation. |

## Screenshots

<p align="center">
  <a href="docs/screenshots/processes-light-1240x800.png"><img src="docs/screenshots/processes-light-1240x800.png" alt="Processes page: self-rendered virtualized table" width="49%" /></a>
  <a href="docs/screenshots/performance-cpu-1240x800.png"><img src="docs/screenshots/performance-cpu-1240x800.png" alt="Performance page: CPU overview and logical processors" width="49%" /></a>
</p>
<p align="center"><sub>Processes · apps / tree / list views and semantic heatmaps　　·　　Performance · CPU overview, logical processors and explainable stats</sub></p>

<p align="center">
  <a href="docs/screenshots/performance-gpu-1240x800.png"><img src="docs/screenshots/performance-gpu-1240x800.png" alt="Performance page: GPU engines and memory" width="49%" /></a>
  <a href="docs/screenshots/processes-dark-1240x800.png"><img src="docs/screenshots/processes-dark-1240x800.png" alt="Processes page in dark theme" width="49%" /></a>
</p>
<p align="center"><sub>Performance · GPU engines, memory and hardware details　　·　　Dark theme · the same clear information hierarchy</sub></p>

<p align="center"><sub>Screenshots use deterministic synthetic data and contain no local machine information; more sizes and states in <a href="docs/screenshots/README.md">screenshots</a>.</sub></p>

## Core capabilities

| Area | Details |
|---|---|
| **Process management** | Apps / tree / list views; 8 default columns, frozen name column, column resizing, header summaries, semantic heatmaps, sorting and search; detail sheet, multi-select batch actions, context-menu matrix, end process tree, priority, efficiency mode, suspend/resume and run new task; hard protection for critical system processes. |
| **Performance views** | CPU, memory, disk, network, multiple GPUs, battery and NPU; 60/120/300 s charts; logical processors and NUMA; GPU engines and VRAM; disk SMART; battery dual charts; mini chart on the left and text on the right of each resource row, single-column scrolling without overlap on narrow windows. |
| **Shell and personalization** | Centered command palette (`Ctrl+K`), app menu / classic menu, 7 settings categories, tray icon and hover card, global hotkey `Ctrl+Alt+Esc`, Chinese/English UI, light/dark/high-contrast themes and two draggable splitters. |
| **Secure by default** | Standard privileges; per-action `--elevated-helper` (named pipe + multi-factor caller validation + command allowlist + one-time nonce); no service or driver; offline by default with zero telemetry; reversible IFEO; manual update verification. |
| **Engineering quality** | C# 15 / .NET 11 NativeAOT single file; no runtime reflection, `dynamic`, EF Core or WMI; locked restore, zero AOT/trim warnings; SBOM, SHA-256 and reproducible packaging scripts; the in-app About page embeds the full MIT license and third-party notices. |

## Scope

| Area | 0.1.0 (current release candidate) | Later |
|---|---|---|
| Processes | Three views, 8 columns, summaries, heatmaps, sort/search, detail sheet, multi-select batch actions, context menus | 0.2.0 full column management and drag reorder |
| Performance | 7 resource types, overview/detail, two splitters, hardware/battery details, SMART | Continuous improvements |
| Shell | Command palette, menus, 7 settings categories, tray/hotkey, Chinese/English, three themes | 0.2.0 desktop/taskbar monitors |
| Services / Startup / Connections | Placeholder pages (marked 0.2.0) | 0.2.0 |
| History | Placeholder page (marked 0.3.0) | 0.3.0 |

## Quick start

### Use a release build

- **Portable**: unzip `wintask-0.1.0-win-x64-portable.zip` and run `WinTask.exe`; no installation or administrator rights required.
- **Installer**: run `WinTask-0.1.0-setup.exe` (NSIS); installs to `%ProgramFiles%\WinTask` with Start Menu shortcuts and an uninstaller.
- See [Releases](https://github.com/yuebo119/WinTask/releases). The 0.1.0 build is a release candidate: binaries are unsigned until EV signing, and the production update channel is not configured yet.

### Build from source

Requirements: Windows 10 22H2 x64 (19045) or Windows 11 23H2+, .NET SDK 11.0.101 (pinned in `global.json`); NSIS 3.11 is additionally required for the installer.

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

Full release packaging (portable ZIP, NSIS, SBOM, notices, SHA-256; optional EV signing and update-channel injection):

```powershell
powershell -ExecutionPolicy Bypass -File scripts/release.ps1 -Publish -NsisPath "C:\Program Files (x86)\NSIS\makensis.exe"
```

## Verification and metrics

| Item | Result |
|---|---|
| Tests | **108/108 passed** (Domain 15 · Engine/Storage 41 · UI Headless 25 · Windows integration 27) |
| Visual regression | **28/28** golden screenshots pixel-exact (0 tolerance) + English UI scan passed |
| Startup | Cold start P95 **118.06 ms** (software) / **125.86 ms** (D3D11); warm start P95 **75.2 ms** |
| Interaction | UI tick P95 **3.22–3.48 ms**; 1000-row sort **1.16 ms**, smooth scroll **2.39 ms**, long jump **12.20 ms** |
| Artifacts | NativeAOT `WinTask.exe` **17,846,272 bytes (17.02 MiB)**; NSIS 5,933,456 bytes; portable ZIP 7,689,086 bytes |
| Known boundaries | 0.1.0 skips idle working set / 72 h soak / VM testing per ADR-0014; EV signing and production update URL/public key await external resources |

Full data, historical baselines and open items: [0.1.0 verification](docs/wintask-0.1.0-verification.md).

## Architecture

- **One exe, multiple modes**: `WinTask.exe` hosts the GUI plus `--elevated-helper`, `--launcher`, `--cli` and `--updater`.
- **Unidirectional data flow**: `Domain → Engine → Windows/Storage → UI → Desktop`; full snapshots as the skeleton + ETW increments + on-demand metadata; no direct P/Invoke in UI.
- **High-performance data path**: columnar SoA snapshots + pooled immutable leases; 1 s foreground / 5 s background sampling; NT APIs, ETW, PDH, DXGI, SMBIOS and battery class APIs; SQLite WAL history (0.3.0).
- **Modern rendering**: AwAUI 0.3.3 + Shadcn + Tailwind v4 + Lucide; DOM header + native scrolling + `DrawingSurface` self-rendered process table, SVG area and mini charts.

## Documentation

| Document | Contents |
|---|---|
| [docs/README.md](docs/README.md) | Full documentation index |
| [Architecture](docs/wintask-architecture-design.md) | Data flow, layers and Q1–Q14 decisions |
| [UI/UX spec](docs/wintask-ui-ux-spec.md) | Shell, pages, interactions and accessibility |
| [Layout & drag spec](docs/wintask-layout-and-drag-spec.md) | Windowing, breakpoints, splitters and columns |
| [Metrics spec](docs/wintask-metrics-spec.md) | Metric definitions, units and missing-value semantics |
| [0.1.0 verification](docs/wintask-0.1.0-verification.md) / [Release notes](docs/release-notes-0.1.0.md) | Tests, performance, delivery and known limitations |
| [ADR](docs/adr/README.md) | Architecture decision records (0001–0017) |
| [Brand assets](assets/branding/README.md) / [Prototype](prototype/README.md) | W-Pulse icon system and HTML prototype |

## Community and contributing

- Bugs and feature requests: [GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- Security issues: do not open a public issue; report privately per [SECURITY.md](SECURITY.md)
- Contributing: see [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md)

## License

[MIT](LICENSE) © 2026 WinTask contributors

Third-party component notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
