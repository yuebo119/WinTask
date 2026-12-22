<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="112" height="112" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>A fast, low-latency, low-memory task manager replacement for Windows</strong></p>
  <p>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
    <img src="https://img.shields.io/badge/.NET-11.0-512BD4" alt=".NET 11" />
    <img src="https://img.shields.io/badge/NativeAOT-single%20exe-2563EB" alt="NativeAOT" />
    <img src="https://img.shields.io/badge/AwAUI-0.3.3-0EA5E9" alt="AwAUI 0.3.3" />
    <img src="https://img.shields.io/badge/Windows-10%2022H2%20%7C%2011-0078D4" alt="Windows 10 22H2 | Windows 11" />
    <img src="https://img.shields.io/badge/License-MIT-22C55E" alt="MIT License" />
  </p>
  <p><a href="README.md">简体中文</a> | English</p>
</div>

> **0.1.0 release candidate (2026-12-22)**  
> Local features, 107 tests, the NativeAOT single-file build, performance gates and installer validation are complete. Public release awaits EV code signing and production update-channel configuration.  
> Per ADR-0014, the idle working-set gate (≤80 MB), 72 h soak and VM testing are skipped for 0.1.0.

WinTask reimplements Windows Task Manager with **C# 15 / .NET 11 NativeAOT + AwAUI (Shadcn)**: a self-rendered virtualized process table, live performance charts, a native tray hover card and system-level security boundaries, all shipped as a single `WinTask.exe`. Standard privileges by default, no service, no driver, offline by default, zero telemetry.

## Why WinTask

| | |
|---|---|
| **Fast and smooth** | Columnar SoA snapshots + pooled immutable leases + a `DrawingSurface` virtualized process table; 1000-row sort P95 **1.16 ms**, smooth scroll P95 **2.39 ms**, UI tick P95 **3.22–3.48 ms**. |
| **Native Windows feel** | Borderless `WS_POPUP` custom title bar, Win11 Mica (solid fallback on Win10), Snap Layouts hit regions, dynamic CPU tray icon and hover card, flat W-Pulse icon, responsive 960×600–1600×900 layouts. |
| **Complete process control** | Apps / tree / list views, 8 default columns, frozen name column, system summaries, semantic heatmaps, non-modal detail sheet, multi-select batch actions, context-menu matrix, end process tree, priority, efficiency mode, suspend/resume and run new task. |
| **Deep performance views** | CPU / memory / disk / network / multiple GPUs / battery / NPU; 60/120/300 s charts, per-core and NUMA CPU views, memory composition, GPU engines and VRAM, disk SMART and hardware details; mini charts on the left and text on the right of each resource row, with clean single-column scrolling on narrow windows. |
| **Secure and private by default** | Runs with standard privileges; per-action UAC Helper (named pipe + multi-factor caller validation); no service or driver; offline by default with zero telemetry; IFEO off by default with one-click restore; update manifests verified with ECDSA P-256, SHA-256 and Authenticode. |
| **Engineered to be verified** | C# 15 / .NET 11 NativeAOT single file; **107/107** tests, **26/26** golden screenshots, AOT smoke, dependency vulnerability audit and CI (gitleaks + build + format + tests + English scan + performance smoke). |

## Screenshots

<table>
  <tr>
    <td align="center"><img src="docs/screenshots/processes-light-1240x800.png" alt="Processes page" /><br/><sub>Processes · self-rendered virtualized table</sub></td>
    <td align="center"><img src="docs/screenshots/performance-cpu-1240x800.png" alt="Performance page" /><br/><sub>Performance · CPU overview</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/performance-gpu-960x600.png" alt="GPU page at 960×600" /><br/><sub>960×600 · GPU page</sub></td>
    <td align="center"><img src="docs/screenshots/processes-dark-1240x800.png" alt="Dark theme" /><br/><sub>Dark theme</sub></td>
  </tr>
</table>

More screenshots and notes: [docs/screenshots/README.md](docs/screenshots/README.md).

## Feature scope

| Page / capability | Current (0.1.0) | Later |
|---|---|---|
| Processes | Apps/tree/list views, 8 columns, header summaries, heatmaps, sort/search, column resize, detail sheet, multi-select batch actions, context menus | 0.2.0 full column management and drag reorder |
| Performance | CPU/memory/disk/network/GPU/battery/NPU, overview/detail, two draggable splitters, hardware/battery details, SMART | Continuous improvements |
| Shell & personalization | Centered command palette (`Ctrl+K`), app menu / classic menu, 7 settings categories, tray/hotkey, Chinese/English, light/dark/high-contrast themes | 0.2.0 desktop/taskbar monitors |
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

## Architecture

- **One exe, multiple modes**: `WinTask.exe` hosts the GUI plus `--elevated-helper`, `--launcher`, `--cli` and `--updater`.
- **Unidirectional data flow**: full snapshots as the skeleton + ETW increments + on-demand metadata; layered `Domain → Engine → Windows/Storage → UI → Desktop`, with no direct P/Invoke in UI.
- **High-performance data path**: columnar SoA snapshots + pooled immutable leases; 5 s background / 1 s foreground sampling; PDH, DXGI, standard IOCTLs, ETW, SMBIOS and battery class APIs.
- **Modern rendering**: AwAUI 0.3.3 + Shadcn + Tailwind v4 + Lucide; self-rendered `ProcessTable` and SVG area/mini charts.
- **AOT first**: no runtime reflection, `dynamic`, EF Core or WMI; locked restore, zero AOT/trim warnings and a NativeAOT single-file publish.

## Verification and metrics

| Item | Result |
|---|---|
| Tests | **107/107 passed** (Domain 15 · Engine/Storage 41 · UI Headless 24 · Windows integration 27) |
| Visual regression | **26/26** golden screenshots pixel-exact (0 tolerance) + English UI scan passed |
| Startup | Cold start (simulated cold file cache) P95 **118.06 ms** (software) / **125.86 ms** (D3D11); warm start P95 **75.2 ms** |
| Interaction | UI tick P95 **3.22–3.48 ms**; 1000-row sort **1.16 ms**, smooth scroll **2.39 ms**, long jump **12.20 ms** |
| Artifacts | NativeAOT `WinTask.exe` **17,800,192 bytes (16.98 MiB)**; NSIS 5,923,578 bytes; portable ZIP 7,672,836 bytes |
| Known boundaries | 0.1.0 skips idle working set / 72 h soak / VM testing per ADR-0014; EV signing and production update URL/public key await external resources |

Full data, historical baselines and open items: [docs/wintask-0.1.0-verification.md](docs/wintask-0.1.0-verification.md).

## Documentation

| Document | Contents |
|---|---|
| [docs/README.md](docs/README.md) | Full documentation index |
| [Architecture](docs/wintask-architecture-design.md) | Data flow and Q1–Q14 decisions |
| [UI/UX spec](docs/wintask-ui-ux-spec.md) | Shell, pages, interactions, accessibility |
| [Layout & drag spec](docs/wintask-layout-and-drag-spec.md) | Windowing, 960–1600 breakpoints, splitters/columns |
| [Metrics spec](docs/wintask-metrics-spec.md) | CPU/memory/GPU/disk/network/power definitions and missing-value semantics |
| [Security & IPC](docs/wintask-security-ipc-design.md) | UAC Helper, IFEO, update verification, log redaction |
| [0.1.0 verification](docs/wintask-0.1.0-verification.md) | Tests, performance, admin end-to-end and release delivery |
| [0.1.0 release notes](docs/release-notes-0.1.0.md) | Features, install/uninstall and known limitations |
| [ADR index](docs/adr/README.md) | Architecture decision records (ADR-0001–0017) |
| [Prototype](prototype/README.md) / [Brand assets](assets/branding/README.md) | HTML prototype and flat W-Pulse icon system |

## Community

- Bugs and feature requests: [GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- Security issues: do not open a public issue; report privately per [SECURITY.md](SECURITY.md)
- Contributing: see [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md)

## Contributing and license

Issues and PRs are welcome. Run tests and format checks locally before submitting; security-boundary changes must update docs and tests together.

[MIT](LICENSE) © 2026 WinTask contributors
