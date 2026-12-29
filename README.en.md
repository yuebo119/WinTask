<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="96" height="96" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>A faster, clearer, more honest Windows Task Manager.</strong></p>
  <p>See what is running, find out why your PC feels slow, and deal with it — in one small, responsive app.</p>
  <p>
    <a href="https://github.com/yuebo119/WinTask"><img src="assets/branding/wintask-badge.svg" alt="WinTask 0.4.0" /></a>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg?branch=main&style=flat-square" alt="CI" /></a>
    <a href="https://awaui.com"><img src="assets/branding/awaui-badge.svg" alt="AwAUI 0.3.25" /></a>
    <a href="https://github.com/yuebo119/WinTask/releases"><img src="https://img.shields.io/badge/release-0.4.0-2563EB?style=flat-square&logo=github&logoColor=white" alt="0.4.0" /></a>
    <a href="#download-and-run"><img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4?style=flat-square" alt="Windows 10 | 11" /></a>
  </p>
  <p>
    <a href="https://dotnet.microsoft.com/download/dotnet/11.0"><img src="https://img.shields.io/badge/.NET-11-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 11" /></a>
    <a href="https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-15"><img src="https://img.shields.io/badge/C%23-15-239120?style=flat-square" alt="C# 15" /></a>
    <a href="https://learn.microsoft.com/dotnet/core/deploying/native-aot/"><img src="https://img.shields.io/badge/NativeAOT-single%20file-334155?style=flat-square" alt="NativeAOT single file" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-22C55E?style=flat-square&logo=opensourceinitiative&logoColor=white" alt="MIT" /></a>
  </p>
  <p><a href="README.md">简体中文</a> · <strong>English</strong></p>
</div>

WinTask is a Windows Task Manager replacement written in C# 15 / .NET 11: a single ~31 MB `WinTask.exe` with no installer, standard privileges by default and zero telemetry, combining live processes, performance monitoring, local history, slowdown diagnosis and read-only automation in one fast tool.

> **Current version: 0.4.0 (release preparation completed 2026-12-29; not EV code-signed, ADR-0065).** Builds on 0.3.0 with unified row hover cards, natural-light graphite dark theme, Performance V18 and GPU parity, unified app grouping, a global search center, DrawingSurface charts and the software renderer default, GUI and NativeAOT memory optimization, and the default Apps view with unified list; see the [0.4.0 release notes](docs/release-notes-0.4.0.md).

## Screenshots

<p align="center">
  <a href="assets/readme/processes-light-1767x1205.png"><img src="assets/readme/processes-light-1767x1205.png" alt="Processes page: app-tree grouping, resource heatmaps and 32-bit badges" width="49%" /></a>
  <a href="assets/readme/performance-cpu-logical-1767x1205.png"><img src="assets/readme/performance-cpu-logical-1767x1205.png" alt="Performance page: logical processors with live utilization, clocks and overview statistics" width="49%" /></a>
</p>
<p align="center"><sub>Processes · apps / tree / list views, app grouping and resource heatmaps　　·　　Performance · live logical-processor utilization and clocks, overview statistics</sub></p>

## Highlights

- **Fast to start, fast to respond**: NativeAOT single-file build; warm start averages **120.6 ms** (P95 **125.4 ms**); 1,000-row sort P95 **1.11 ms**, smooth scroll P95 **1.59 ms**, far jump P95 **4.63 ms**; Performance CPU overview UI frame averages **3.83 ms** (600 processes / 300 s); UI tick P95 **0.04–0.07 ms**.
- **Understandable, root-cause oriented**: unified app grouping (Work Unit, MSIX package/AUMID, controlled process tree, normalized path), default Apps view + unified list, friendly main-process names and 32-bit badge, row hover cards; Why Slow rules, wait chain, signature/hash, process dumps, leak hints and startup impact.
- **Local history black box**: a single WAL SQLite database keeps 7 days (configurable 14/30 days, 2 GB cap) with background parallel loading, event timeline, top processes, replay, watch list and `.wtrace` export/read-only import.
- **Lean and restrained**: software renderer by default with DrawingSurface charts; real-history 10-minute memory reduced from ~260–270 MB working set to **162.9 MB** (~−38%); NativeAOT idle 60 s working set 144.3–145.7 MB / private 99.8–101.6 MB.
- **Secure and zero-telemetry by default**: standard privileges; admin actions request UAC per action and exit immediately; no background service, no kernel driver, offline by default (only the configurable update check contacts GitHub Releases); redacted logs.
- **Automation friendly**: read-only `--cli` with stable `schemaVersion=1` JSON and CSV/JSON/`.wtrace` export; optional read-only MCP interface over a same-user named pipe (off by default).

## Feature overview

| Area | Implemented capabilities |
|---|---|
| **Processes** | 29-column management (persisted visibility/order/width, header drag reorder, column resize, auto width); default Apps view + unified list (collapsed groups, section cascade, double-click tree/group folding); unified grouping by Work Unit/package identity/controlled tree/normalized path; localized friendly names, service-host names, browser/Electron child roles and real icons; 32-bit (WOW64) badge; row hover cards; details Sheet (signature/hash, wait chain, dump, leak hints, windows); efficiency mode, priority, affinity, CPU sets, suspend/resume, end process tree, window actions and picker, file occupancy query |
| **Performance** | Performance V18 (free scaling from 800×520, fluid resource sidebar, full-width stats, hover values); CPU (overall/logical/NUMA, live frequency), four-part memory composition, disk (activity/throughput/response/SMART), network (Wi-Fi PHY/SSID/signal/byte rates/IPv6), multi-GPU page (2×2 engine cards, multi/single engine, history charts, temperature/clocks), battery, read-only Bluetooth page; DrawingSurface dynamic charts with 60/120/300 s history |
| **Services / Startup / Connections** | Unified column sorting and virtualized lists, hover detail cards; service start/stop/restart/pause/resume, startup type, delete, go to process and hosted services; startup items enable/disable/delete with 0–120 s post-logon startup impact; IPv4/IPv6 TCP/UDP connections, app grouping with real icons, hide system connections, disconnect IPv4 TCP |
| **History** | 1 s in-memory buffer + 5 s batch writes; minute aggregation after 7 days (including per-minute Top 20); process lifecycle (ETW/snapshot diff, redacted command lines); CPU/memory/disk/GPU events and sampling gaps; History page 1h/24h/7d, background parallel loading, KPIs, trends, event timeline, top processes, diagnosis suggestions, replay and `.wtrace` export/import |
| **Diagnosis and automation** | 7 deterministic local Why Slow rules (20 ms budget), evidence jump and alert center; rules (wildcard priority/efficiency mode, rollback); leak hints; read-only CLI (`processes/performance/services/startup/history/diagnosis/version/export`); read-only MCP interface (off by default, 6 allowlisted tools) |
| **Settings and experience** | 13 settings categories (Appearance/Processes/Startup & background/Components/Refresh/Permissions/History/Cleanup/Alerts/Rules/Language/Updates/About) in one scroll page; Chinese/English, natural-light graphite light/dark/high-contrast, accent color, reduced motion; `Ctrl+K` global search center (pages/actions/settings/processes/services/startup/connections/history/rules); global hotkey, unified tray status card and custom context menu; title-bar version pill update flow; cleanup policy (startup/exit/periodic/manual, strict allowlist); single-file embedded SQLite native library verified on extraction |

## Measured performance and quality

| Metric | Measured | Target / notes |
|---|---|---|
| 1,000-row process sort | Avg 0.72 ms, P95 **1.11 ms**, max 3.18 ms | ≤100 ms |
| 1,000-row smooth scroll | P95 **1.59 ms**, max 2.01 ms | ≤16.7 ms |
| 1,000-row far jump | P95 **4.63 ms**, max 17.61 ms (single outlier) | ≤16.7 ms |
| Warm start (5 probe runs) | First 177.0 ms; next 4 avg **120.6 ms**, P95 **125.4 ms** | ≤150 ms |
| UI tick | P95 **0.04–0.07 ms** | ≤4 ms |
| Performance page UI frame (600 procs / 300 s, 5 runs + 1 warmup) | CPU overview avg 3.83 ms / P95 6.47 ms / 335 KB; 32-core logical page avg 8.39 ms / P95 8.53 ms / 734 KB | No structure/resource rebuild growth; formal gate uses the designated physical machine |
| History queries (hot frames / 7-day frames / 24 h top processes) | 0.015 ms / 10 ms / 17 ms | ≤10 / ≤100 / ≤100 ms |
| Idle memory (AOT 60 s, isolated data) | WS **144.3–145.7 MB**, private **99.8–101.6 MB**, PrivateWS **84.6–86.0 MB**; return from Performance WS 147.3 MB | Total WS **≤80 MB gate not met**; deviation accepted and recorded |
| Automated tests | All passed at 0.4.0 release preparation (0 failed, 0 skipped) | Per-project counts in the [verification record](docs/wintask-0.4.0-verification.md) |
| UI regression / English scan | 75 golden screenshots pixel-identical and UI English scan passed at 0.4.0 release preparation | 0 tolerance; counts in the verification record |
| Release artifact | NativeAOT single file **31,709,184 bytes** (SHA-256 `78cbf63e…1ac4e1`, see Release `SHA256SUMS.txt`), SBOM 42 components | no sidecar `e_sqlite3.dll` |

> Test environment: Windows 10 22H2 x64 (19045), .NET SDK 11.0.101, 32 logical processors, 150% DPI, standard privileges, software renderer by default. The user confirmed on 2026-12-26 that 200% DPI/high contrast/long prompt text and a 7-day soak showed no issues (no numeric values recorded; the final build did not re-run a full 7-day soak); the final candidate passed a 5-run startup probe at P95 125.4 ms and a 15 s soak smoke (20.3 s actual); the VM matrix is skipped per ADR-0014. See §63 of the [0.4.0 verification record](docs/wintask-0.4.0-verification.md) for full data and open items.

## Architecture

| Area | Approach |
|---|---|
| Language and runtime | C# 15 / .NET 11 (`net11.0`), NativeAOT single-file publishing; x64 first, ARM64 later |
| UI and rendering | AwAUI 0.3.25 (local Shadcn-style theme + build-time Tailwind style generation + in-house line icons); custom virtualized `ProcessTable` (DOM header + native scroll + `DrawingSurface` body); Performance and History trend/mini charts share `DrawingSurface` painting with a unified slope-weighted ink stroke and incremental region caching; software renderer by default (`--d3d` opts into Direct3D 11) |
| Windows collection and interop | NT API, ETW, PDH, DXGI, IP Helper, SCM, Restart Manager; source-generated `LibraryImport`; no WMI, reflection, `dynamic` or EF Core |
| Architecture and data flow | `Domain → Engine → Windows/Storage → UI → Desktop` one-way layering; columnar SoA snapshots + pooled immutable snapshot leases + shared base snapshot overlays; UI reads snapshots only; commands async through policy/permission pipeline; lightweight CQS |
| Storage and data | Source-generated `System.Text.Json` settings (atomic writes/migration/corrupt fallback); history uses single WAL SQLite (Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0); `.wtrace` is ZIP + SQLite + manifest; NativeAOT single file embeds the native library and verifies SHA-256 on extraction |
| Memory governance | Controlled reclaim policy (`WT_MEMORY_RECLAIM`), page component/state release on leave, render cache budgets, on-demand hardware initialization (DXGI fast path / skip SetupAPI without battery / skip WinRT without Bluetooth radio), GC `ConserveMemory=5`; see the verification records for GUI and AOT memory matrices |
| Permissions and security | Standard privileges by default + per-action UAC Helper (same exe sub-mode); named pipe ACL, caller validation and command allowlist; no background service, no kernel driver, zero telemetry |
| Testing and delivery | TUnit 1.95.10 (Microsoft.Testing.Platform), AwAUI Headless, GoldenShots offscreen captures, performance/startup probes, AotSmoke; GitHub Actions CI/Release; single-file `WinTask.exe` + `SHA256SUMS.txt` + CycloneDX SBOM |

## Download and run

Release builds are on the [GitHub Releases](https://github.com/yuebo119/WinTask/releases) page:

- **Run directly**: download `WinTask.exe` (NativeAOT single file) and run it; no installation or administrator rights required.
- **Verify**: compare the SHA-256 of `WinTask.exe` with `SHA256SUMS.txt`; license and third-party notices are embedded in the About page.
- **Requirements**: Windows 10 22H2 x64 (19045) or later, and Windows 11 23H2+. The current release is not EV code-signed, so Windows may warn about an unknown publisher.
- **Data and uninstall**: settings, logs and history live in `%LOCALAPPDATA%\WinTask`; delete `WinTask.exe` to uninstall, and remove that folder to clear residual data. Check for updates on the About page, or let Settings → Updates check with a startup delay (enabled by default; contacts GitHub Releases only; verifies SHA-256/Authenticode and rolls back on failure).

## Build from source

<details>
<summary><strong>Developer build commands</strong></summary>

Requires .NET SDK 11.0.101 (pinned in `global.json`).

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

</details>

## Known limitations and verification scope

- **Unsigned release**: none of 0.1.0–0.4.0 is EV code-signed; signing infrastructure is retained for when a certificate is available.
- **Memory gate**: final AOT idle 60 s working set is 144.3–145.7 MB and private 99.8–101.6 MB, above the ≤80 MB total WS gate; it is unreachable under the current `AwAUI + NativeAOT + software rendering` architecture, so the metric definition is kept and the deviation accepted as recorded. The software renderer is the default; D3D11 is optional and significantly heavier.
- **Long-run stability**: the user confirmed a 7-day soak showed no issues on 2026-12-26 (no numeric values recorded); the final 2026-12-29 build did not re-run a full 7-day soak. External MCP client integration, Windows 11 hardware, admin-session live ETW and real 100–200% DPI remain unverified as previously recorded.
- **Accessibility and follow-ups**: Narrator/NVDA and Chinese IME manual acceptance remain to be supplemented; the optional external hash reputation lookup (0.4-006) is not included in this release and moves to the 0.5+ candidate list.
- **No kernel features**: 0.1.0–0.4.0 include no kernel driver, CPU/motherboard temperature or memory timing/temperature sensors, and no background service.

## Documentation and community

- [Documentation index](docs/README.md) · [Architecture](docs/wintask-architecture-design.md) · [UI/UX spec](docs/wintask-ui-ux-spec.md)
- [0.4.0 verification](docs/wintask-0.4.0-verification.md) · [0.4.0 release notes](docs/release-notes-0.4.0.md) · [Changelog](CHANGELOG.md) · [ADR index](docs/adr/README.md)
- Bugs and feature ideas: [GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- Security issues: report privately per [SECURITY.md](SECURITY.md); please do not open a public issue
- Contributing: see [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md)

### WinTask community

QQ group: **861701503**

<img src="assets/community/qq-group-861701503.png" alt="WinTask community QQ group (861701503)" width="220" />

## AI Declaration

All WinTask code is generated by AI. The entire codebase for the current 0.4.0 release was generated by DeepSeek V4.1 Flash 1214; requirements, design decisions, code review, testing and release management are handled by the maintainer. Feature, performance and limitation statements are backed by the repository's verification records, automated tests and release artifacts.

## License

[MIT](LICENSE) © 2026 WinTask contributors

Third-party component notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
