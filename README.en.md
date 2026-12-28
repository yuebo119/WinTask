<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="96" height="96" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>A faster, clearer, more honest Windows Task Manager.</strong></p>
  <p>See what is running, find out why your PC feels slow, and deal with it — in one small, responsive app.</p>
  <p>
    <a href="https://github.com/yuebo119/WinTask"><img src="assets/branding/wintask-badge.svg" alt="WinTask 0.3.0" /></a>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg?branch=main&style=flat-square" alt="CI" /></a>
    <a href="https://awaui.com"><img src="assets/branding/awaui-badge.svg" alt="AwAUI 0.3.25" /></a>
    <a href="https://github.com/yuebo119/WinTask/releases"><img src="https://img.shields.io/badge/release-0.3.0-2563EB?style=flat-square&logo=github&logoColor=white" alt="0.3.0" /></a>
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

WinTask is a Windows Task Manager replacement written in C# 15 / .NET 11: a single ~27 MB `WinTask.exe` with no installer, standard privileges by default and zero telemetry, combining live processes, performance monitoring, local history, slowdown diagnosis and read-only automation in one fast tool.

> **Current release: 0.3.0 (released 2026-12-24, ADR-0038).** Adds the history black box, Why Slow diagnosis, wait chain, read-only CLI/MCP and single-file embedded SQLite; see the [0.3.0 release notes](docs/release-notes-0.3.0.md).

## Screenshots

<p align="center">
  <a href="assets/readme/processes-light-1860x1200.png"><img src="assets/readme/processes-light-1860x1200.png" alt="Processes page: app-tree grouping and self-rendered virtualized table" width="49%" /></a>
  <a href="assets/readme/performance-memory-1860x1200.png"><img src="assets/readme/performance-memory-1860x1200.png" alt="Performance page: memory overview and statistics" width="49%" /></a>
</p>
<p align="center"><sub>Processes · apps / tree / list views and semantic heatmaps　　·　　Performance · memory overview, trends and explainable stats</sub></p>

## Highlights

- **Fast to start, fast to respond**: NativeAOT single-file build; warm start averages **130 ms** (P95 **147 ms**); 1,000-row sort P95 **1.25 ms**, smooth scroll P95 **2.18 ms**, jump P95 **12.47 ms**; UI tick P95 **0.04–0.07 ms**.
- **Understandable, root-cause oriented**: app-identity + process-tree grouping, localized friendly names, 32-bit (WOW64) badge; Why Slow rules, wait chain, signature/hash, process dumps, UAC virtualization, leak hints and startup impact.
- **Local history black box**: a single WAL SQLite database keeps 7 days (configurable 14/30 days, 2 GB cap), with event timeline, top processes, replay, watch list and `.wtrace` export/read-only import.
- **Secure and zero-telemetry by default**: standard privileges; admin actions request UAC per action and exit immediately; no background service, no kernel driver, offline by default (only the configurable update check contacts GitHub Releases); redacted logs.
- **Automation friendly**: read-only `--cli` with stable `schemaVersion=1` JSON and CSV/JSON/`.wtrace` export; optional read-only MCP interface over a same-user named pipe (off by default).

## Feature overview

| Area | Implemented capabilities |
|---|---|
| **Processes** | 29-column management (persisted visibility/order/width, header drag reorder, column resize); app-tree grouping, configurable partitions or unified list; localized friendly names, service-host names and browser/Electron child roles; 32-bit (WOW64) badge; details Sheet (signature/hash, wait chain, UAC virtualization, dump, leak hints, windows); efficiency mode, priority, affinity, CPU sets, suspend/resume, end process tree, window actions and picker, file occupancy query |
| **Performance** | CPU (overall/logical/NUMA, kernel time), memory, disk (activity/throughput/response/SMART), network, multi-GPU, NPU, battery; 60/120/300 s charts with hover values; draggable resource cards/sidebar; hardware and battery details |
| **Services / Startup / Connections** | Service start/stop/restart/pause/resume, startup type, delete, go to process and hosted services; startup items enable/disable/delete with 0–120 s post-logon startup impact; IPv4/IPv6 TCP/UDP connections, app grouping with real icons, hide system connections, disconnect IPv4 TCP |
| **History** | 1 s in-memory buffer + 5 s batch writes; minute aggregation after 7 days (including per-minute Top 20); process lifecycle (ETW/snapshot diff, redacted command lines); CPU/memory/disk/GPU events and sampling gaps; History page 1h/24h/7d, KPIs, trends, event timeline, top processes, diagnosis suggestions, replay and `.wtrace` export/import |
| **Diagnosis and automation** | 7 deterministic local Why Slow rules (20 ms budget), evidence jump and alert center; rules (wildcard priority/efficiency mode, rollback); leak hints; read-only CLI (`processes/performance/services/startup/history/diagnosis/version/export`); read-only MCP interface (off by default) |
| **Settings and experience** | 13 settings categories (Appearance/Processes/Startup & background/Components/Refresh/Permissions/History/Cleanup/Alerts/Rules/Language/Updates/About); Chinese/English, light/dark/high-contrast, accent color, reduced motion; `Ctrl+K` global search center (pages/actions/settings/processes/services/startup/connections/history/rules), global hotkey, unified tray status card and custom context menu; cleanup policy (startup/exit/periodic/manual, strict allowlist); startup update check with rollback; single-file embedded SQLite native library verified on extraction |

## Measured performance and quality

| Metric | Measured | Target / notes |
|---|---|---|
| 1,000-row process sort | Avg 0.77 ms, P95 **1.25 ms**, max 2.48 ms | ≤100 ms |
| 1,000-row smooth scroll | P95 **2.18 ms**, max 2.44 ms | ≤16.7 ms |
| 1,000-row far jump | P95 **12.47 ms**, max 15.76 ms | ≤16.7 ms |
| Warm start (5 probe runs) | First 172.4 ms; next 4 avg **130.3 ms**, P95 **146.9 ms** | ≤150 ms |
| UI tick | P95 **0.04–0.07 ms** | ≤4 ms |
| History queries (hot frames / 7-day frames / 24 h top processes) | 0.015 ms / 10 ms / 17 ms | ≤10 / ≤100 / ≤100 ms |
| Startup working set (3 s probe) | 114.2–119.9 MB, private 73.2–76.1 MB | **80 MB gate not met**, tracked for follow-up |
| Automated tests | Passed at 0.3.0 release (0 failed, 0 skipped) | Per-project counts in the [verification record](docs/wintask-0.3.0-verification.md) |
| UI regression / English scan | Baseline screenshots pixel-identical and UI English scan passed at 0.3.0 release | 0 tolerance; counts in the verification record |
| Release artifact | NativeAOT single file **27,035,136 bytes** (SHA-256 `a9c88180…`, see Release `SHA256SUMS.txt`), SBOM 44 components | no sidecar `e_sqlite3.dll` |

> Test environment: Windows 10 22H2 x64 (19045), .NET SDK 11.0.101, 32 logical processors. The full 7-day soak was not run before release (15.3 s smoke only); the VM matrix is skipped per ADR-0014. See the [0.3.0 verification record](docs/wintask-0.3.0-verification.md) for full data and open items.

## Architecture

| Area | Approach |
|---|---|
| Language and runtime | C# 15 / .NET 11 (`net11.0`), NativeAOT single-file publishing; x64 first, ARM64 later |
| UI and rendering | AwAUI 0.3.25 (local Shadcn-style theme + build-time Tailwind style generation + in-house line icons); custom virtualized `ProcessTable` (DOM header + native scroll + `DrawingSurface` body) and lightweight SVG/`DrawingSurface` charts |
| Windows collection and interop | NT API, ETW, PDH, DXGI, IP Helper, SCM, Restart Manager; source-generated `LibraryImport` / `GeneratedComInterface`; no WMI, reflection, `dynamic` or EF Core |
| Architecture and data flow | `Domain → Engine → Windows/Storage → UI → Desktop` one-way layering; columnar SoA snapshots + pooled immutable snapshot leases; UI reads snapshots only; commands async through policy/permission pipeline; lightweight CQS |
| Storage and data | Source-generated `System.Text.Json` settings (atomic writes/migration/corrupt fallback); history uses single WAL SQLite (Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0); `.wtrace` is ZIP + SQLite + manifest; NativeAOT single file embeds the native library and verifies SHA-256 on extraction |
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
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

</details>

## Known limitations and verification scope

- **Unsigned release**: none of 0.1.0–0.3.0 is EV code-signed; signing infrastructure is retained for when a certificate is available.
- **Long-run stability**: the full 7-day soak was not run before release (15.3 s smoke only); the VM WCT permission matrix, admin-session ETW short-lived process events and external MCP client integration remain untested on real hardware.
- **Memory gate**: startup working set exceeds the 80 MB idle gate (see table); prefetch/cache/UI resident overhead needs follow-up.
- **No kernel features**: 0.1.0–0.3.0 include no kernel driver, CPU/motherboard temperature or memory timing/temperature sensors, and no background service.

## Documentation and community

- [Documentation index](docs/README.md) · [Architecture](docs/wintask-architecture-design.md) · [UI/UX spec](docs/wintask-ui-ux-spec.md)
- [0.3.0 verification](docs/wintask-0.3.0-verification.md) · [0.3.0 release notes](docs/release-notes-0.3.0.md) · [Changelog](CHANGELOG.md) · [ADR index](docs/adr/README.md)
- Bugs and feature ideas: [GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- Security issues: report privately per [SECURITY.md](SECURITY.md); please do not open a public issue
- Contributing: see [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md)

### WinTask community

QQ group: **861701503**

<img src="assets/community/qq-group-861701503.png" alt="WinTask community QQ group (861701503)" width="220" />

## AI Declaration

All WinTask code is generated by AI. The entire codebase for the current 0.3.0 release was generated by DeepSeek V4.1 Flash 1214; requirements, design decisions, code review, testing and release management are handled by the maintainer. Feature, performance and limitation statements are backed by the repository's verification records, automated tests and release artifacts.

## License

[MIT](LICENSE) © 2026 WinTask contributors

Third-party component notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
