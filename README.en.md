<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="96" height="96" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>A faster, clearer, more honest Windows Task Manager.</strong></p>
  <p>See what is running, find out why your PC feels slow, and deal with it — in one small, responsive app.</p>
  <p>
    <a href="https://github.com/yuebo119/WinTask"><img src="assets/branding/wintask-badge.svg" alt="WinTask 0.3.0" /></a>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg?branch=main&style=flat-square" alt="CI" /></a>
    <a href="https://awaui.com"><img src="assets/branding/awaui-badge.svg" alt="AwAUI 0.3.11" /></a>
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

WinTask is a Task Manager replacement for Windows written in C#. It ships as a single `WinTask.exe` of about 27 MB — no installer required, no administrator rights needed, zero telemetry, and no usage data collected; startup update checks can be configured in Settings.

> **Current status: 0.3.0 is implemented and locally verified (release notes prepared, awaiting authorization to publish); the latest GitHub Release is still 0.2.0.** The history black box and History page, Why Slow diagnosis, wait chain, signature/hash, rules, leak hints, startup impact, read-only CLI/MCP, single-file embedded SQLite and update checks are included. None of 0.3.0, 0.2.0 or 0.1.0 is EV code-signed, so Windows may warn about an unknown publisher; the About page and Settings → Updates can check GitHub Releases for updates (startup checks are configurable).

## Screenshots

<p align="center">
  <a href="assets/readme/processes-light-1240x800.png"><img src="assets/readme/processes-light-1240x800.png" alt="Processes page: self-rendered virtualized table" width="49%" /></a>
  <a href="assets/readme/performance-cpu-1240x800.png"><img src="assets/readme/performance-cpu-1240x800.png" alt="Performance page: CPU overview and logical processors" width="49%" /></a>
</p>
<p align="center"><sub>Processes · apps / tree / list views and semantic heatmaps　　·　　Performance · CPU overview, logical processors and explainable stats</sub></p>

## What you can do with WinTask

**Find out what is slowing your PC down.** Open the app and see how much CPU, memory, disk, network and GPU each process is using. Sort by clicking a column, or search by process name, PID or command line. Sorting pauses while your pointer rests on a row, so the list never jumps away just as you click.

**Fix it right away.** End a frozen app or its whole process tree, switch it to Efficiency mode, change its priority, suspend and resume it, or open its file location. Critical system processes are protected and destructive actions ask for confirmation.

**Understand the whole machine.** The Performance page separates CPU, memory, disk, network, every GPU and the battery: overall charts, per-logical-processor load, GPU engines and memory, disk health when the device supports it, and more. Narrow windows reflow cleanly instead of squeezing text and charts together.

**Quiet, restrained and safe by default.** Standard privileges are enough; actions that need administrator rights request UAC per action and exit immediately afterwards. No background service, no kernel driver, no ads and no telemetry. Data that cannot be read is shown as “—”, never disguised as 0.

## Small details that make it feel right

- **Keyboard friendly**: press `Ctrl+K` to jump to Performance, Settings or any process by typing; `Ctrl+F` searches directly on the Processes page.
- **Native window behaviour**: drag the title bar, double-click to maximize, or resize from any edge and corner. Windows 11 gets Mica; Windows 10 falls back to a solid surface.
- **Works at small sizes**: the minimum window is 960×600; the Performance resource list puts mini charts on the left and text on the right.
- **One consistent icon**: the app and tray use the same W-Pulse icon. With tray CPU status enabled, only the small activity dot changes colour, not the mark itself.
- **Easy on the eyes**: Chinese and English UI, light/dark/high-contrast themes, and charts that break on missing samples instead of inventing data.

## What is implemented in 0.3.0

| Area | Implemented | Later |
|---|---|---|
| Processes | Friendly names and real app icons, app-identity/process-tree grouping and configurable partitions, 32-bit badge, 29-column chooser and drag reorder, details/window actions, window picker, advanced operations, file occupancy | Ongoing improvements |
| Performance | CPU/memory/disk/network/multiple GPUs/battery/NPU, kernel time overlay, overview/detail, hardware and battery details, chart hover guides and actual values | Ongoing improvements |
| Settings and tray | Command palette, 13 settings categories, unified tray status card and hotkey, Chinese/English, three themes, 0.5 s sampling, desktop/taskbar monitors, update and cleanup policies | Ongoing improvements |
| Services / Startup / Connections | Service control/start type/delete/go to process; startup enumeration with enable/disable/delete and startup impact; TCP/UDP connections with grouping, app icons and IPv4 TCP disconnect | Ongoing improvements |
| History | 7-day local history black box (SQLite WAL, configurable 14/30 days and 2 GB), trends/event timeline/top processes/diagnosis, replay, watch list, `.wtrace` export and read-only import | Ongoing improvements |
| Diagnosis and automation | Why Slow diagnosis, wait chain, signature/hash, process dump, UAC virtualization, rules, leak hints, read-only CLI and export, read-only MCP interface (off by default) | Ongoing improvements |

## Download and run

Release builds are on the [Releases](https://github.com/yuebo119/WinTask/releases) page:

- **Run directly**: download `WinTask.exe` (NativeAOT single file) and run it. No installation or administrator rights required.
- **Verify**: compare the SHA-256 of `WinTask.exe` with `SHA256SUMS.txt`; license and third-party notices are embedded in the About page.

Requirements: Windows 10 22H2 x64 (19045) or later, and Windows 11 23H2+. None of the 0.1.0, 0.2.0 or 0.3.0 releases is EV code-signed, so Windows may warn about an unknown publisher.

<details>
<summary><strong>Build from source (for developers)</strong></summary>

Requires .NET SDK 11.0.101 (pinned in `global.json`).

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

</details>

## Quality and verification

WinTask does not rely on gut feeling for speed or accuracy. Every release runs 232 automated tests, 42 pixel-compared screenshots, and checks for NativeAOT single-file publishing, dependency vulnerabilities and leaked secrets.

It also stays light in daily use: about 27 MB as a single file, a cold start around 0.12 s (measured on 0.1.0), a warm start around 0.10–0.14 s (measured on 0.3.0), and sorting a thousand process rows in about 1 ms. You can configure delayed startup update checks in Settings → Updates (enabled by default and can be disabled), or check manually on the About page at any time; checks contact GitHub Releases only for version metadata and `SHA256SUMS.txt`, and when a new version is found you can download or cancel. After download `WinTask.exe` and code signing (when available) are verified; unsigned builds require confirmation before restarting to install, and failures keep the current version with rollback support. 0.3.0 has completed 232 automated tests, 42 golden screenshots and a 15.4 s soak smoke test; the full 7-day stability test was not run before release and the VM matrix is skipped per ADR-0014. See [0.3.0 verification](docs/wintask-0.3.0-verification.md) for full data and open items.

## More documentation

- [Documentation index](docs/README.md)
- [Architecture](docs/wintask-architecture-design.md) · [UI/UX spec](docs/wintask-ui-ux-spec.md)
- [0.3.0 verification](docs/wintask-0.3.0-verification.md) · [0.3.0 release notes](docs/release-notes-0.3.0.md) · [0.2.0 verification](docs/wintask-0.2.0-verification.md) · [0.1.0 verification](docs/wintask-0.1.0-verification.md) · [Changelog](CHANGELOG.md)
- [Brand assets](assets/branding/README.md) · [Interactive prototype](prototype/README.md) · [ADR index](docs/adr/README.md)

## Community and feedback

- Bugs and feature ideas: [GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- Security issues: report privately per [SECURITY.md](SECURITY.md); please do not open a public issue
- Contributing: see [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md)

## License

[MIT](LICENSE) © 2026 WinTask contributors

Third-party component notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
