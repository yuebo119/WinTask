namespace WinTask.UI;

/// <summary>Global stylesheet for the WinTask shell, process page, performance page and overlays.</summary>
public static class ShellStyles
{
    public const string Css = """
        .wt-app {
            --wt-bg: #f4f4f5;
            --wt-chrome: #f0f0f1;
            --wt-muted: #eeeeef;
            --wt-version-bg: #f4f4f5;
            --wt-version-hover-bg: #ededee;
            --wt-version-update-bg: #e8e8ea;
            --wt-version-update-hover-bg: #e1e2e5;
            --wt-status-bg: #f4f4f5;
            --wt-card: #fafafa;
            --wt-surface: #f3f3f4;
            --wt-elevated: #ffffff;
            --wt-control: #ffffff;
            --wt-fg: #1b1c22;
            --wt-fg2: #3b3c42;
            --wt-muted-fg: #6a6b72;
            --wt-muted-2: #9a9aa1;
            --wt-border: #dcdcde;
            --wt-border-subtle: #e7e7e9;
            --wt-border-strong: #c9c9cc;
            --wt-line: rgba(0, 0, 0, 0.055);
            --wt-card-fg: #1b1c22;
            --wt-primary: #3b82f6;
            --wt-primary-hover: #2563eb;
            --wt-primary-fg: #ffffff;
            --wt-primary-soft: rgba(59, 130, 246, 0.1);
            --wt-destructive: #b3544c;
            --wt-destructive-hover: #9c4740;
            --wt-accent: #f4f4f5;
            --wt-input: #ffffff;
            --wt-secondary: #f1f1f2;
            --wt-ring: #3b82f6;
            --wt-hover: #ededee;
            --wt-sel: #edf2fb;
            --wt-res-hover: #e1e2e5;
            --wt-res-sel: #edf1f7;
            --wt-seg-active: #e6e7ea;
            --wt-head-hover: rgba(0, 0, 0, 0.045);
            --wt-motion-fast: 120ms;
            --wt-motion-base: 160ms;
            --wt-motion-layout: 180ms;
            --wt-motion-sheet-in: 260ms;
            --wt-motion-sheet-out: 200ms;
            --wt-ease-standard: cubic-bezier(0.2, 0, 0, 1);
            --wt-ease-out: cubic-bezier(0.22, 1, 0.36, 1);
            --wt-shadow-control: 0 1px 2px rgba(0, 0, 0, 0.08);
            --wt-shadow-lift: 0 10px 24px -10px rgba(0, 0, 0, 0.16), 0 2px 6px rgba(0, 0, 0, 0.06);
            --wt-shadow-sheet: -20px 0 44px -24px rgba(0, 0, 0, 0.20);
            --wt-shadow-sheet-bottom: 0 -14px 32px rgba(0, 0, 0, 0.14);
            --wt-scrim: rgba(0, 0, 0, 0.42);
            --wt-scrim-soft: rgba(0, 0, 0, 0.30);
            --wt-focus-ring: 0 0 0 3px var(--wt-primary-soft);
            --wt-table-head: #f4f4f5;
            --wt-table-head-hover: #ececee;
            --wt-table-head-fg: #5b5c65;
            --wt-table-head-strong: #3f4048;
            --wt-mem-available: #e4e4e7;
            --wt-success: #16a34a;
            --wt-success-soft: rgba(22, 163, 74, 0.1);
            --wt-success-border: rgba(22, 163, 74, 0.22);
            --wt-warning: #b45309;
            --wt-warning-soft: rgba(245, 158, 11, 0.12);
            --wt-warning-border: rgba(245, 158, 11, 0.24);
            --wt-danger: #9f4a43;
            --wt-danger-soft: rgba(159, 74, 67, 0.10);
            --wt-danger-border: rgba(159, 74, 67, 0.24);
            --wt-heat-low-bg: rgba(250, 204, 21, 0.14);
            --wt-heat-low-fg: #3b3c42;
            --wt-heat-mid-bg: rgba(250, 204, 21, 0.24);
            --wt-heat-mid-fg: #3b3c42;
            --wt-heat-high-bg: rgba(249, 115, 22, 0.2);
            --wt-heat-high-fg: #3b3c42;
            --wt-heat-critical-bg: rgba(239, 68, 68, 0.22);
            --wt-heat-critical-fg: #3b3c42;
            --wt-scroll-thumb: rgba(0, 0, 0, 0.22);
            --wt-scroll-thumb-hover: rgba(0, 0, 0, 0.36);
            --wt-scroll-track: transparent;
            --wt-shadow-card: none;
            --wt-shadow-pop: 0 20px 50px -16px rgba(0, 0, 0, 0.24), 0 4px 12px rgba(0, 0, 0, 0.08);
            --wt-shadow-tip: 0 4px 14px rgba(0, 0, 0, 0.14), 0 1px 3px rgba(0, 0, 0, 0.07);
            position: relative;
            display: flex;
            flex-direction: column;
            width: 100%;
            height: 100%;
            min-width: 0;
            min-height: 0;
            overflow: hidden;
            box-sizing: border-box;
            container-type: size;
            container-name: app;
            background: var(--wt-bg);
            color: var(--wt-fg);
            font-family: "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", "Microsoft YaHei", sans-serif;
            font-size: 13px;
            line-height: 1.45;
            -webkit-font-smoothing: subpixel-antialiased;
        }
        /* Dark theme: graphite charcoal lit by soft daylight (chrome < canvas < card < surface < elevated), even tonal steps and restrained cool tint. */
        .wt-app[data-wt-dark="true"] {
            --wt-bg: #212123;
            --wt-chrome: #1e1e20;
            --wt-muted: #303033;
            --wt-version-bg: #212123;
            --wt-version-hover-bg: #29292b;
            --wt-version-update-bg: #19191b;
            --wt-version-update-hover-bg: #232325;
            --wt-status-bg: #212123;
            --wt-card: #2b2b2d;
            --wt-surface: #343437;
            --wt-elevated: #3d3d40;
            --wt-control: #3c3c3f;
            --wt-fg: #ededf0;
            --wt-fg2: #d4d4d9;
            --wt-muted-fg: #a9a9b1;
            --wt-muted-2: #85858e;
            --wt-border: #47474b;
            --wt-border-subtle: #3d3d40;
            --wt-border-strong: #55555a;
            --wt-line: #343437;
            --wt-card-fg: #ededf0;
            --wt-primary: #7aa9ff;
            --wt-primary-hover: #9dc1ff;
            --wt-primary-fg: #0b1524;
            --wt-primary-soft: rgba(122, 169, 255, 0.16);
            --wt-destructive: #a65e57;
            --wt-destructive-hover: #b56b64;
            --wt-accent: #343437;
            --wt-input: #262629;
            --wt-secondary: #303033;
            --wt-ring: #7aa9ff;
            --wt-hover: #39393c;
            --wt-sel: #36465a;
            --wt-res-hover: #2b2b2d;
            --wt-res-sel: #2d333b;
            --wt-seg-active: #3d3d40;
            --wt-head-hover: #343437;
            --wt-shadow-control: 0 1px 2px rgba(0, 0, 0, 0.2);
            --wt-shadow-lift: 0 14px 30px rgba(0, 0, 0, 0.32), 0 2px 8px rgba(0, 0, 0, 0.15);
            --wt-shadow-sheet: -22px 0 48px -24px rgba(0, 0, 0, 0.4);
            --wt-shadow-sheet-bottom: 0 -16px 36px rgba(0, 0, 0, 0.3);
            --wt-scrim: rgba(0, 0, 0, 0.48);
            --wt-scrim-soft: rgba(0, 0, 0, 0.34);
            --wt-table-head: #262629;
            --wt-table-head-hover: #343437;
            --wt-table-head-fg: #b3b3ba;
            --wt-table-head-strong: #e7e7eb;
            --wt-mem-available: #55555b;
            --wt-success: #5fd08a;
            --wt-success-soft: rgba(95, 208, 138, 0.14);
            --wt-success-border: rgba(95, 208, 138, 0.28);
            --wt-warning: #ecc069;
            --wt-warning-soft: rgba(236, 192, 105, 0.14);
            --wt-warning-border: rgba(236, 192, 105, 0.28);
            --wt-danger: #d99a93;
            --wt-danger-soft: rgba(217, 154, 147, 0.12);
            --wt-danger-border: rgba(217, 154, 147, 0.26);
            --wt-heat-low-bg: rgba(250, 204, 21, 0.1);
            --wt-heat-mid-bg: rgba(250, 204, 21, 0.17);
            --wt-heat-high-bg: rgba(249, 115, 22, 0.21);
            --wt-heat-critical-bg: rgba(239, 68, 68, 0.27);
            --wt-heat-low-fg: #f0f0f2;
            --wt-heat-mid-fg: #f0f0f2;
            --wt-heat-high-fg: #f0f0f2;
            --wt-heat-critical-fg: #f0f0f2;
            --wt-scroll-thumb: rgba(255, 255, 255, 0.28);
            --wt-scroll-thumb-hover: rgba(255, 255, 255, 0.44);
            --wt-scroll-track: transparent;
            --wt-shadow-card: none;
            --wt-shadow-pop: 0 26px 64px -18px rgba(0, 0, 0, 0.42), 0 6px 16px rgba(0, 0, 0, 0.22);
            --wt-shadow-tip: 0 6px 18px rgba(0, 0, 0, 0.3), 0 1px 3px rgba(0, 0, 0, 0.2);
        }
        .wt-app[data-wt-accent="violet"] { --wt-primary: #6366f1; --wt-primary-hover: #4f46e5; --wt-primary-soft: rgba(99, 102, 241, 0.12); --wt-ring: #6366f1; }
        .wt-app[data-wt-accent="green"] { --wt-primary: #0d9488; --wt-primary-hover: #0f766e; --wt-primary-soft: rgba(13, 148, 136, 0.12); --wt-ring: #0d9488; }
        .wt-app[data-wt-accent="rose"] { --wt-primary: #e11d48; --wt-primary-hover: #be123c; --wt-primary-soft: rgba(225, 29, 72, 0.12); --wt-ring: #e11d48; }
        .wt-app[data-wt-dark="true"][data-wt-accent="violet"] { --wt-primary: #a5b4fc; --wt-primary-hover: #c7d2fe; --wt-primary-fg: #111827; --wt-primary-soft: rgba(165, 180, 252, 0.16); --wt-ring: #a5b4fc; }
        .wt-app[data-wt-dark="true"][data-wt-accent="green"] { --wt-primary: #5eead4; --wt-primary-hover: #99f6e4; --wt-primary-fg: #042f2e; --wt-primary-soft: rgba(94, 234, 212, 0.14); --wt-ring: #5eead4; }
        .wt-app[data-wt-dark="true"][data-wt-accent="rose"] { --wt-primary: #fb7185; --wt-primary-hover: #fda4af; --wt-primary-fg: #260812; --wt-primary-soft: rgba(251, 113, 133, 0.16); --wt-ring: #fb7185; }
        .wt-app[data-wt-contrast="high"] {
            --wt-border: #000000;
            --wt-border-subtle: #000000;
            --wt-border-strong: #000000;
            --wt-line: #000000;
            --wt-muted-fg: #27272a;
            --wt-hover: rgba(0, 0, 0, 0.08);
            --wt-sel: rgba(0, 0, 255, 0.16);
            --wt-res-hover: rgba(0, 0, 0, 0.08);
            --wt-res-sel: rgba(0, 0, 255, 0.16);
            --wt-head-hover: rgba(0, 0, 0, 0.1);
            --wt-scroll-thumb: #000000;
            --wt-scroll-thumb-hover: #000000;
        }
        .wt-app[data-wt-contrast="high"][data-wt-dark="true"] {
            --wt-border: #ffffff;
            --wt-border-subtle: #ffffff;
            --wt-border-strong: #ffffff;
            --wt-line: #ffffff;
            --wt-muted-fg: #f4f4f5;
            --wt-hover: rgba(255, 255, 255, 0.12);
            --wt-sel: rgba(147, 197, 253, 0.28);
            --wt-res-hover: rgba(255, 255, 255, 0.12);
            --wt-res-sel: rgba(147, 197, 253, 0.28);
            --wt-head-hover: rgba(255, 255, 255, 0.16);
            --wt-scroll-thumb: #ffffff;
            --wt-scroll-thumb-hover: #ffffff;
        }
        .wt-app[data-wt-contrast="high"] .wt-btn,
        .wt-app[data-wt-contrast="high"] .wt-card,
        .wt-app[data-wt-contrast="high"] .wt-info-card,
        .wt-app[data-wt-contrast="high"] .wt-stat-card,
        .wt-app[data-wt-contrast="high"] .wt-chart-card,
        .wt-app[data-wt-contrast="high"] .wt-dialog,
        .wt-app[data-wt-contrast="high"] .wt-menu,
        .wt-app[data-wt-contrast="high"] .wt-input,
        .wt-app[data-wt-contrast="high"] .wt-search,
        .wt-app[data-wt-contrast="high"] .wt-seg,
        .wt-app[data-wt-contrast="high"] .wt-sheet-panel,
        .wt-app[data-wt-contrast="high"] .wt-settings,
        .wt-app[data-wt-contrast="high"] .wt-palette,
        .wt-app[data-wt-contrast="high"] .wt-detail-stat,
        .wt-app[data-wt-contrast="high"] .wt-sheet-card,
        .wt-app[data-wt-contrast="high"] .wt-quick-tile,
        .wt-app[data-wt-contrast="high"] .wt-core,
        .wt-app[data-wt-contrast="high"] .wt-numa-card,
        .wt-app[data-wt-contrast="high"] .wt-about-card,
        .wt-app[data-wt-contrast="high"] .wt-status-badge,
        .wt-app[data-wt-contrast="high"] .wt-res-chart {
            border: 2px solid var(--wt-border);
        }
        .wt-app[data-wt-contrast="high"] .wt-tab.active,
        .wt-app[data-wt-contrast="high"] .wt-pt-data.selected {
            outline: 2px solid var(--wt-primary);
            outline-offset: -2px;
        }
        .wt-app *, .wt-app *::before, .wt-app *::after { box-sizing: border-box; }
        .wt-app text, .wt-app span { white-space: nowrap; }
        .wt-app .wt-detail-stat-sub { white-space: normal; overflow-wrap: anywhere; }
        .wt-app .wt-kv-value, .wt-app .wt-sheet-title, .wt-app .wt-dialog-desc, .wt-app .wt-field-label,
        .wt-app .wt-field-desc, .wt-app .wt-settings-section-desc, .wt-app .wt-notice-box, .wt-app .wt-toast,
        .wt-app .wt-about-scroll text, .wt-app .wt-about-tagline,
        .wt-app .wt-about-meta, .wt-app .wt-about-copyright, .wt-app .wt-about-card-desc,
        .wt-app .wt-about-row-desc, .wt-app .wt-about-update-status, .wt-app .wt-about-release-notes,
        .wt-app .wt-about-verify-warn, .wt-app .wt-about-verify-ok, .wt-app .wt-warn-history-summary,
        .wt-app .wt-hist-notice, .wt-app .wt-hist-settings-status, .wt-app .wt-hist-muted,
        .wt-app .wt-legal-line, .wt-app .wt-hw-wrap {
            white-space: normal;
            overflow-wrap: anywhere;
        }
        .wt-app .wt-notice-box text, .wt-app .wt-notice-box span {
            white-space: normal;
            overflow-wrap: anywhere;
            min-width: 0;
            max-width: 100%;
        }

        /* ---------- shell ---------- */
        .wt-titlebar {
            position: relative;
            z-index: 10;
            display: flex;
            align-items: center;
            height: 44px;
            flex: none;
            gap: 10px;
            padding-left: 14px;
            border-bottom: none;
            background: var(--wt-chrome);
            user-select: none;
        }
        .wt-title-left { display: flex; align-items: center; gap: 8px; flex: none; }
        .wt-brand-logo {
            width: 22px; height: 22px; border-radius: 4px;
            display: flex; align-items: center; justify-content: center;
            background: linear-gradient(135deg, #2563eb, #06b6d4);
            color: #ffffff; font-weight: 800; font-size: 12px;
        }
        .wt-brand-name { font-weight: 650; font-size: 13px; letter-spacing: 0; }
        .wt-brand-img { border-radius: 4px; flex: none; }
        .wt-about-icon { border-radius: 8px; }
        .wt-version-pill, .wt-proto-pill {
            height: 18px; display: inline-flex; align-items: center; font-size: 10px; padding: 0 6px; border-radius: 5px; font-weight: 550; line-height: 1;
            border: 1px solid transparent; color: var(--wt-muted-fg);
            background: var(--wt-muted); flex: none; white-space: nowrap;
        }
        .wt-version-pill { font-family: "Cascadia Mono", Consolas, monospace; font-variant-numeric: tabular-nums; letter-spacing: 0.01em; border-color: transparent; background: var(--wt-version-bg); position: relative; overflow: hidden; cursor: pointer; gap: 4px; }
        .wt-version-pill:hover { background: var(--wt-version-hover-bg); color: var(--wt-fg); }
        .wt-version-pill:focus-visible { outline: 2px solid var(--wt-primary); outline-offset: 1px; }
        .wt-version-pill-text, .wt-version-pill .wt-ico { position: relative; z-index: 1; }
        .wt-version-pill .wt-ico { color: currentColor; flex: none; }
        .wt-version-pill.is-checking { cursor: progress; opacity: 0.72; }
        .wt-version-pill.is-checking:hover { background: var(--wt-version-bg); color: var(--wt-muted-fg); }
        .wt-version-pill.is-available, .wt-version-pill.is-downloading, .wt-version-pill.is-ready, .wt-version-pill.is-installing, .wt-version-pill.is-failed {
            height: 20px; padding: 0 8px; border-radius: 5px; font-family: inherit; font-size: 11px; font-weight: 600; letter-spacing: 0; border-color: transparent; background: var(--wt-version-update-bg);
        }
        .wt-version-pill.is-available, .wt-version-pill.is-downloading { color: var(--wt-primary); }
        .wt-version-pill.is-available:hover, .wt-version-pill.is-downloading:hover { color: var(--wt-primary-hover); background: var(--wt-version-update-hover-bg); }
        .wt-version-pill.is-downloading { min-width: 74px; justify-content: center; }
        .wt-version-pill-fill { position: absolute; left: 0; top: 0; bottom: 0; z-index: 0; background: var(--wt-primary); opacity: 0.2; pointer-events: none; transition: width var(--wt-motion-fast) linear; }
        .wt-version-pill.is-ready { color: var(--wt-primary); }
        .wt-version-pill.is-ready:hover { color: var(--wt-primary-hover); background: var(--wt-version-update-hover-bg); }
        .wt-version-pill.is-installing { color: var(--wt-primary); cursor: progress; opacity: 0.86; }
        .wt-version-pill.is-installing:hover { color: var(--wt-primary); background: var(--wt-version-update-bg); }
        .wt-version-pill.is-failed { color: var(--wt-warning); }
        .wt-version-pill.is-failed:hover { color: var(--wt-warning); background: var(--wt-version-update-hover-bg); }
        .wt-proto-pill { color: var(--wt-primary); border-color: transparent; background: var(--wt-primary-soft); }
        .wt-kbd {
            height: 19px; font-size: 10px; padding: 0 5px; border-radius: 4px;
            border: 1px solid transparent; background: var(--wt-surface); color: var(--wt-muted-2);
        }
        .wt-drag { flex: 1; height: 100%; min-width: 12px; }
        .wt-resize { position: absolute; z-index: 90; touch-action: none; }
        .wt-resize-n { left: 12px; right: 12px; top: 0; height: 6px; cursor: ns-resize; }
        .wt-resize-s { left: 12px; right: 12px; bottom: 0; height: 6px; cursor: ns-resize; }
        .wt-resize-w { left: 0; top: 12px; bottom: 12px; width: 6px; cursor: ew-resize; }
        .wt-resize-e { right: 0; top: 12px; bottom: 12px; width: 6px; cursor: ew-resize; }
        .wt-resize-nw { left: 0; top: 0; width: 12px; height: 12px; cursor: nwse-resize; }
        .wt-resize-ne { right: 0; top: 0; width: 12px; height: 12px; cursor: nesw-resize; }
        .wt-resize-sw { left: 0; bottom: 0; width: 12px; height: 12px; cursor: nesw-resize; }
        .wt-resize-se { right: 0; bottom: 0; width: 12px; height: 12px; cursor: nwse-resize; }
        .wt-title-right { display: flex; align-items: center; gap: 2px; height: 100%; flex: none; }
        .wt-icon-btn {
            position: relative;
            width: 30px; height: 30px; border-radius: 6px;
            display: flex; align-items: center; justify-content: center;
            cursor: pointer; color: var(--wt-muted-fg); font-size: 13px;
        }
        .wt-icon-btn:hover, .wt-icon-btn.active { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-win-sep { width: 1px; height: 16px; background: var(--wt-line); margin: 0 4px 0 2px; }
        .wt-win-btn {
            position: relative;
            width: 44px; height: 44px; display: flex; align-items: center; justify-content: center;
            cursor: pointer; color: var(--wt-muted-fg); font-size: 12px;
        }
        .wt-win-btn:hover { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-win-btn.close:hover { background: var(--wt-destructive); color: #ffffff; }
        .wt-tip {
            position: absolute; left: 50%; top: calc(100% + 4px); transform: translateX(-50%);
            display: none; z-index: 300; padding: 4px 8px; border-radius: 4px;
            background: var(--wt-elevated); color: var(--wt-fg); border: 1px solid var(--wt-border-subtle);
            box-shadow: var(--wt-shadow-tip); font-size: 11px; font-weight: 500; line-height: 1.35;
            white-space: nowrap; pointer-events: none;
        }
        .wt-tip.wt-tip-end { left: auto; right: 0; transform: none; }
        .wt-icon-btn:hover > .wt-tip, .wt-icon-btn:focus-visible > .wt-tip,
        .wt-win-btn:hover > .wt-tip, .wt-win-btn:focus-visible > .wt-tip,
        .wt-tab:hover > .wt-tip, .wt-tab:focus-visible > .wt-tip { display: block; }

        .wt-ico { flex: none; color: inherit; }
        .wt-menubar {
            display: flex; align-items: center; height: 30px; flex: none; gap: 2px;
            padding: 0 8px; border-bottom: none;
            background: var(--wt-chrome); font-size: 12px; position: relative; overflow: visible;
        }
        .wt-app[data-wt-classic-open="true"] .wt-menubar { z-index: 70; }
        .wt-menu-trigger { padding: 3px 8px; border-radius: 3px; cursor: pointer; color: var(--wt-fg2); }
        .wt-menu-trigger:hover, .wt-menu-trigger.open { background: var(--wt-hover); color: var(--wt-fg); }

        .wt-tabs {
            display: flex; align-items: stretch; height: 40px; flex: none; gap: 2px;
            padding: 0 10px; border-bottom: none; background: var(--wt-chrome);
        }
        .wt-tab {
            position: relative;
            display: flex; align-items: center; gap: 7px; height: 100%; padding: 0 12px;
            border-radius: 6px 6px 0 0; cursor: pointer; color: var(--wt-muted-fg); font-size: 13px;
        }
        .wt-tab:hover { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-tab.active { background: transparent; color: var(--wt-fg); font-weight: 600; box-shadow: inset 0 -2px 0 var(--wt-primary); }
        .wt-tab-badge {
            height: 16px; padding: 0 4px; border-radius: 3px; border: 1px solid transparent;
            background: var(--wt-muted); color: var(--wt-muted-2); font-size: 10px; font-weight: 550;
        }
        .wt-sampling { margin-left: auto; display: flex; align-items: center; gap: 6px; font-size: 11px; color: var(--wt-muted-fg); padding-right: 4px; }
        .wt-pulse-dot { width: 6px; height: 6px; border-radius: 999px; background: var(--wt-success); display: inline-block; }
        .wt-pulse-dot.paused { background: var(--wt-warning); }

        .wt-content { flex: 1; min-height: 0; min-width: 0; display: flex; position: relative; overflow: hidden; background: var(--wt-bg); }
        .wt-page { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; padding: 0; gap: 0; overflow: hidden; }
        .wt-statusbar {
            display: flex; align-items: center; justify-content: space-between; gap: 8px;
            height: 32px; flex: none; padding: 0 10px 0 14px; border-top: none;
            background: var(--wt-chrome); font-size: 12px; color: var(--wt-muted-fg);
        }
        .wt-status-group { display: flex; align-items: center; gap: 9px; min-width: 0; overflow: hidden; }
        .wt-statusbar > .wt-status-group:last-child { margin-left: auto; flex: 0 0 auto; justify-content: flex-end; overflow: visible; }
        .wt-statusbar .wt-status-badge { flex: none; white-space: nowrap; background: var(--wt-status-bg); border-color: transparent; color: var(--wt-fg2); }
        .wt-live-ind { display: inline-flex; align-items: center; gap: 6px; color: var(--wt-fg2); font-weight: 550; }
        .wt-live-ind.paused { color: var(--wt-warning); }
        .wt-live-ind.stale { color: var(--wt-warning); }
        .wt-live-dot.stale { background: var(--wt-warning); }
        .wt-status-sep { width: 1px; height: 13px; background: var(--wt-line); flex: none; }
        .wt-status-badge { display: inline-flex; align-items: center; gap: 4px; height: 20px; padding: 0 7px; border-radius: 4px; border: 1px solid transparent; background: var(--wt-surface); color: var(--wt-fg2); font-size: 11px; font-weight: 500; }
        .wt-status-health { display: inline-flex; align-items: center; gap: 5px; font-size: 12px; color: var(--wt-muted-fg); }
        .wt-health-dot { width: 5px; height: 5px; border-radius: 999px; background: var(--wt-success); flex: none; }
        .wt-status-health.unavailable .wt-health-dot { background: var(--wt-muted-2); }
        .wt-status-health.degraded .wt-health-dot { background: var(--wt-warning); }
        .wt-status-health.unavailable { color: var(--wt-muted-2); }
        .wt-live-dot { width: 6px; height: 6px; border-radius: 999px; background: var(--wt-success); display: inline-block; }
        .wt-live-dot.paused { background: var(--wt-warning); }

        /* ---------- common controls ---------- */
        .wt-btn {
            display: inline-flex; align-items: center; justify-content: center; gap: 6px;
            height: 30px; padding: 0 12px; border-radius: 6px;
            border: 1px solid transparent; background: var(--wt-surface); color: var(--wt-card-fg);
            font-size: 12px; font-weight: 500; cursor: pointer; white-space: nowrap;
        }
        .wt-btn:hover { background: var(--wt-hover); border-color: transparent; }
        .wt-btn.primary { background: var(--wt-primary); border-color: transparent; color: var(--wt-primary-fg); }
        .wt-btn.active { background: var(--wt-seg-active); color: var(--wt-fg); box-shadow: inset 0 0 0 1px var(--wt-border-subtle); }
        .wt-btn.active:hover { background: var(--wt-seg-active); color: var(--wt-fg); }
        .wt-btn.danger { background: var(--wt-destructive); border-color: transparent; color: #ffffff; }
        .wt-btn.danger:hover { background: var(--wt-destructive-hover); }
        .wt-btn.danger-soft { color: var(--wt-danger); background: var(--wt-surface); border-color: transparent; }
        .wt-btn.danger-soft:hover { background: var(--wt-danger-soft); border-color: transparent; box-shadow: inset 0 0 0 1px var(--wt-danger-border); }
        .wt-btn.ghost { background: transparent; border-color: transparent; color: var(--wt-fg2); }
        .wt-btn.ghost:hover { background: var(--wt-hover); border-color: transparent; color: var(--wt-fg); }
        .wt-btn.small { height: 24px; padding: 0 8px; font-size: 12px; gap: 5px; }
        .wt-btn.icon { width: 30px; padding: 0; }
        .wt-btn.disabled { opacity: 0.5; cursor: default; }
        .wt-input {
            height: 30px; padding: 0 10px; border-radius: 6px; border: 1px solid transparent;
            background: var(--wt-control); color: var(--wt-fg); font-size: 13px; outline: none; min-width: 0;
        }
        .wt-input:focus, .wt-select:focus { border-color: var(--wt-ring); box-shadow: var(--wt-focus-ring); }
        .wt-select {
            height: 30px; padding: 0 8px; border-radius: 6px; border: 1px solid transparent;
            background: var(--wt-control); color: var(--wt-card-fg); font-size: 12px; cursor: pointer;
        }
        .wt-card {
            flex: 1; min-height: 0; min-width: 0; display: flex; flex-direction: column;
            border: 1px solid var(--wt-border-subtle); border-radius: 8px; background: var(--wt-card); overflow: hidden;
            box-shadow: none;
        }
        .wt-chip { padding: 2px 7px; border-radius: 5px; background: var(--wt-surface); font-size: 11px; color: var(--wt-muted-fg); }

        /* ---------- process page ---------- */
        .wt-page-processes > .wt-card { flex: 1; margin: 0 14px 6px; border-radius: 8px; box-shadow: var(--wt-shadow-card); }
        .wt-toolbar { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; min-height: 32px; flex: none; }
        .wt-page > .wt-toolbar {
            flex: none; display: flex; align-items: center; align-content: center; gap: 5px; row-gap: 6px;
            min-height: 48px; padding: 4px 14px; flex-wrap: wrap; overflow: visible; background: transparent;
        }
        .wt-page > .wt-toolbar .wt-toolbar-spacer { flex: 1 1 auto; min-width: 4px; }
        .wt-page > .wt-toolbar .wt-search { flex: 0 0 250px; width: 250px; min-width: 0; height: 30px; padding: 0 7px 0 9px; gap: 6px; }
        .wt-page > .wt-toolbar .wt-seg { height: 30px; padding: 2px; border-radius: 6px; gap: 2px; background: var(--wt-muted); }
        .wt-page > .wt-toolbar .wt-seg-btn { height: 26px; padding: 0 8px; border-radius: 4px; gap: 4px; font-size: 12px; }
        .wt-page > .wt-toolbar .wt-btn {
            height: 30px; padding: 0 7px; border-radius: 6px; gap: 4px; font-size: 12px; font-weight: 500;
            background: transparent; border-color: transparent; color: var(--wt-fg2);
        }
        .wt-page > .wt-toolbar .wt-btn:hover { background: var(--wt-hover); color: var(--wt-fg); border-color: transparent; }
        .wt-page > .wt-toolbar .wt-btn.danger-soft { background: transparent; color: var(--wt-danger); border-color: transparent; }
        .wt-page > .wt-toolbar .wt-btn.danger-soft:hover { background: var(--wt-danger-soft); color: var(--wt-danger); box-shadow: inset 0 0 0 1px var(--wt-danger-border); }
        .wt-page > .wt-toolbar .wt-btn.active { background: var(--wt-seg-active); color: var(--wt-fg); box-shadow: inset 0 0 0 1px var(--wt-border-subtle); }
        .wt-page > .wt-toolbar .wt-btn.disabled { opacity: 0.42; cursor: default; background: transparent; box-shadow: none; }
        .wt-page > .wt-toolbar .wt-btn.disabled:hover { background: transparent; color: var(--wt-muted-fg); box-shadow: none; }
        .wt-page > .wt-toolbar .wt-btn.icon { width: 30px; padding: 0; }
        .wt-page > .wt-toolbar .wt-icon-btn { width: 30px; height: 30px; border-radius: 6px; color: var(--wt-fg2); flex: none; }
        .wt-page > .wt-toolbar .wt-icon-btn:hover, .wt-page > .wt-toolbar .wt-icon-btn.active { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-page > .wt-toolbar .wt-interval-btn { color: var(--wt-fg2); padding: 0 8px; gap: 4px; font-variant-numeric: tabular-nums; }
        .wt-page-meta { flex: none; display: flex; justify-content: flex-end; padding: 0 14px 6px; font-size: 11px; color: var(--wt-muted-fg); line-height: 1.35; white-space: nowrap; }
        .wt-toolbar-spacer { flex: 1; min-width: 4px; }
        .wt-seg { display: inline-flex; align-items: center; gap: 2px; padding: 2px; border-radius: 4px; border: 1px solid transparent; background: var(--wt-muted); flex: none; height: 28px; }
        .wt-seg-btn { height: 24px; padding: 0 10px; border-radius: 3px; display: inline-flex; align-items: center; gap: 5px; font-size: 12px; color: var(--wt-muted-fg); cursor: pointer; white-space: nowrap; }
        .wt-seg-btn:hover { color: var(--wt-fg); }
        .wt-seg-btn.active { background: var(--wt-seg-active); color: var(--wt-fg); font-weight: 600; }
        .wt-app[data-wt-contrast="high"] .wt-seg-btn.active { color: var(--wt-fg); outline: 2px solid var(--wt-primary); outline-offset: -2px; }
        .wt-seg.small .wt-seg-btn { height: 24px; padding: 0 10px; font-size: 12px; }
        .wt-search {
            display: flex; align-items: center; gap: 6px; height: 30px; padding: 0 7px 0 9px;
            border: 1px solid transparent; border-radius: 6px; background: var(--wt-control);
            flex: 0 1 286px; width: 286px; min-width: 140px;
        }
        .wt-search:hover { border-color: var(--wt-border); }
        .wt-search:focus-within { border-color: var(--wt-primary); box-shadow: 0 0 0 3px var(--wt-primary-soft); }
        .wt-search-icon { color: var(--wt-muted-2); }
        .wt-search input { flex: 1; min-width: 0; border: none; outline: none; background: transparent; color: var(--wt-fg); font-size: 13px; height: 100%; }
        .wt-search .wt-kbd { flex: none; background: var(--wt-surface); color: var(--wt-muted-2); border-color: transparent; }
        .wt-interval-btn { color: var(--wt-fg2); font-variant-numeric: tabular-nums; padding: 0 7px; gap: 4px; }
        .wt-sel-count { display: inline-flex; align-items: center; height: 28px; padding: 0 9px; border-radius: 4px; background: var(--wt-primary-soft); color: var(--wt-primary); font-size: 12px; font-weight: 400; white-space: nowrap; }
        .wt-sel-hint { font-size: 12px; color: var(--wt-muted-fg); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }

        .wt-pt { flex: 1; height: 100%; min-height: 0; min-width: 0; display: flex; flex-direction: column; font-size: 13px; }
        .wt-pt-head-clip { position: relative; z-index: 5; flex: none; height: 55px; overflow: visible; display: flex; background: var(--wt-table-head); border-bottom: 1px solid var(--wt-border-subtle); }
        .wt-pt-body { position: relative; flex: 1; min-height: 0; min-width: 0; overflow: hidden; }
        .wt-pt-surface { position: absolute; left: 0; top: 0; width: 100%; height: 100%; pointer-events: none; }
        .wt-pt-scroll { position: absolute; left: 0; top: 0; right: 0; bottom: 0; overflow-x: hidden; overflow-y: auto; background: transparent; }
        .wt-pt-spacer { position: relative; background: transparent; }
        .wt-pt-a11y-row { position: absolute; left: 0; width: 100%; height: var(--wt-row-h, 32px); pointer-events: none; overflow: hidden; }
        .wt-pt-row {
            display: grid; grid-template-columns: var(--wt-cols); align-items: center;
            height: var(--wt-row-h, 32px); flex: none; box-sizing: border-box;
            background: transparent;
        }
        .wt-pt-head {
            flex: 1; min-width: 0; height: 54px;
            background: var(--wt-table-head); color: var(--wt-table-head-fg);
            font-size: 13px; font-weight: 500;
            transform: translateX(calc(-1 * var(--wt-pt-scrollx, 0px)));
        }
        .wt-pt-head-cell {
            position: relative; display: flex; align-items: center; height: 54px;
            padding: 0 10px; overflow: hidden; white-space: nowrap; cursor: pointer; user-select: none;
        }
        .wt-pt-head-cell:not(.name)::before {
            content: ""; position: absolute; left: 0; top: 13px; bottom: 13px; width: 1px;
            background: var(--wt-border-subtle); pointer-events: none;
        }
        .wt-pt-head-cell:not(.name) {
            transition: transform var(--wt-motion-layout) var(--wt-ease-out), background-color var(--wt-motion-fast) var(--wt-ease-standard), box-shadow var(--wt-motion-base) var(--wt-ease-standard);
            will-change: transform;
        }
        .wt-pt-head-cell:hover { background: var(--wt-table-head-hover); }
        .wt-btn, .wt-icon-btn, .wt-tab, .wt-menu-trigger, .wt-menu-item, .wt-settings-nav-item, .wt-palette-item, .wt-warn-history-row,
        .wt-res-item, .wt-gpu-engine-select, .wt-gpu-engine-item,
        .wt-seg-btn, .wt-choice, .wt-mt-row, .wt-hist-row, .wt-about-anchor, .wt-mt-hcell, .wt-input, .wt-select, .wt-search {
            transition: background-color var(--wt-motion-fast) var(--wt-ease-standard), color var(--wt-motion-fast) var(--wt-ease-standard), border-color var(--wt-motion-fast) var(--wt-ease-standard), box-shadow var(--wt-motion-fast) var(--wt-ease-standard);
        }
        .wt-btn:focus-visible, .wt-icon-btn:focus-visible, .wt-tab:focus-visible, .wt-menu-trigger:focus-visible,
        .wt-menu-item:focus-visible, .wt-settings-nav-item:focus-visible, .wt-palette-item:focus-visible, .wt-seg-btn:focus-visible,
        .wt-choice:focus-visible, .wt-switch:focus-visible, .wt-about-anchor:focus-visible, .wt-hist-row:focus-visible,
        .wt-warn-history-row:focus-visible, .wt-warn-disclosure:focus-visible, .wt-mt-row:focus-visible, .wt-mt-hcell:focus-visible,
        .wt-gpu-engine-select:focus-visible, .wt-gpu-engine-item:focus-visible {
            outline: 2px solid var(--wt-primary); outline-offset: -2px;
        }
        .wt-pt-head-cell:not(.num) { padding: 0 10px; }
        .wt-pt-head-cell.num { justify-content: flex-end; }
        .wt-pt-head-cell.power-col .wt-head-title { font-size: 12px; }
        .wt-pt-head-cell.name { position: relative; z-index: 3; background: var(--wt-table-head); padding-left: 12px; transform: translateX(var(--wt-pt-scrollx, 0px)); }
        .wt-pt-head-cell.name:hover { background: var(--wt-table-head-hover); }
        .wt-head-content { display: flex; align-items: center; gap: 5px; width: 100%; min-width: 0; overflow: hidden; text-overflow: ellipsis; }
        .wt-pt-head-cell.num .wt-head-content { justify-content: flex-end; }
        .wt-head-content.has-summary {
            display: grid; grid-template-columns: minmax(0, 1fr) auto; grid-template-rows: auto auto;
            align-items: center; justify-items: end; align-content: center;
            row-gap: 1px; column-gap: 4px; width: 100%; height: 100%;
        }
        .wt-head-content.has-summary .wt-head-summary { grid-column: 1 / span 2; grid-row: 1; justify-self: end; }
        .wt-head-content.has-summary .wt-head-title { grid-column: 1; grid-row: 2; justify-self: end; }
        .wt-head-content.has-summary .wt-sort-arrow { grid-column: 2; grid-row: 2; }
        .wt-head-title { overflow: hidden; text-overflow: ellipsis; font-size: 13px; font-weight: 500; line-height: 1.2; color: var(--wt-table-head-fg); }
        .wt-head-summary { color: var(--wt-table-head-fg); font-size: 15px; font-weight: 400; line-height: 1.1; font-variant-numeric: tabular-nums; letter-spacing: -0.01em; white-space: nowrap; }
        .wt-sort-arrow { color: var(--wt-primary); flex: none; }
        .wt-col-resizer {
            position: absolute; top: 0; right: -4px; width: 9px; height: 100%;
            cursor: col-resize; z-index: 4; background: transparent;
        }
        .wt-col-resizer:hover, .wt-col-resizer:focus-visible { background: rgba(59, 130, 246, 0.26); outline: none; }
        .wt-col-resize-guide {
            position: absolute; top: 0; bottom: 0; width: 1px; display: none;
            background: var(--wt-primary); z-index: 80; pointer-events: none;
            box-shadow: 0 0 0 1px var(--wt-primary-soft);
        }
        .wt-head-tip {
            position: absolute; display: none; z-index: 120; padding: 4px 8px; border-radius: 4px;
            background: var(--wt-elevated); color: var(--wt-fg); border: 1px solid var(--wt-border-subtle);
            box-shadow: var(--wt-shadow-tip); font-size: 11px; font-weight: 500; line-height: 1.35;
            white-space: nowrap; pointer-events: none;
        }
        .wt-app-glyph {
            width: 24px; height: 24px; border-radius: 4px; flex: none; display: inline-flex; align-items: center; justify-content: center;
            color: #ffffff; font-size: 11px; font-weight: 700; line-height: 1;
        }
        .wt-app-glyph.lg { width: 40px; height: 40px; border-radius: 7px; font-size: 17px; }
        .wt-app-icon { width: 24px; height: 24px; border-radius: 4px; flex: none; display: block; }
        .wt-app-icon.lg { width: 40px; height: 40px; border-radius: 7px; }
        .wt-app-c0 { background: #f97316; }
        .wt-app-c1 { background: #0ea5e9; }
        .wt-app-c2 { background: #ef4444; }
        .wt-app-c3 { background: #2563eb; }
        .wt-app-c4 { background: #7c3aed; }
        .wt-app-c5 { background: #1e3a8a; }
        .wt-app-c6 { background: #ec4899; }
        .wt-app-c7 { background: #eab308; }
        .wt-app-c8 { background: #334155; }
        .wt-app-c9 { background: #22c55e; }
        .wt-app-c10 { background: #0284c7; }
        .wt-app-c11 { background: #6366f1; }
        .wt-st { display: inline-block; height: 20px; line-height: 18px; font-size: 12px; white-space: nowrap; }
        .wt-st.run { line-height: 20px; padding-left: 10px; color: var(--wt-muted-fg); background-image: radial-gradient(circle, #16a34a 0 2.5px, transparent 2.6px); background-repeat: no-repeat; background-position: 0 7px; background-size: 6px 6px; }
        .wt-app[data-wt-dark="true"] .wt-st.run { background-image: radial-gradient(circle, #4ade80 0 2.5px, transparent 2.6px); }
        .wt-st.eff { padding: 0 7px; border-radius: 4px; background: var(--wt-success-soft); border: 1px solid transparent; color: var(--wt-success); font-weight: 500; }
        .wt-st.susp { padding: 0 7px; border-radius: 4px; background: var(--wt-surface); border: 1px solid transparent; color: var(--wt-muted-fg); font-weight: 500; }
        .wt-st.hang { padding: 0 7px; border-radius: 4px; background: var(--wt-danger-soft); border: 1px solid transparent; color: var(--wt-danger); font-weight: 500; }
        .wt-status-badge { display: inline-flex; align-items: center; gap: 4px; height: 20px; padding: 0 7px; border-radius: 4px; border: 1px solid transparent; background: var(--wt-surface); color: var(--wt-fg2); font-size: 11px; font-weight: 500; }
        .wt-status-badge.running { color: var(--wt-muted-fg); }
        .wt-status-badge.efficiency { background: var(--wt-success-soft); border-color: transparent; color: var(--wt-success); }
        .wt-status-badge.suspended { background: var(--wt-surface); border-color: transparent; color: var(--wt-muted-fg); }
        .wt-status-badge.hung { background: var(--wt-danger-soft); border-color: transparent; color: var(--wt-danger); }
        .wt-status-badge.group { background: transparent; }
        .wt-power {
            --wt-pbar-off: rgba(155, 155, 166, 0.35);
            display: inline-flex; align-items: center; height: 12px; padding-left: 24px;
            font-size: 12px; color: var(--wt-fg2); white-space: nowrap;
            background-repeat: no-repeat;
            background-position: 0 8px, 4px 6px, 8px 4px, 12px 2px, 16px 0;
            background-size: 3px 4px, 3px 6px, 3px 8px, 3px 10px, 3px 12px;
        }
        .wt-power.p0 { color: #15803d; background-image: linear-gradient(#15803d, #15803d), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)); }
        .wt-power.p1 { color: #4d7c0f; background-image: linear-gradient(#4d7c0f, #4d7c0f), linear-gradient(#4d7c0f, #4d7c0f), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)); }
        .wt-power.p2 { color: #b45309; background-image: linear-gradient(#b45309, #b45309), linear-gradient(#b45309, #b45309), linear-gradient(#b45309, #b45309), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)); }
        .wt-power.p3 { color: #c2410c; background-image: linear-gradient(#c2410c, #c2410c), linear-gradient(#c2410c, #c2410c), linear-gradient(#c2410c, #c2410c), linear-gradient(#c2410c, #c2410c), linear-gradient(rgba(155, 155, 166, 0.35), rgba(155, 155, 166, 0.35)); }
        .wt-power.p4 { color: #b91c1c; background-image: linear-gradient(#b91c1c, #b91c1c), linear-gradient(#b91c1c, #b91c1c), linear-gradient(#b91c1c, #b91c1c), linear-gradient(#b91c1c, #b91c1c), linear-gradient(#b91c1c, #b91c1c); }
        .wt-power.pna { padding-left: 0; background-image: none; color: var(--wt-muted-2); }
        .wt-pt-empty { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 6px; color: var(--wt-muted-fg); }
        .wt-empty-title { font-size: 14px; font-weight: 600; color: var(--wt-fg); }
        .wt-empty-sub { font-size: 12px; }

        /* ---------- detail sheet ---------- */
        .wt-sheet-panel {
            position: absolute; top: 0; right: 0; bottom: 0; left: auto;
            width: var(--wt-sheet-w, 448px); max-width: calc(100% - 300px);
            display: flex; flex-direction: column; background: var(--wt-elevated); color: var(--wt-card-fg);
            border-left: 1px solid var(--wt-border-subtle); border-radius: 12px 0 0 12px;
            box-shadow: var(--wt-shadow-sheet); z-index: 30; overflow: hidden;
            transform: translate3d(0, 0, 0); will-change: transform;
        }
        .wt-app[data-wt-dark="true"] .wt-sheet-panel { background: var(--wt-card); }
        .wt-sheet-panel.wt-sheet-enter { animation: wt-sheet-in-right var(--wt-motion-sheet-in) var(--wt-ease-out) both; }
        .wt-sheet-panel.wt-sheet-leave { animation: wt-sheet-out-right var(--wt-motion-sheet-out) var(--wt-ease-standard) both; pointer-events: none; }
        /* ---------- shared resizable panel splitters ---------- */
        .wt-splitter {
            position: relative; display: flex; align-items: center; justify-content: center;
            cursor: col-resize; touch-action: none; outline: none; background: transparent; border-radius: 4px;
        }
        .wt-splitter-h { cursor: row-resize; }
        .wt-splitter-line { width: 1px; height: 100%; border-radius: 2px; background: var(--wt-splitter-active, transparent); }
        .wt-splitter-h .wt-splitter-line { width: 100%; height: 1px; }
        .wt-splitter:hover .wt-splitter-line,
        .wt-splitter:active .wt-splitter-line,
        .wt-splitter:focus-visible .wt-splitter-line { background: var(--wt-splitter-active, var(--wt-primary)); }
        .wt-splitter:focus-visible { background: var(--wt-primary-soft); }
        .wt-sheet-resizer-v { position: absolute; left: 0; top: 12px; bottom: 12px; width: 8px; z-index: 5; }
        .wt-sheet-resizer-h { display: none; }
        .wt-sheet-header { flex: none; padding: 18px 14px 14px 18px; border-bottom: 1px solid var(--wt-line); display: flex; align-items: flex-start; gap: 12px; background: transparent; }
        .wt-sheet-head-main { flex: 1; min-width: 0; display: flex; align-items: flex-start; gap: 12px; }
        .wt-sheet-icon { flex: none; width: 46px; height: 46px; display: flex; align-items: center; justify-content: center; border-radius: 11px; background: var(--wt-surface); border: 1px solid var(--wt-border-subtle); overflow: hidden; }
        .wt-sheet-icon .wt-app-icon.lg, .wt-sheet-icon .wt-app-glyph.lg { width: 38px; height: 38px; max-width: 38px; max-height: 38px; }
        .wt-sheet-title-block { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 4px; }
        .wt-sheet-title { font-size: 16px; font-weight: 650; letter-spacing: 0; line-height: 1.3; overflow-wrap: anywhere; white-space: normal; }
        .wt-sheet-sub { font-size: 12px; color: var(--wt-muted-fg); font-variant-numeric: tabular-nums; overflow-wrap: anywhere; }
        .wt-sheet-badges { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin-top: 7px; }
        .wt-sheet-actions { flex: none; display: flex; flex-wrap: wrap; gap: 7px; padding: 11px 18px 12px; border-bottom: 1px solid var(--wt-line); background: transparent; }
        .wt-sheet-actions .wt-btn { height: 28px; padding: 0 10px; border-radius: 6px; }
        .wt-sheet-body { flex: 1; min-height: 0; overflow: auto; padding: 15px 18px 24px; display: flex; flex-direction: column; gap: 14px; }
        .wt-sheet-section { display: flex; flex-direction: column; gap: 8px; }
        .wt-section-title { font-size: 12px; font-weight: 600; color: var(--wt-fg2); letter-spacing: 0.02em; padding: 0 2px; }
        .wt-detail-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; }
        .wt-sheet-panel .wt-detail-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
        .wt-detail-stat { padding: 10px 12px; border-radius: 9px; border: 1px solid var(--wt-border-subtle); background: var(--wt-surface); display: flex; flex-direction: column; gap: 3px; min-width: 0; }
        .wt-detail-stat-label { font-size: 11px; color: var(--wt-muted-fg); overflow: hidden; text-overflow: ellipsis; }
        .wt-detail-stat-value { font-size: 15px; font-weight: 400; color: var(--wt-fg2); letter-spacing: 0; font-variant-numeric: tabular-nums; overflow: hidden; text-overflow: ellipsis; }
        .wt-detail-stat-sub { font-size: 11px; color: var(--wt-muted-fg); white-space: normal; overflow-wrap: anywhere; line-height: 1.35; }
        .wt-detail-stat .wt-power { height: 22px; font-size: 13px; font-weight: 400; }
        .wt-info-card.wt-detail-card { padding: 13px 15px; gap: 10px; border: 1px solid var(--wt-border-subtle); border-radius: 10px; background: var(--wt-surface); }
        .wt-detail-card-head { display: flex; align-items: baseline; justify-content: space-between; gap: 8px; }
        .wt-detail-card-title { font-size: 13px; font-weight: 600; color: var(--wt-fg); }
        .wt-detail-card-sub { font-size: 11px; color: var(--wt-muted-fg); text-align: right; overflow-wrap: anywhere; }
        .wt-detail-spark { height: 62px; width: 100%; }
        .wt-sheet-card, .wt-sheet-body > .wt-info-card { padding: 13px 15px; border-radius: 10px; border: 1px solid var(--wt-border-subtle); background: var(--wt-surface); display: flex; flex-direction: column; gap: 9px; min-width: 0; overflow: hidden; flex: none; }
        .wt-sheet-card .wt-detail-card-head { padding-bottom: 2px; }
        .wt-kv-list { display: flex; flex-direction: column; }
        .wt-kv-row { display: flex; align-items: flex-start; justify-content: space-between; gap: 14px; padding: 6px 0; font-size: 12px; }
        .wt-kv-key { flex: none; width: 98px; color: var(--wt-muted-fg); font-size: 12px; }
        .wt-kv-value { flex: 1; min-width: 0; text-align: right; font-weight: 400; color: var(--wt-fg2); overflow-wrap: anywhere; white-space: normal; font-variant-numeric: tabular-nums; }
        .wt-kv-value.mono { font-family: "Cascadia Mono", "Cascadia Code", Consolas, monospace; font-size: 11px; }
        .wt-kv { display: flex; flex-direction: column; }
        .wt-mini-chart { height: 56px; display: flex; align-items: flex-end; gap: 1px; padding: 4px; border: none; border-radius: 6px; background: var(--wt-surface); }
        .wt-mini-bar { flex: 1; background: var(--wt-primary); border-radius: 1px 1px 0 0; }

        /* ---------- performance page ---------- */
        .wt-page-performance .wt-perf { flex: 1; min-height: 0; min-width: 0; display: flex; --wt-perf-side-w: 340px; --wt-perf-head-h: 50px; }
        .wt-perf-side {
            width: var(--wt-perf-side-w, 340px); min-width: 0; flex: none; display: flex; flex-direction: column;
            padding: 16px 10px 16px 16px; background: var(--wt-bg); overflow-y: auto; overflow-x: hidden;
        }
        .wt-res-head { height: var(--wt-perf-head-h, 50px); margin-bottom: 12px; display: flex; align-items: center; justify-content: space-between; padding: 0 6px; font-size: 12px; font-weight: 600; color: var(--wt-muted-fg); letter-spacing: 0.02em; }
        .wt-res-head text:last-child { font-weight: 500; color: var(--wt-muted-2); font-variant-numeric: tabular-nums; }
        .wt-res-list { flex: 1; min-height: 0; overflow: auto; overflow-x: hidden; display: flex; flex-direction: column; gap: 4px; }
        .wt-res-item {
            display: flex; align-items: center; gap: 10px; padding: 8px 10px; border-radius: 10px;
            border: none; cursor: pointer; width: 100%; min-width: 312px; min-height: 66px; box-sizing: border-box;
            user-select: none; touch-action: none; transform-origin: center;
            transition: transform var(--wt-motion-layout) var(--wt-ease-out), background-color var(--wt-motion-fast) var(--wt-ease-standard), box-shadow var(--wt-motion-base) var(--wt-ease-standard);
            will-change: transform;
        }
        .wt-res-item:hover { background: var(--wt-res-hover); }
        .wt-res-item.dragging { transition: none; }
        .wt-res-item.active { background: var(--wt-res-sel); border-color: transparent; box-shadow: inset 2.5px 0 0 var(--wt-primary); }
        .wt-app[data-wt-contrast="high"] .wt-res-item.active { outline: 2px solid var(--wt-primary); outline-offset: -2px; }
        .res-cpu { --res-color: #3b82f6; --res-soft: rgba(59, 130, 246, 0.12); }
        .res-mem { --res-color: #8b5cf6; --res-soft: rgba(139, 92, 246, 0.12); }
        .res-disk { --res-color: #10b981; --res-soft: rgba(16, 185, 129, 0.12); }
        .res-net { --res-color: #f59e0b; --res-soft: rgba(245, 158, 11, 0.14); }
        .res-gpu { --res-color: #06b6d4; --res-soft: rgba(6, 182, 212, 0.12); }
        .res-battery { --res-color: #22c55e; --res-soft: rgba(34, 197, 94, 0.12); }
        .res-bluetooth { --res-color: #3b82f6; --res-soft: rgba(59, 130, 246, 0.12); }
        .res-npu { --res-color: #6366f1; --res-soft: rgba(99, 102, 241, 0.12); }
        .wt-res-chart { width: 88px; height: 50px; flex: none; padding: 3px; border-radius: 8px; border: none; background: var(--wt-muted); overflow: hidden; }
        .wt-mini-chart-svg { display: block; width: 100%; height: 100%; }
        .wt-res-text { flex: 0 0 196px; width: 196px; min-width: 196px; display: flex; flex-direction: column; justify-content: center; gap: 4px; }
        .wt-res-top { display: flex; align-items: baseline; justify-content: space-between; gap: 6px; min-width: 0; flex-wrap: nowrap; }
        .wt-res-meta { display: flex; align-items: baseline; gap: 5px; min-width: 0; }
        .wt-res-name { flex: 1 1 auto; font-weight: 600; font-size: 13px; line-height: 1.25; min-width: 0; overflow-wrap: break-word; }
        .wt-app .wt-res-name { white-space: normal; overflow-wrap: break-word; }
        .wt-app .wt-res-sub { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; overflow-wrap: normal; }
        .wt-res-sub { flex: 1; min-width: 0; font-size: 11px; color: var(--wt-muted-fg); line-height: 1.3; }
        .wt-res-value { flex: 0 0 auto; font-size: 13px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; letter-spacing: 0; white-space: nowrap; }
        .wt-spark { height: 20px; width: 100%; }
        .wt-spark-svg { width: 100%; height: 100%; display: block; }
        .wt-perf-main { position: relative; z-index: 1; flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 12px; padding: 16px 18px 16px 10px; overflow: auto; background: var(--wt-bg); }
        .wt-perf-head { flex: none; display: flex; align-items: center; justify-content: space-between; gap: 8px 12px; padding: 0 2px; min-height: var(--wt-perf-head-h, 50px); flex-wrap: wrap; }
        .wt-perf-head-text { display: flex; flex-direction: column; gap: 2px; min-width: 0; flex: 1 1 240px; }
        .wt-perf-title-line { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
        .wt-perf-title { font-size: 20px; font-weight: 600; letter-spacing: -0.02em; line-height: 1.25; }
        .wt-perf-subtitle { font-size: 12px; color: var(--wt-muted-fg); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 100%; }
        .wt-perf-actions { display: flex; align-items: center; gap: 8px; padding-bottom: 2px; flex: none; }
        .wt-perf-overview { flex: 1 0 auto; min-height: 0; display: grid; grid-template-columns: minmax(0, 1fr) 12px var(--wt-perf-stats-w, 294px); gap: 0; align-items: stretch; }
        .wt-page-performance .wt-card { border-color: transparent; border-radius: 12px; background: var(--wt-elevated); }
        .wt-app[data-wt-dark="true"] .wt-page-performance .wt-card { background: linear-gradient(180deg, rgba(255, 255, 255, 0.035) 0%, rgba(255, 255, 255, 0.012) 36%, rgba(255, 255, 255, 0) 72%), var(--wt-card); }
        .wt-card.wt-chart-card { padding: 18px 20px 16px; gap: 8px; min-height: 0; overflow: hidden; }
        .wt-chart-head { flex: none; display: flex; align-items: flex-start; justify-content: space-between; gap: 8px 12px; margin-bottom: 4px; flex-wrap: wrap; }
        .wt-metric-head-left { display: flex; flex-direction: column; gap: 2px; min-width: 0; flex: 1 1 auto; }
        .wt-metric-head-right { flex: none; display: flex; align-items: center; gap: 8px 10px; padding-top: 4px; flex-wrap: wrap; max-width: 100%; }
        .wt-metric-label { font-size: 12px; color: var(--wt-muted-fg); }
        .wt-metric-big { font-size: 30px; font-weight: 400; color: var(--wt-fg2); letter-spacing: -0.02em; line-height: 1.08; font-variant-numeric: tabular-nums; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
        .wt-chart-wrap { flex: 1 0 auto; min-height: 0; display: flex; flex-direction: column; gap: 6px; }
        .wt-chart-plot { position: relative; flex: 1 0 auto; min-height: 176px; display: flex; gap: 0; }
        .wt-chart-yaxis { position: absolute; left: 0; top: 0; bottom: 0; z-index: 0; width: 40px; flex: none; display: flex; flex-direction: column; justify-content: space-between; align-items: flex-start; font-size: 10px; color: var(--wt-muted-2); padding: 2px 0; pointer-events: none; }
        .wt-chart-yaxis text { background: var(--wt-bg); padding: 0 2px; border-radius: 2px; line-height: 1.2; }
        .wt-chart-host { position: relative; z-index: 1; flex: 1 1 0; width: 0; min-height: 176px; min-width: 0; overflow: hidden; }
        .wt-chart-surface { position: relative; width: 100%; height: 100%; min-width: 0; overflow: hidden; }
        .wt-chart-overlay { position: absolute; left: 0; top: 0; width: 100%; height: 100%; cursor: crosshair; }
        .wt-chart-xaxis { display: flex; justify-content: space-between; padding-left: 0; font-size: 11px; color: var(--wt-muted-2); }
        .wt-chart-svg { display: block; width: 100%; height: 100%; }
        .wt-cores-block { flex: none; margin-top: 0; padding-top: 0; border-top: none; display: flex; flex-direction: column; gap: 8px; }
        .wt-cores-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; font-size: 12px; font-weight: 550; color: var(--wt-fg2); flex-wrap: wrap; }
        .wt-cores-head .wt-muted { font-weight: 400; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-cores-grid { display: grid; grid-template-columns: repeat(8, minmax(0, 1fr)); gap: 8px; }
        .wt-cores-block:not(.expanded) .wt-cores-grid { grid-template-columns: repeat(auto-fit, minmax(112px, 1fr)); }
        .wt-core { position: relative; height: 76px; padding: 6px 6px 5px; border-radius: 8px; border: 1px solid transparent; background: var(--wt-surface); display: flex; flex-direction: column; gap: 3px; min-width: 0; box-sizing: border-box; overflow: hidden; }
        .wt-core-top { position: relative; z-index: 1; display: flex; align-items: baseline; gap: 3px; min-width: 0; font-size: 10px; line-height: 1.2; }
        .wt-core-index-layer { position: absolute; inset: 0; z-index: 0; display: flex; align-items: center; justify-content: center; pointer-events: none; user-select: none; }
        .wt-core-index-svg { color: var(--wt-fg2); opacity: 0.24; width: 64%; height: 64%; max-width: 132px; max-height: 104px; flex: none; }
        .wt-core-freq { min-width: 0; color: var(--wt-muted-fg); font-size: 9.5px; letter-spacing: -0.01em; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-variant-numeric: tabular-nums; }
        .wt-core-util { flex: none; margin-left: auto; color: var(--wt-fg2); font-weight: 400; font-variant-numeric: tabular-nums; }
        .wt-core-chart { position: relative; z-index: 1; flex: 1; min-height: 0; min-width: 0; overflow: hidden; }
        .wt-core-chart-svg { position: relative; z-index: 1; }
        .wt-cores-block.expanded { flex: 1 1 auto; min-height: 0; margin-top: 0; padding-top: 0; border-top: none; overflow-y: auto; }
        .wt-cores-block.expanded .wt-cores-grid { flex: none; grid-template-columns: repeat(auto-fit, minmax(116px, 1fr)); gap: 8px; align-content: start; }
        .wt-cores-block.expanded .wt-core { height: 92px; padding: 7px 6px 6px; }
        .wt-cores-block.expanded .wt-core-top { font-size: 10px; gap: 3px; }
        .wt-cores-block.expanded .wt-core-freq { font-size: 9px; }
        .wt-numa-grid { flex: 1 0 auto; min-height: 0; display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
        .wt-numa-card { min-width: 0; display: flex; flex-direction: column; gap: 4px; padding: 12px; border-radius: 6px; border: none; background: var(--wt-surface); }
        .wt-numa-head { display: flex; justify-content: space-between; align-items: baseline; gap: 8px; }
        .wt-numa-title { font-size: 12px; font-weight: 600; }
        .wt-numa-val { font-size: 18px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; letter-spacing: -0.01em; }
        .wt-numa-sub { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-numa-host { position: relative; flex: 1 0 auto; min-height: 110px; margin-top: 4px; }
        .wt-extra-block { flex: none; margin-top: 6px; padding-top: 0; border-top: none; display: flex; flex-direction: column; gap: 8px; }
        .wt-extra-head { display: flex; align-items: center; justify-content: space-between; gap: 6px 10px; font-size: 12px; font-weight: 550; color: var(--wt-fg2); flex-wrap: wrap; }
        .wt-extra-head .wt-muted { font-weight: 400; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-subchart-host { position: relative; height: 90px; width: 100%; }
        .wt-comp-bar { display: flex; height: 12px; border-radius: 4px; overflow: hidden; background: var(--wt-surface); border: none; }
        .wt-comp-legend { display: flex; flex-wrap: wrap; gap: 6px 14px; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-comp-legend-item { display: inline-flex; align-items: center; gap: 5px; }
        .wt-comp-legend-value { color: var(--wt-fg2); font-weight: 400; font-variant-numeric: tabular-nums; }
        .wt-mem-seg { height: 100%; }
        .wt-mem-used { background: #8b5cf6; }
        .wt-mem-compressed { background: #6d28d9; }
        .wt-mem-reserved { background: rgba(161, 161, 170, 0.55); }
        .wt-mem-available { background: var(--wt-mem-available, #e4e4e7); }
        .wt-mem-bar-row { display: flex; flex-direction: column; gap: 4px; }
        .wt-mem-bar-top { display: flex; justify-content: space-between; gap: 10px; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-mem-bar-top text:last-child { color: var(--wt-fg2); font-weight: 400; font-variant-numeric: tabular-nums; }
        .wt-mem-bar { height: 7px; border-radius: 3px; background: var(--wt-muted); overflow: hidden; }
        .wt-mem-bar-fill { height: 100%; border-radius: 3px; background: var(--wt-primary); }
        .wt-gpu-dedicated { background: #06b6d4; }
        .wt-gpu-shared { background: #8b5cf6; }
        .wt-engine-chips { display: flex; flex-wrap: wrap; gap: 6px; }
        .wt-engine-chip { display: inline-flex; align-items: center; gap: 5px; height: 22px; padding: 0 8px; border-radius: 4px; border: none; background: var(--wt-surface); font-size: 11px; color: var(--wt-muted-fg); }
        .wt-engine-chip .wt-engine-dot { width: 5px; height: 5px; border-radius: 999px; background: #06b6d4; }
        .wt-engine-chip .wt-engine-val { color: var(--wt-fg2); font-weight: 400; font-variant-numeric: tabular-nums; }
        .wt-battery-extras { flex: none; display: flex; flex-direction: column; gap: 2px; }
        .wt-battery-tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(118px, 1fr)); gap: 8px; margin-top: 10px; }
        .wt-quick-tile { min-width: 0; padding: 9px 11px; border-radius: 6px; border: none; background: var(--wt-surface); display: flex; flex-direction: column; align-items: flex-start; gap: 2px; }
        .wt-quick-tile-value { font-size: 15px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; letter-spacing: 0; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-quick-tile-label { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-card.wt-stats-card { min-width: 0; min-height: 0; padding: 18px 18px 14px; gap: 4px; }
        .wt-stats-title { flex: none; font-size: 12px; font-weight: 650; color: var(--wt-muted-fg); letter-spacing: 0.04em; }
        .wt-stat-rows { flex: 1; min-height: 0; display: flex; flex-direction: column; justify-content: space-between; gap: 2px; overflow-y: auto; overflow-x: hidden; padding: 8px 0 6px; }
        .wt-stat-row { display: grid; grid-template-columns: minmax(0, 1fr) auto; align-items: center; column-gap: 12px; padding: 4px 0; font-size: 12.5px; min-width: 0; }
        .wt-sr-label { color: var(--wt-muted-fg); min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-sr-val { color: var(--wt-fg2); font-weight: 400; text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; justify-self: end; }
        .wt-stat-foot { flex: none; display: flex; align-items: flex-start; gap: 5px; margin-top: 6px; padding-top: 0; font-size: 11px; color: var(--wt-muted-2); }
        .wt-stat-foot text { white-space: normal; line-height: 1.4; }
        .wt-legend { display: flex; align-items: center; gap: 6px 12px; font-size: 12px; color: var(--wt-muted-fg); flex-wrap: wrap; }
        .wt-legend-item { display: inline-flex; align-items: center; gap: 5px; white-space: nowrap; }
        .wt-legend-dot { width: 7px; height: 7px; border-radius: 2px; flex: none; display: inline-block; }
        .wt-legend-value { color: var(--wt-fg2); font-weight: 400; font-variant-numeric: tabular-nums; }
        .wt-info-card { border: none; border-radius: 8px; background: var(--wt-surface); padding: 12px; display: flex; flex-direction: column; gap: 8px; min-width: 0; overflow: hidden; flex: none; }
        .wt-info-title { font-size: 13px; font-weight: 600; }
        .wt-info-table { width: 100%; border-collapse: collapse; font-size: 12px; table-layout: fixed; }
        .wt-info-table td { padding: 5px 0; vertical-align: top; overflow-wrap: anywhere; white-space: normal; }
        .wt-info-table td:first-child { color: var(--wt-muted-fg); width: 42%; }
        .wt-chip-row { display: flex; flex-wrap: wrap; gap: 4px; }
        .wt-health-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
        .wt-health-card { border: none; border-radius: 6px; background: var(--wt-surface); padding: 9px 10px; display: flex; flex-direction: column; gap: 2px; }
        .wt-health-label { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-health-value { font-size: 16px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; }
        .wt-smart-table { width: 100%; border-collapse: collapse; font-size: 11px; }
        .wt-smart-table th { text-align: left; color: var(--wt-muted-fg); font-weight: 500; padding: 3px 4px; }
        .wt-smart-table td { padding: 3px 4px; overflow-wrap: anywhere; }
        .wt-notice-box { padding: 8px 10px; border-radius: 6px; background: var(--wt-surface); color: var(--wt-muted-fg); font-size: 12px; line-height: 1.55; white-space: normal; }
        .wt-placeholder { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 10px; color: var(--wt-muted-fg); text-align: center; padding: 24px; }
        .wt-placeholder-title { font-size: 18px; font-weight: 650; color: var(--wt-fg); }
        .wt-placeholder-badge { font-size: 11px; padding: 2px 8px; border-radius: 999px; background: var(--wt-surface); color: var(--wt-muted-fg); }

        /* ---------- performance page (V18 visual system) ---------- */
        .wt-page-performance .wt-perf {
            flex: 1; min-height: 0; min-width: 0; display: flex; gap: 0;
            padding: 10px 18px; --wt-perf-side-w: 300px; --wt-perf-head-h: 38px;
        }
        /* 528px = ResizeConstraints.SidebarSplitterWidth (8) + SidebarMainMinWidth (520). */
        .wt-page-performance .wt-perf-side {            width: var(--wt-perf-side-w, 300px); min-width: 0; max-width: calc(100% - 528px); flex: none; display: flex; flex-direction: column;
            padding: 0; background: transparent; overflow: hidden;
        }
        .wt-page-performance .wt-res-list { flex: 1 1 0; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; gap: 4px; padding: 0; }
        .wt-page-performance .wt-res-item {
            display: flex; align-items: center; gap: 10px; padding: 5px 8px; border-radius: 6px; border: none;
            cursor: pointer; width: 100%; min-width: 0; flex: 1 1 0; height: auto; min-height: 48px; max-height: 76px; box-sizing: border-box;
            user-select: none; touch-action: none; transform-origin: center; overflow: hidden;
            transition: transform var(--wt-motion-layout) var(--wt-ease-out), background-color var(--wt-motion-fast) var(--wt-ease-standard), box-shadow var(--wt-motion-base) var(--wt-ease-standard);
            will-change: transform;
        }
        .wt-page-performance .wt-res-item:hover { background: var(--wt-res-hover); }
        .wt-page-performance .wt-res-item.dragging { transition: none; }
        .wt-page-performance .wt-res-item.active { background: var(--wt-res-sel); border-color: transparent; box-shadow: inset 2px 0 0 var(--wt-primary); }
        .wt-page-performance .wt-res-chart {
            flex: 0 0 30%; width: 30%; min-width: 64px; max-width: 104px; align-self: stretch; max-height: 56px; margin: auto 0;
            padding: 2px 0; box-sizing: border-box; border-radius: 6px; border: none; background: var(--wt-muted); overflow: hidden;
        }
        .wt-app[data-wt-dark="true"] .wt-page-performance .wt-res-chart { background: var(--wt-surface); }
        .wt-page-performance .wt-res-text { flex: 1 1 auto; width: auto; min-width: 0; min-height: 0; overflow: hidden; display: flex; flex-direction: column; justify-content: center; gap: 3px; }
        .wt-page-performance .wt-res-top { display: flex; align-items: flex-start; justify-content: space-between; gap: 8px; min-width: 0; flex-wrap: nowrap; }
        .wt-page-performance .wt-res-name { flex: 1 1 auto; font-weight: 600; font-size: 13px; line-height: 1.22; min-width: 0; overflow-wrap: break-word; }
        .wt-page-performance .wt-res-value { flex: 0 0 auto; font-size: 13px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; letter-spacing: 0; white-space: nowrap; padding-top: 1px; }
        .wt-page-performance .wt-res-sub { flex: 1; min-width: 0; font-size: 11px; color: var(--wt-muted-fg); line-height: 1.3; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-page-performance .wt-perf-side-splitter { flex: 0 0 8px; }
        .wt-page-performance .wt-perf-main {
            position: relative; z-index: 1; flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 12px;
            padding: 12px 16px 14px; overflow: hidden; background: var(--wt-bg); border-radius: 8px;
        }
        .wt-page-performance .wt-perf-main.is-detail { overflow-y: auto; scrollbar-width: none; }
        .wt-page-performance .wt-perf-head {
            flex: none; min-height: 38px; display: flex; align-items: center; padding: 0; flex-wrap: nowrap;
        }
        .wt-page-performance .wt-perf-head.is-gpu { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
        .wt-page-performance .wt-perf-head-main { flex: 1; display: flex; align-items: center; justify-content: space-between; gap: 12px; min-width: 0; padding: 0 2px; }
        .wt-page-performance .wt-perf-head-left { display: flex; align-items: center; gap: 10px; min-width: 0; }
        .wt-page-performance .wt-perf-title { font-size: 20px; font-weight: 600; letter-spacing: -0.02em; line-height: 1.2; margin: 0; flex: none; }
        .wt-page-performance .wt-perf-head-model { font-size: 15px; color: var(--wt-fg2); font-weight: 500; white-space: nowrap; min-width: 0; overflow: hidden; text-overflow: ellipsis; }
        .wt-page-performance .wt-perf-head-sub { font-size: 12px; color: var(--wt-muted-fg); white-space: nowrap; overflow: hidden; text-overflow: clip; min-width: 0; }
        .wt-page-performance .wt-perf-head-gpu { display: flex; flex-direction: column; align-items: flex-end; gap: 1px; line-height: 1.25; min-width: 0; text-align: right; flex: none; }
        .wt-page-performance .wt-perf-head-meta { font-size: 11.5px; color: var(--wt-muted-fg); white-space: nowrap; }
        .wt-page-performance .wt-perf-overview {
            flex: 1; min-height: 0; display: flex; flex-direction: column; gap: 10px; align-items: stretch;
        }
        .wt-page-performance .wt-card { border-color: transparent; border-radius: 0; background: transparent; box-shadow: none; }
        .wt-app[data-wt-dark="true"] .wt-page-performance .wt-card { background-image: none; }
        .wt-page-performance .wt-chart-head { flex: none; position: relative; z-index: 10; display: flex; align-items: flex-start; justify-content: space-between; gap: 8px 12px; margin-bottom: 0; padding: 2px 2px 0; flex-wrap: wrap; }
        .wt-page-performance .wt-chart-body { flex: 1 1 0; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 8px; padding: 0 2px; overflow: hidden; }
        .wt-page-performance .wt-chart-body.is-cores { overflow: hidden; }
        .wt-page-performance .wt-chart-tile {
            flex: 1 1 0; min-height: 0; min-width: 0; display: flex; flex-direction: column;
            padding: 0; background: transparent; border-radius: 0; overflow: hidden;
        }
        .wt-page-performance .wt-metric-head-left { display: flex; flex-direction: column; gap: 2px; min-width: 0; flex: 1 1 auto; }
        .wt-page-performance .wt-metric-head-right { flex: none; display: flex; align-items: center; gap: 8px 10px; padding-top: 2px; flex-wrap: wrap; max-width: 100%; }
        .wt-page-performance .wt-metric-value { position: relative; display: inline-flex; align-items: baseline; }
        .wt-page-performance .wt-metric-line { display: flex; align-items: baseline; margin-top: 2px; }
        .wt-page-performance .wt-metric-big { font-size: 30px; font-weight: 400; color: var(--wt-fg2); letter-spacing: -0.02em; line-height: 1.08; font-variant-numeric: tabular-nums; white-space: nowrap; }
        .wt-page-performance .wt-metric-tip {
            position: absolute; left: calc(100% + 10px); top: 50%; transform: translateY(-50%); display: none; align-items: center; min-height: 26px; padding: 4px 10px;
            border-radius: 6px; background: var(--wt-elevated); border: 1px solid var(--wt-border-subtle); color: var(--wt-fg2);
            font-size: 11.5px; line-height: 1.35; white-space: nowrap; box-shadow: var(--wt-shadow-lift); z-index: 8; pointer-events: none;
        }
        .wt-page-performance .wt-metric-tip::before { content: ""; position: absolute; left: -5px; top: calc(50% - 4px); width: 8px; height: 8px; background: var(--wt-elevated); border-left: 1px solid var(--wt-border-subtle); border-bottom: 1px solid var(--wt-border-subtle); transform: rotate(45deg); }
        .wt-page-performance .wt-metric-line:hover .wt-metric-tip { display: inline-flex; }
        .wt-page-performance .wt-chart-wrap { flex: 1 1 0; min-height: 0; display: flex; flex-direction: column; gap: 6px; }
        .wt-page-performance .wt-chart-plot { flex: 1 1 0; min-height: 0; display: flex; gap: 0; }
        .wt-page-performance .wt-chart-yaxis { position: absolute; left: 0; top: 0; bottom: 0; z-index: 0; width: 38px; flex: none; display: flex; flex-direction: column; justify-content: space-between; align-items: flex-start; font-size: 10.5px; color: var(--wt-muted-2); padding: 2px 0; pointer-events: none; }
        .wt-page-performance .wt-chart-yaxis text { background: var(--wt-bg); padding: 0 2px; border-radius: 2px; line-height: 1.2; }
        .wt-page-performance .wt-chart-host { position: relative; z-index: 1; flex: 1 1 0; width: 0; min-height: 0; min-width: 0; overflow: hidden; }
        .wt-page-performance .wt-chart-xaxis { display: flex; justify-content: space-between; padding-left: 0; font-size: 11px; color: var(--wt-muted-2); }
        .wt-page-performance .wt-cores-block.expanded { flex: 1 1 0; min-height: 0; display: flex; flex-direction: column; overflow: hidden; }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid {
            flex: 1 1 0; min-height: 0; height: 100%; display: grid; grid-template-columns: repeat(8, minmax(0, 1fr));
            grid-auto-rows: minmax(0, 1fr); gap: 8px; align-content: stretch;
        }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-1 { grid-template-columns: minmax(0, 1fr); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-2 { grid-template-columns: repeat(2, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-3 { grid-template-columns: repeat(3, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-4 { grid-template-columns: repeat(4, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-5 { grid-template-columns: repeat(5, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-6 { grid-template-columns: repeat(6, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-7 { grid-template-columns: repeat(7, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-8 { grid-template-columns: repeat(8, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-9 { grid-template-columns: repeat(9, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-10 { grid-template-columns: repeat(10, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-11 { grid-template-columns: repeat(11, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-12 { grid-template-columns: repeat(12, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-13 { grid-template-columns: repeat(13, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-14 { grid-template-columns: repeat(14, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-15 { grid-template-columns: repeat(15, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-16 { grid-template-columns: repeat(16, minmax(0, 1fr)); }
        .wt-page-performance .wt-cores-virtual-head { flex: none; display: flex; align-items: baseline; justify-content: space-between; gap: 10px; padding: 0 2px; font-size: 12px; font-weight: 550; color: var(--wt-fg2); }
        .wt-page-performance .wt-cores-virtual-meta { font-weight: 400; font-size: 11px; color: var(--wt-muted-fg); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-page-performance .wt-cores-scroll { flex: 1 1 0; min-height: 0; overflow-y: auto; overflow-x: hidden; }
        .wt-page-performance .wt-cores-virtual-canvas { position: relative; width: 100%; }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.is-virtual {
            position: absolute; left: 0; right: 0; flex: none; height: auto; min-height: 0;
            grid-template-columns: repeat(8, minmax(0, 1fr)); grid-auto-rows: 96px; gap: 8px; align-content: start;
        }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.is-virtual .wt-core { height: 96px; padding: 7px 8px 6px; border-radius: 6px; background: var(--wt-surface); gap: 4px; }
        .wt-page-performance .wt-cores-block.expanded .wt-core { height: 100%; max-height: none; min-height: 0; padding: 7px 8px 6px; border-radius: 6px; background: var(--wt-surface); gap: 4px; }
        .wt-page-performance .wt-cores-block.expanded .wt-core-top { font-size: 10.5px; gap: 5px; }
        .wt-page-performance .wt-cores-block.expanded .wt-core-freq { color: var(--wt-muted-fg); font-size: 10px; }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-2 .wt-core-top,
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-3 .wt-core-top,
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-4 .wt-core-top { font-size: 12px; gap: 7px; }
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-2 .wt-core-freq,
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-3 .wt-core-freq,
        .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.cols-4 .wt-core-freq { font-size: 11px; }
        .wt-page-performance .wt-core-util { color: var(--wt-fg2); font-weight: 400; }
        .wt-page-performance .wt-core-chart { flex: 1; min-height: 0; min-width: 0; overflow: hidden; }
        .wt-page-performance .wt-stats-card {
            flex: none; min-height: 0; min-width: 0; padding: 2px; display: grid;
            grid-template-columns: minmax(0, 1.3fr) minmax(220px, 320px); gap: 16px 34px; align-items: start;
            background: transparent; border-radius: 0; border: none; overflow: hidden;
        }
        .wt-page-performance .wt-stat-rows { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px 28px; align-content: start; padding: 0; overflow: visible; }
        .wt-page-performance .wt-stats-card.is-memory .wt-stat-rows { grid-template-columns: minmax(0, 1.15fr) minmax(0, 1fr); }
        .wt-page-performance .wt-stats-card.is-gpu .wt-stat-row:nth-child(5) { grid-column: 2; }
        .wt-page-performance .wt-stat-row { display: flex; flex-direction: column; align-items: flex-start; gap: 2px; padding: 0; min-width: 0; }
        .wt-page-performance .wt-sr-label { color: var(--wt-muted-fg); font-size: 12px; font-weight: 400; line-height: 1.25; white-space: nowrap; min-width: 0; overflow: visible; text-overflow: clip; }
        .wt-page-performance .wt-sr-label.has-swatch { display: flex; align-items: center; gap: 6px; }
        .wt-page-performance .wt-stat-swatch { width: 2.5px; height: 12px; border-radius: 999px; flex: none; display: inline-block; }
        .wt-page-performance .wt-stat-swatch.swatch-send { background: #f59e0b; }
        .wt-page-performance .wt-stat-swatch.swatch-receive { background: #3b82f6; }
        .wt-page-performance .wt-sr-val { color: var(--wt-fg2); font-size: 24px; font-weight: 400; line-height: 1.15; letter-spacing: -0.01em; text-align: left; font-variant-numeric: tabular-nums; white-space: nowrap; justify-self: start; }
        .wt-page-performance .wt-stats-card.is-network .wt-sr-val { font-size: 28px; }
        .wt-page-performance .wt-sr-alt { color: var(--wt-muted-fg); font-size: 12px; font-weight: 400; line-height: 1.2; white-space: nowrap; font-variant-numeric: tabular-nums; margin-top: 1px; }
        .wt-page-performance .wt-res-bt-tile {
            flex: 0 0 30%; width: 30%; min-width: 64px; max-width: 104px; align-self: stretch; max-height: 56px; margin: auto 0;
            display: flex; align-items: center; justify-content: center; border-radius: 6px; border: none;
            background: rgba(59, 130, 246, 0.14); color: #3b82f6; box-sizing: border-box;
        }
        .wt-app[data-wt-dark="true"] .wt-page-performance .wt-res-bt-tile { background: rgba(59, 130, 246, 0.18); color: #7aa9ff; }
        .wt-page-performance .wt-perf-head-main.is-bluetooth { flex-direction: column; align-items: stretch; gap: 2px; }
        .wt-page-performance .wt-perf-head-pair { display: flex; align-items: baseline; justify-content: space-between; gap: 12px; min-width: 0; }
        .wt-page-performance .wt-perf-head-pair .wt-perf-head-left { flex: none; }
        .wt-page-performance .wt-perf-head-pair .wt-perf-head-model { flex: 0 1 auto; text-align: right; min-width: 0; }
        .wt-page-performance .wt-perf-head-pair .wt-perf-head-sub { flex: 1 1 auto; }
        .wt-page-performance .wt-perf-head-pair .wt-perf-head-sub.is-count { flex: 0 0 auto; text-align: right; font-variant-numeric: tabular-nums; }
        .wt-page-performance .wt-perf-overview.is-bluetooth {
            display: grid; grid-template-columns: minmax(0, 1fr); grid-template-rows: minmax(0, 1fr) auto; gap: 12px; overflow: hidden;
        }
        .wt-page-performance .wt-bt-device-card { min-height: 0; display: flex; flex-direction: column; padding: 4px 2px 0; overflow: hidden; }
        .wt-page-performance .wt-bt-device-list { flex: 1 1 0; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; gap: 4px; padding: 0 2px 4px; }
        .wt-page-performance .wt-bt-device {
            display: flex; align-items: center; gap: 10px; min-height: 48px; padding: 6px 10px; border-radius: 6px;
            background: var(--wt-surface); min-width: 0; box-sizing: border-box;
        }
        .wt-page-performance .wt-bt-device:hover { background: var(--wt-res-hover); }
        .wt-page-performance .wt-bt-dot { width: 8px; height: 8px; border-radius: 999px; flex: none; background: var(--wt-muted-2); box-sizing: border-box; }
        .wt-page-performance .wt-bt-dot.is-connected { background: var(--wt-success, #22c55e); }
        .wt-page-performance .wt-bt-dot.is-disconnected { background: var(--wt-muted-2); }
        .wt-page-performance .wt-bt-dot.is-unknown { background: transparent; border: 1.5px solid var(--wt-muted-2); }
        .wt-page-performance .wt-bt-device-text { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .wt-page-performance .wt-bt-device-name { font-size: 13px; font-weight: 600; color: var(--wt-fg); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-page-performance .wt-bt-device-meta { display: flex; align-items: center; gap: 4px; min-width: 0; font-size: 11.5px; color: var(--wt-muted-fg); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-page-performance .wt-bt-address { font-family: ui-monospace, SFMono-Regular, Consolas, "Liberation Mono", monospace; font-variant-numeric: tabular-nums; }
        .wt-page-performance .wt-bt-device-status { flex: none; font-size: 12px; color: var(--wt-muted-fg); white-space: nowrap; }
        .wt-page-performance .wt-bt-device-side { flex: none; display: flex; flex-direction: column; align-items: flex-end; gap: 2px; }
        .wt-page-performance .wt-bt-battery { display: inline-flex; align-items: center; gap: 4px; font-size: 11px; color: var(--wt-fg2); font-variant-numeric: tabular-nums; white-space: nowrap; line-height: 1.2; }
        .wt-page-performance .wt-bt-battery.is-unknown { color: var(--wt-muted-2); }
        .wt-page-performance .wt-bt-battery .wt-ico { flex: none; }
        .wt-page-performance .wt-bt-device-status.is-connected { color: var(--wt-success, #22c55e); font-weight: 500; }
        .wt-page-performance .wt-bt-device-status.is-disconnected { color: var(--wt-muted-fg); }
        .wt-page-performance .wt-bt-device-status.is-unknown { color: var(--wt-muted-2); }
        .wt-page-performance .wt-bt-empty { display: flex; align-items: center; justify-content: center; flex: 1 1 auto; min-height: 120px; color: var(--wt-muted-fg); font-size: 12.5px; }
        .wt-page-performance .wt-hw-rows { display: flex; flex-direction: column; gap: 4px; margin-top: 0; min-width: 0; }
        .wt-page-performance .wt-hw-row { display: flex; align-items: baseline; justify-content: space-between; gap: 14px; padding: 0; min-width: 0; }
        .wt-page-performance .wt-hw-label { font-size: 12px; font-weight: 400; color: var(--wt-muted-fg); white-space: nowrap; min-width: 0; flex: none; }
        .wt-page-performance .wt-hw-label::after { content: ":"; }
        .wt-page-performance .wt-hw-val { font-size: 13px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; white-space: normal; overflow-wrap: anywhere; text-align: right; min-width: 0; }
        .wt-page-performance .wt-hw-row.is-ipv6 .wt-hw-val { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-size: 11px; letter-spacing: -0.02em; }
        .wt-page-performance .wt-kv-value.is-ipv6 { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-size: 11px; letter-spacing: -0.02em; }
        .wt-page-performance .wt-extra-block { flex: none; margin-top: 2px; padding-top: 0; border-top: none; display: flex; flex-direction: column; gap: 8px; min-height: 0; }
        .wt-page-performance .wt-extra-block.wt-extra-chart { flex: 1 1 0; overflow: hidden; }
        .wt-page-performance .wt-extra-block.wt-extra-chart .wt-extra-head { flex: none; }
        .wt-page-performance .wt-subchart-host { flex: 1 1 0; height: auto; min-height: 0; }
        .wt-page-performance .wt-battery-extras { flex: 1 1 0; min-height: 0; overflow: hidden; display: flex; flex-direction: column; gap: 2px; }
        .wt-page-performance .wt-battery-extras .wt-extra-block { flex: 1 1 0; overflow: hidden; }
        .wt-page-performance .wt-battery-tiles { flex: none; }
        .wt-page-performance .wt-quick-tile { border-radius: 6px; background: var(--wt-surface); }
        .wt-page-performance .wt-numa-card { border-radius: 6px; background: transparent; }
        .wt-page-performance .wt-numa-grid { flex: 1 1 auto; gap: 8px; }
        .wt-page-performance .wt-gpu-overview { position: relative; flex: 1; min-height: 0; min-width: 0; display: flex; flex-direction: column; gap: 8px; padding: 0 2px; overflow: hidden; }
        .wt-page-performance .wt-gpu-block { flex: 1 1 0; min-height: 0; min-width: 0; display: flex; flex-direction: column; gap: 5px; position: relative; }
        .wt-page-performance .wt-gpu-block:nth-child(1) { flex-grow: 2.1; }
        .wt-page-performance .wt-gpu-chart-row { flex: none; display: flex; align-items: center; justify-content: space-between; gap: 12px; min-height: 24px; }
        .wt-page-performance .wt-gpu-chart-title { font-size: 12.5px; font-weight: 550; color: var(--wt-fg2); }
        .wt-page-performance .wt-gpu-chart-cap { font-size: 12px; color: var(--wt-muted-fg); font-variant-numeric: tabular-nums; white-space: nowrap; }
        .wt-page-performance .wt-gpu-engines-grid {
            flex: 1 1 0; min-height: 0; min-width: 0; display: grid; grid-template-columns: repeat(2, minmax(0, 1fr));
            grid-auto-rows: minmax(0, 1fr); gap: 8px; align-content: stretch;
        }
        .wt-page-performance .wt-gpu-engines-grid.cols-1 { grid-template-columns: minmax(0, 1fr); }
        .wt-page-performance .wt-gpu-engines-grid.cols-2 { grid-template-columns: repeat(2, minmax(0, 1fr)); }
        .wt-page-performance .wt-gpu-engine-card {
            position: relative; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 3px; padding: 5px 7px 4px;
            border-radius: 6px; background: transparent; overflow: hidden;
        }
        .wt-page-performance .wt-gpu-engine-card.menu-open { overflow: visible; z-index: 22; }
        .wt-page-performance .wt-gpu-engine-card.is-single { padding: 8px 10px 6px; gap: 6px; }
        .wt-page-performance .wt-gpu-engine-card.is-single .wt-gpu-engine-select { height: 26px; font-size: 14px; gap: 4px; }
        .wt-page-performance .wt-gpu-engine-card.is-single .wt-gpu-engine-val { font-size: 22px; }
        .wt-page-performance .wt-gpu-engine-card.is-single .wt-gpu-engine-menu { top: 32px; }
        .wt-page-performance .wt-gpu-engine-head { flex: none; display: flex; align-items: center; justify-content: space-between; gap: 8px; min-width: 0; }
        .wt-page-performance .wt-gpu-engine-select {
            display: inline-flex; align-items: center; gap: 3px; min-width: 0; max-width: 100%; height: 22px; padding: 0 5px 0 2px; margin-left: -2px;
            border-radius: 4px; border: none; background: transparent; color: var(--wt-fg2); cursor: pointer; font-size: 12px; font-weight: 550;
        }
        .wt-page-performance .wt-gpu-engine-select:hover, .wt-page-performance .wt-gpu-engine-select.open { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-page-performance .wt-gpu-engine-select .wt-ico { flex: none; color: var(--wt-muted-fg); }
        .wt-page-performance .wt-gpu-engine-select-name { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-page-performance .wt-gpu-engine-val { flex: none; font-size: 15px; font-weight: 400; letter-spacing: -0.01em; color: var(--wt-fg2); font-variant-numeric: tabular-nums; white-space: nowrap; }
        .wt-page-performance .wt-gpu-engine-plot { position: relative; flex: 1 1 0; min-width: 0; min-height: 0; overflow: hidden; }
        .wt-page-performance .wt-gpu-engine-menu {
            position: absolute; left: 4px; top: 28px; display: grid; grid-auto-flow: column; gap: 1px 4px; padding: 4px;
            border-radius: 8px; background: var(--wt-elevated); border: 1px solid var(--wt-border-strong);
            box-shadow: var(--wt-shadow-pop); z-index: 24;
        }
        .wt-page-performance .wt-gpu-engine-menu.align-right { left: auto; right: 4px; }
        .wt-page-performance .wt-gpu-engine-menu.cols-1 { width: 232px; grid-template-columns: minmax(0, 1fr); }
        .wt-page-performance .wt-gpu-engine-menu.cols-2 { width: 396px; grid-template-columns: repeat(2, minmax(0, 1fr)); }
        .wt-page-performance .wt-gpu-engine-menu.cols-3 { width: 560px; grid-template-columns: repeat(3, minmax(0, 1fr)); }
        .wt-page-performance .wt-gpu-engine-item {
            min-width: 0; min-height: 27px; display: flex; align-items: center; justify-content: space-between; gap: 10px; padding: 0 8px;
            border-radius: 4px; font-size: 12px; color: var(--wt-fg2); cursor: pointer;
        }
        .wt-page-performance .wt-gpu-engine-item-name { flex: 1 1 auto; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-page-performance .wt-gpu-engine-item:hover { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-page-performance .wt-gpu-engine-item.active { background: var(--wt-sel); color: var(--wt-fg); font-weight: 600; }
        .wt-page-performance .wt-gpu-engine-item-val { flex: none; color: var(--wt-muted-fg); font-variant-numeric: tabular-nums; font-weight: 400; }
        .wt-page-performance .wt-gpu-engine-item.active .wt-gpu-engine-item-val { color: var(--wt-primary); }
        .wt-page-performance .wt-gpu-mem-plot { position: relative; flex: 1 1 0; min-height: 0; height: auto; width: 100%; overflow: hidden; }

        /* ---------- overlays ---------- */
        .wt-overlay { position: absolute; inset: 0; z-index: 50; display: flex; align-items: center; justify-content: center; background: var(--wt-scrim); }
        .wt-overlay.palette { align-items: flex-start; padding-top: 9vh; background: var(--wt-scrim-soft); }
        .wt-dialog {
            width: min(520px, 92%); max-height: 88%; display: flex; flex-direction: column; overflow: hidden;
            border-radius: 12px; border: 1px solid var(--wt-border-subtle); background: var(--wt-elevated); color: var(--wt-card-fg);
            box-shadow: var(--wt-shadow-pop);
        }
        .wt-dialog.wide { width: min(680px, 94%); }
        .wt-dialog.wt-dialog-confirm { width: min(440px, 92%); }
        .wt-dialog-header { flex: none; padding: 18px 16px 14px 20px; display: flex; align-items: flex-start; gap: 12px; border-bottom: 1px solid var(--wt-line); }
        .wt-dialog-head-main { flex: 1; min-width: 0; display: flex; align-items: flex-start; gap: 12px; }
        .wt-dialog-icon { width: 32px; height: 32px; border-radius: 8px; background: var(--wt-primary-soft); color: var(--wt-primary); display: flex; align-items: center; justify-content: center; flex: none; }
        .wt-dialog-icon.danger { background: var(--wt-danger-soft); color: var(--wt-danger); }
        .wt-dialog-heading { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .wt-dialog-title { font-size: 15px; font-weight: 650; line-height: 1.35; }
        .wt-dialog-desc { font-size: 12px; color: var(--wt-muted-fg); white-space: normal; line-height: 1.5; }
        .wt-dialog-body { padding: 16px 20px 18px; overflow: auto; display: flex; flex-direction: column; gap: 12px; }
        .wt-dialog-card { background: var(--wt-surface); border-radius: 8px; padding: 12px 14px; display: flex; flex-direction: column; gap: 4px; min-width: 0; }
        .wt-dialog-body > .wt-field-row { background: var(--wt-surface); border-radius: 8px; padding: 10px 12px; gap: 14px; }
        .wt-form-field { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
        .wt-dialog-footer { flex: none; padding: 12px 16px 14px 20px; display: flex; align-items: center; justify-content: space-between; gap: 10px; border-top: 1px solid var(--wt-line); flex-wrap: wrap; }
        .wt-dialog-footer-left { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; min-width: 0; }
        .wt-dialog-footer-right { margin-left: auto; display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
        .wt-dialog.wt-dialog-confirm .wt-dialog-header { border-bottom: none; padding: 22px 20px 16px; }
        .wt-dialog.wt-dialog-confirm .wt-dialog-footer { padding-top: 14px; }
        .wt-menu {
            position: absolute; z-index: 65; min-width: 204px; max-width: 320px; max-height: 72%;
            overflow-y: auto; overflow-x: hidden; padding: 5px; display: flex; flex-direction: column; gap: 1px;
            border: 1px solid var(--wt-border-subtle); border-radius: 8px; background: var(--wt-elevated); color: var(--wt-card-fg);
            box-shadow: var(--wt-shadow-pop);
        }
        .wt-menu-item { min-height: 30px; padding: 5px 10px; border-radius: 5px; display: flex; align-items: center; gap: 8px; font-size: 13px; cursor: pointer; white-space: normal; overflow-wrap: anywhere; }
        .wt-menu-item text { flex: 1 1 auto; min-width: 0; white-space: normal; overflow-wrap: anywhere; }
        .wt-menu-item:hover { background: var(--wt-hover); }
        .wt-menu-item.disabled { opacity: 0.5; cursor: default; }
        .wt-menu-item.disabled:hover { background: transparent; }
        .wt-menu-item.destructive { color: var(--wt-danger); }
        .wt-menu-shortcut { margin-left: auto; font-size: 11px; color: var(--wt-muted-fg); flex: none; }
        .wt-menu-reason { font-size: 10px; color: var(--wt-muted-fg); margin-left: 4px; }
        .wt-menu-check { color: var(--wt-primary); flex: none; }
        .wt-menu-check-space { width: 14px; height: 14px; flex: none; }
        .wt-menu-group { display: flex; flex-direction: column; gap: 1px; padding-left: 10px; }
        .wt-menu-sep { height: 1px; background: var(--wt-line); margin: 4px 8px; }
        .wt-menu-title { font-size: 11px; color: var(--wt-muted-fg); padding: 4px 10px 2px; }
        .wt-palette { width: min(720px, 94%); max-height: min(82vh, 680px); display: flex; flex-direction: column; overflow: hidden; border-radius: 14px; border: 1px solid var(--wt-border-subtle); background: var(--wt-elevated); color: var(--wt-card-fg); box-shadow: var(--wt-shadow-pop); }
        .wt-palette-input-row { height: 56px; flex: none; padding: 0 16px; display: flex; align-items: center; gap: 10px; border-bottom: 1px solid var(--wt-line); }
        .wt-palette-input-row .wt-ico { color: var(--wt-muted-2); }
        .wt-palette-input { flex: 1 1 auto; min-width: 0; height: 100%; padding: 0; border: none; outline: none; background: transparent; color: var(--wt-fg); font-size: 15px; }
        .wt-palette-clear { width: 24px; height: 24px; border-radius: 5px; flex: none; display: flex; align-items: center; justify-content: center; color: var(--wt-muted-fg); cursor: pointer; }
        .wt-palette-clear:hover { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-palette-scopes { flex: none; display: flex; align-items: center; gap: 4px; padding: 8px 12px; border-bottom: 1px solid var(--wt-line); background: var(--wt-surface); overflow-x: auto; overflow-y: hidden; scrollbar-width: none; }
        .wt-palette-scopes::-webkit-scrollbar { display: none; }
        .wt-palette-scope { height: 26px; padding: 0 9px; border-radius: 6px; display: inline-flex; align-items: center; gap: 5px; flex: none; font-size: 12px; color: var(--wt-muted-fg); cursor: pointer; white-space: nowrap; }
        .wt-palette-scope:hover { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-palette-scope.active { background: var(--wt-sel); color: var(--wt-fg); font-weight: 600; }
        .wt-palette-scope .wt-ico { color: inherit; }
        .wt-palette-list { flex: 1 1 auto; min-height: 0; max-height: none; overflow-y: auto; overflow-x: hidden; padding: 6px 8px 8px; display: flex; flex-direction: column; gap: 1px; }
        .wt-palette-group { display: flex; align-items: center; justify-content: space-between; font-size: 11px; font-weight: 600; color: var(--wt-muted-fg); padding: 9px 8px 4px; letter-spacing: 0.02em; }
        .wt-palette-group:first-child { padding-top: 4px; }
        .wt-palette-group-count { font-weight: 400; color: var(--wt-muted-2); font-variant-numeric: tabular-nums; }
        .wt-palette-item { min-height: 46px; padding: 6px 10px; border-radius: 8px; display: flex; align-items: center; gap: 11px; font-size: 13px; cursor: pointer; color: var(--wt-fg2); }
        .wt-palette-item:hover { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-palette-item.active { background: var(--wt-sel); color: var(--wt-fg); box-shadow: inset 2.5px 0 0 var(--wt-primary); }
        .wt-palette-icon-box { width: 30px; height: 30px; border-radius: 7px; flex: none; display: flex; align-items: center; justify-content: center; background: var(--wt-surface); color: var(--wt-muted-fg); }
        .wt-palette-item.active .wt-palette-icon-box { background: var(--wt-card); color: var(--wt-primary); }
        .wt-palette-main { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .wt-palette-title { font-size: 13px; font-weight: 550; line-height: 1.35; color: var(--wt-fg); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-palette-sub { font-size: 11.5px; line-height: 1.35; color: var(--wt-muted-fg); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-palette-meta { margin-left: auto; flex: none; max-width: 190px; font-size: 11px; color: var(--wt-muted-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-variant-numeric: tabular-nums; }
        .wt-palette-empty { padding: 34px 20px 38px; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 7px; text-align: center; }
        .wt-palette-empty-icon { width: 42px; height: 42px; border-radius: 11px; background: var(--wt-surface); color: var(--wt-muted-fg); display: flex; align-items: center; justify-content: center; margin-bottom: 3px; }
        .wt-palette-empty-title { font-size: 13.5px; font-weight: 600; color: var(--wt-fg); white-space: normal; }
        .wt-palette-empty-desc { font-size: 12px; line-height: 1.55; color: var(--wt-muted-fg); white-space: normal; max-width: 480px; }
        .wt-palette-foot { height: 36px; flex: none; display: flex; align-items: center; gap: 6px; padding: 0 14px; border-top: 1px solid var(--wt-line); background: var(--wt-muted); font-size: 11px; color: var(--wt-muted-fg); }
        .wt-palette-foot-left, .wt-palette-foot-right { display: flex; align-items: center; gap: 5px; min-width: 0; }
        .wt-palette-foot-right { margin-left: auto; flex: none; font-variant-numeric: tabular-nums; white-space: nowrap; }
        .wt-palette-foot .wt-kbd { height: 17px; padding: 0 4px; font-size: 10px; }
        .wt-palette-foot-left text { margin-right: 4px; white-space: nowrap; }
        .wt-toast-region { position: absolute; left: 16px; right: 16px; bottom: 44px; z-index: 80; display: flex; justify-content: center; pointer-events: none; }
        .wt-toast { display: flex; align-items: center; gap: 9px; width: min(920px, 100%); box-sizing: border-box; min-height: 40px; padding: 9px 16px; border-radius: 8px; background: var(--wt-fg); color: var(--wt-bg); font-size: 12.5px; line-height: 1.5; box-shadow: var(--wt-shadow-pop); white-space: normal; pointer-events: auto; }
        .wt-toast .wt-ico { flex: none; }
        .wt-toast text { flex: 1; min-width: 0; }
        .wt-toast .wt-toast-action { flex: none; height: 26px; padding: 0 9px; border-radius: 5px; background: rgba(255, 255, 255, 0.18); color: inherit; }
        .wt-toast .wt-toast-action:hover { background: rgba(255, 255, 255, 0.28); color: inherit; }
        .wt-toast .wt-icon-btn { flex: none; width: 24px; height: 24px; color: inherit; }
        .wt-toast .wt-icon-btn:hover { background: rgba(255, 255, 255, 0.2); color: inherit; }
        .wt-toast.error { background: var(--wt-destructive); color: #ffffff; }
        .wt-toast.warning { background: #b45309; color: #ffffff; }
        .wt-toast.success { background: #15803d; color: #ffffff; }
        .wt-appmenu { position: absolute; top: 44px; right: 8px; width: 280px; max-height: 82%; }
        .wt-classic-menu { position: absolute; top: 30px; left: 8px; width: 240px; max-height: calc(100vh - 48px); }
        .wt-settings { position: relative; width: 1120px; height: 720px; max-width: 94%; max-height: 90%; display: flex; flex-direction: column; overflow: hidden; border-radius: 12px; border: 1px solid var(--wt-border-subtle); background: var(--wt-elevated); color: var(--wt-card-fg); box-shadow: var(--wt-shadow-pop); }
        .wt-settings-body { flex: 1; min-height: 0; display: flex; background: var(--wt-bg); }
        .wt-settings-nav { width: 224px; flex: none; padding: 14px 10px; display: flex; flex-direction: column; gap: 2px; border-right: 1px solid var(--wt-line); background: var(--wt-card); overflow-y: auto; overflow-x: hidden; }
        .wt-settings-nav-item { height: 36px; padding: 0 11px; border-radius: 7px; display: flex; align-items: center; gap: 9px; font-size: 13px; color: var(--wt-muted-fg); cursor: pointer; box-sizing: border-box; overflow: hidden; }
        .wt-settings-nav-item text { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-settings-nav-item:hover { background: var(--wt-hover); color: var(--wt-fg); }
        .wt-settings-nav-item.active { background: var(--wt-primary-soft); color: var(--wt-fg); font-weight: 600; border: none; box-shadow: inset 2.5px 0 0 var(--wt-primary); }
        .wt-settings-nav-item .wt-ico { color: inherit; opacity: 0.85; }
        .wt-settings-scroll { flex: 1; min-width: 0; min-height: 0; overflow-y: auto; overflow-x: hidden; padding: 26px 28px 44px; scroll-behavior: smooth; }
        .wt-settings-section { max-width: 760px; margin: 0 auto 30px; display: flex; flex-direction: column; gap: 14px; }
        .wt-settings-section:last-child { margin-bottom: 4px; }
        .wt-settings-section-head { display: flex; align-items: flex-start; gap: 0; }
        .wt-settings-section-title-block { flex: 1 1 0; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .wt-settings-section-title { font-size: 19px; font-weight: 650; letter-spacing: -0.01em; line-height: 1.25; color: var(--wt-fg); }
        .wt-settings-section-desc { font-size: 12px; color: var(--wt-muted-fg); line-height: 1.5; white-space: normal; overflow-wrap: anywhere; }
        .wt-settings-section-body { display: flex; flex-direction: column; gap: 6px; }
        .wt-settings-section-body > .wt-field-row { background: var(--wt-card); border-radius: 8px; padding: 12px 14px; gap: 16px; }
        .wt-settings .wt-btn { white-space: normal; }
        .wt-settings .wt-notice-box { overflow-wrap: anywhere; min-width: 0; max-width: 100%; }
        .wt-settings-section-body > .wt-notice-box { background: var(--wt-card); }
        .wt-app[data-wt-dark="true"] .wt-settings-nav { background: var(--wt-bg); border-right-color: var(--wt-border-subtle); }
        .wt-app[data-wt-dark="true"] .wt-settings,
        .wt-app[data-wt-dark="true"] .wt-settings-footer { background: var(--wt-bg); }
        .wt-app[data-wt-dark="true"] .wt-settings-footer { border-top-color: var(--wt-border-subtle); }
        .wt-app[data-wt-dark="true"] .wt-settings-section-body > .wt-field-row,
        .wt-app[data-wt-dark="true"] .wt-settings-list-card,
        .wt-app[data-wt-dark="true"] .wt-settings-section-body > .wt-notice-box,
        .wt-app[data-wt-dark="true"] .wt-settings-section-body > .wt-hist-settings-card,
        .wt-app[data-wt-dark="true"] .wt-settings-section-body > .wt-rule-editor,
        .wt-app[data-wt-dark="true"] .wt-settings-section-body > .wt-rule-row,
        .wt-app[data-wt-dark="true"] .wt-settings-section-body > .wt-about-card { border: 1px solid var(--wt-border-subtle); }
        .wt-settings-section-body > .wt-hist-settings-card,
        .wt-settings-section-body > .wt-rule-editor,
        .wt-settings-section-body > .wt-rule-row,
        .wt-settings-section-body > .wt-about-card { background: var(--wt-card); }
        .wt-settings-section-body > .wt-diag-actions { padding: 0 2px; }
        .wt-settings-content { display: flex; flex-direction: column; gap: 4px; }
        .wt-settings-title { font-size: 15px; font-weight: 650; }
        .wt-settings-desc { font-size: 12px; color: var(--wt-muted-fg); margin-bottom: 4px; }
        .wt-settings-footer { height: 56px; flex: none; display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 0 16px 0 20px; border-top: 1px solid var(--wt-line); background: var(--wt-elevated); }
        .wt-settings-footnote { font-size: 11.5px; color: var(--wt-muted-fg); }
        .wt-settings-list-card { background: var(--wt-card); border-radius: 8px; padding: 4px 14px; display: flex; flex-direction: column; gap: 0; }
        .wt-settings-list-card > .wt-field-row { padding: 12px 0; }
        .wt-app[data-wt-dark="true"] .wt-settings-list-card > .wt-field-row + .wt-field-row { border-top: 1px solid var(--wt-line); }
        .wt-field-row { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 10px 16px; padding: 11px 0; }
        .wt-field-text { display: flex; flex-direction: column; gap: 3px; min-width: 0; flex: 1 1 280px; }
        .wt-field-label { font-size: 13px; font-weight: 500; color: var(--wt-fg); line-height: 1.35; white-space: normal; overflow-wrap: anywhere; }
        .wt-field-desc { font-size: 12px; color: var(--wt-muted-fg); white-space: normal; line-height: 1.45; overflow-wrap: anywhere; }
        .wt-switch { width: 36px; height: 20px; border-radius: 999px; border: none; background: var(--wt-muted); position: relative; cursor: pointer; flex: none; box-sizing: border-box; transition: background-color var(--wt-motion-fast) var(--wt-ease-standard); }
        .wt-switch.on { background: var(--wt-primary); border-color: transparent; }
        .wt-switch.disabled { opacity: 0.45; cursor: default; }
        .wt-switch-knob { width: 16px; height: 16px; border-radius: 999px; background: #ffffff; position: absolute; top: 2px; left: 2px; box-shadow: var(--wt-shadow-control); transition: left var(--wt-motion-base) var(--wt-ease-out); }
        .wt-switch.on .wt-switch-knob { left: 18px; }
        .wt-settings-section-body > .wt-field-row > .wt-switch,
        .wt-settings-section-body > .wt-field-row > .wt-btn,
        .wt-settings-section-body > .wt-field-row > .wt-choice-row { margin-left: auto; }
        .wt-choice-row { display: inline-flex; align-items: center; justify-content: flex-end; flex-wrap: wrap; gap: 2px; padding: 2px; border-radius: 6px; border: 1px solid transparent; background: var(--wt-muted); flex: 0 1 auto; max-width: 100%; box-sizing: border-box; }
        .wt-choice { height: 25px; padding: 0 9px; border-radius: 4px; font-size: 12px; color: var(--wt-muted-fg); cursor: pointer; display: inline-flex; align-items: center; white-space: nowrap; }
        .wt-choice:hover { color: var(--wt-fg); }
        .wt-choice.active { background: var(--wt-control); color: var(--wt-fg); font-weight: 600; box-shadow: var(--wt-shadow-control); }
        .wt-shortcut-table { width: 100%; border-collapse: collapse; font-size: 12px; }
        .wt-shortcut-table td { padding: 4px 0; }
        .wt-shortcut-table td:last-child { text-align: right; color: var(--wt-muted-fg); font-family: "Cascadia Mono", Consolas, monospace; font-size: 11px; }
        .wt-brand-preview { width: 72px; height: 72px; border-radius: 11px; display: flex; align-items: center; justify-content: center; background: linear-gradient(135deg, #2563eb, #06b6d4); color: #ffffff; font-size: 34px; font-weight: 800; }

        /* ---------- about & legal documents ---------- */
        .wt-about-pane { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: row; overflow: hidden; }
        .wt-about-scroll { flex: 1; min-width: 0; min-height: 0; overflow-y: auto; overflow-x: hidden; padding: 16px 10px 18px 20px; display: flex; flex-direction: column; gap: 4px; scrollbar-width: none; }
        .wt-about-scrollbar { position: relative; flex: none; width: 7px; margin: 14px 7px 14px 0; border-radius: 999px; background: transparent; cursor: pointer; touch-action: none; }
        .wt-about-thumb { position: absolute; left: 0; right: 0; top: 0; height: 40px; border-radius: 999px; background: var(--wt-scroll-thumb); cursor: grab; transition: background-color var(--wt-motion-fast) var(--wt-ease-standard); }
        .wt-about-thumb:hover { background: var(--wt-scroll-thumb-hover); }
        .wt-about-hero {
            display: flex; align-items: flex-start; gap: 13px; padding: 13px 14px;
            border: none; border-radius: 10px;
            background: linear-gradient(135deg, var(--wt-primary-soft), transparent 58%), var(--wt-surface);
        }
        .wt-brand-mark { display: block; flex: none; }
        .wt-about-hero-icon { border-radius: 10px; flex: none; }
        .wt-about-hero-main { flex: 1 1 0; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .wt-about-title-row { display: flex; align-items: center; gap: 7px; flex-wrap: wrap; }
        .wt-about-name { font-size: 22px; font-weight: 700; letter-spacing: -0.025em; line-height: 1.15; }
        .wt-status-badge.wt-about-version { font-family: "Cascadia Mono", Consolas, monospace; font-size: 11px; }
        .wt-status-badge.wt-about-channel { color: var(--wt-primary); background: var(--wt-primary-soft); border-color: transparent; }
        .wt-about-tagline { font-size: 13px; font-weight: 550; color: var(--wt-fg2); line-height: 1.4; white-space: normal; margin-top: 1px; }
        .wt-about-meta { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.45; white-space: normal; }
        .wt-about-copyright { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.45; white-space: normal; margin-top: 2px; }
        .wt-about-section-title { margin-top: 9px; font-size: 11px; font-weight: 600; color: var(--wt-muted-fg); letter-spacing: 0.03em; }
        .wt-about-card { border: none; border-radius: 8px; background: var(--wt-surface); padding: 12px 14px; display: flex; flex-direction: column; gap: 7px; min-width: 0; }
        .wt-about-card-head { display: flex; align-items: center; gap: 8px; min-width: 0; flex-wrap: nowrap; }
        .wt-about-card-icon { width: 28px; height: 28px; border-radius: 6px; background: var(--wt-card); color: var(--wt-fg2); display: flex; align-items: center; justify-content: center; flex: none; }
        .wt-about-card-title { font-size: 13px; font-weight: 600; color: var(--wt-fg); }
        .wt-about-card-spacer { flex: 1; min-width: 4px; }
        .wt-about-card-desc { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.45; white-space: normal; }
        .wt-about-card-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
        .wt-about-update-status { font-size: 11px; color: var(--wt-fg2); line-height: 1.45; white-space: normal; }
        .wt-status-badge.wt-about-update-badge { font-size: 10px; }
        .wt-status-badge.wt-about-update-badge.ok { color: var(--wt-success); background: var(--wt-success-soft); border-color: var(--wt-success-border); }
        .wt-status-badge.wt-about-update-badge.busy { color: var(--wt-primary); background: var(--wt-primary-soft); border-color: transparent; }
        .wt-status-badge.wt-about-update-badge.warn { color: var(--wt-warning); background: var(--wt-warning-soft); border-color: var(--wt-warning-border); }
        .wt-about-release-box { border: none; border-radius: 6px; background: var(--wt-card); padding: 9px 10px; display: flex; flex-direction: column; gap: 6px; min-width: 0; }
        .wt-about-release-head { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
        .wt-about-release-title { font-size: 12px; font-weight: 600; color: var(--wt-fg); }
        .wt-about-release-size { font-size: 11px; color: var(--wt-muted-fg); font-family: "Cascadia Mono", Consolas, monospace; }
        .wt-about-release-notes { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.45; white-space: normal; }
        .wt-about-verify-warn { font-size: 11px; color: var(--wt-warning); line-height: 1.45; white-space: normal; }
        .wt-about-verify-ok { font-size: 11px; color: var(--wt-success); line-height: 1.45; white-space: normal; }
        .wt-about-progress-row { display: flex; align-items: center; gap: 8px; }
        .wt-about-progress-row .wt-about-progress { flex: 1; min-width: 0; }
        .wt-about-progress { height: 6px; border-radius: 999px; background: var(--wt-muted); overflow: hidden; }
        .wt-about-progress-fill { height: 100%; border-radius: 999px; background: var(--wt-primary); }
        .wt-about-progress-pct { flex: none; min-width: 38px; text-align: right; font-size: 11px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; }
        .wt-about-anchor { margin-left: auto; flex: 0 1 auto; min-width: 0; max-width: 62%; display: flex; align-items: center; height: 24px; padding: 0 8px; border-radius: 6px; border: 1px solid transparent; background: var(--wt-surface); color: var(--wt-primary); font-size: 11px; line-height: 1; font-family: "Cascadia Mono", Consolas, monospace; cursor: pointer; text-decoration: none; white-space: nowrap; overflow: hidden; box-sizing: border-box; }
        .wt-about-anchor text { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-about-anchor:hover { background: var(--wt-primary-soft); border-color: transparent; }
        .wt-about-row { display: flex; align-items: center; gap: 11px; padding: 9px 0 0; border-top: 1px solid var(--wt-line); }
        .wt-about-card > .wt-about-row:first-child { border-top: none; padding-top: 0; }
        .wt-about-row-icon { width: 28px; height: 28px; border-radius: 6px; background: var(--wt-card); color: var(--wt-muted-fg); display: flex; align-items: center; justify-content: center; flex: none; }
        .wt-about-row-main { flex: 1 1 0; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .wt-about-row-title { font-size: 13px; font-weight: 600; color: var(--wt-fg); }
        .wt-about-row-desc { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.4; white-space: normal; }
        .wt-about-row-value { font-size: 11px; color: var(--wt-muted-fg); font-family: "Cascadia Mono", Consolas, monospace; margin-top: 1px; }
        .wt-about-row-actions { flex: none; display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 6px; }
        .wt-overlay.legal { z-index: 58; background: var(--wt-scrim); }
        .wt-dialog.legal { width: min(800px, 94%); height: min(680px, 90%); }
        .wt-dialog.legal .wt-dialog-body { flex: 1; min-height: 0; overflow: hidden; padding: 14px 20px; display: flex; flex-direction: column; gap: 0; }
        .wt-legal-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; border: none; border-radius: 6px; background: var(--wt-surface); padding: 14px 16px; }
        .wt-legal-text { display: flex; flex-direction: column; }
        .wt-legal-line { display: block; font-family: "Cascadia Mono", "Cascadia Code", Consolas, monospace; font-size: 11px; line-height: 1.55; color: var(--wt-fg2); white-space: normal; overflow-wrap: anywhere; }
        .wt-legal-gap { height: 7px; flex: none; }

        /* ---------- 0.2.0 management pages / dialogs ---------- */
        .wt-page-services > .wt-card, .wt-page-startup > .wt-card, .wt-page-connections > .wt-card {
            flex: 1; margin: 0 14px 6px; border-radius: 8px; box-shadow: var(--wt-shadow-card); min-height: 0; display: flex; overflow: hidden;
        }
        .wt-mt { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; overflow: hidden; }
        .wt-mt-head {
            display: grid; grid-template-columns: var(--wt-mcols); align-items: center; height: 38px; padding: 0 14px;
            background: var(--wt-table-head); border-bottom: 1px solid var(--wt-border-subtle); flex: none;
            font-size: 12px; color: var(--wt-table-head-fg); font-weight: 500;
        }
        .wt-mt-head .wt-mt-cell + .wt-mt-cell::before {
            content: ""; position: absolute; left: 0; top: 10px; bottom: 10px; width: 1px;
            background: var(--wt-border-subtle); pointer-events: none;
        }
        .wt-mt-hcell:hover { color: var(--wt-table-head-strong); }
        .wt-mt-hcell.sortable { cursor: pointer; user-select: none; }
        .wt-mt-hcell.sorted { color: var(--wt-table-head-strong); }
        .wt-mt-hcell.num .wt-mt-cell-text { text-align: right; }
        .wt-mt-hcell .wt-sort-arrow { margin-left: 1px; width: 12px; height: 12px; }
        .wt-mt-hcell .wt-sort-arrow.wt-sort-idle { color: var(--wt-muted-2); opacity: 0; }
        .wt-mt-hcell.sortable:hover .wt-sort-arrow.wt-sort-idle { opacity: 0.65; }
        .wt-mt-scroll { flex: 1; min-height: 0; overflow-x: hidden; overflow-y: auto; }
        .wt-mt-inner { min-width: 0; }
        .wt-mt-head .wt-mt-cell { position: relative; }
        .wt-mt-head .wt-mt-resizer { right: -4px; }
        .wt-mt-row {
            display: grid; grid-template-columns: var(--wt-mcols); align-items: center; min-height: 32px; padding: 0 14px;
            font-size: 12px; color: var(--wt-fg2); cursor: default;
        }
        .wt-mt-row:hover { background: var(--wt-hover); }
        .wt-mt-row.selected { background: var(--wt-sel); box-shadow: inset 2.5px 0 0 var(--wt-primary); }
        .wt-app[data-wt-contrast="high"] .wt-mt-row.selected { outline: 2px solid var(--wt-primary); outline-offset: -2px; }
        .wt-mt-row.group { color: var(--wt-fg); font-weight: 600; cursor: pointer; }
        .wt-page-services, .wt-page-startup, .wt-page-connections { position: relative; }
        .wt-row-tip {
            position: absolute; z-index: 40; left: 8px; top: 8px; width: min(460px, calc(100% - 16px)); max-width: calc(100vw - 16px);
            box-sizing: border-box; display: none; flex-direction: column; gap: 7px; padding: 10px 12px;
            border-radius: 8px; border: 1px solid var(--wt-border); background: var(--wt-elevated); color: var(--wt-fg);
            box-shadow: var(--wt-shadow-pop); pointer-events: none; text-align: left; font-weight: 400; white-space: normal;
            line-height: 1.45; overflow: hidden;
        }
        .wt-row-tip-head { display: flex; flex-direction: column; gap: 1px; min-width: 0; }
        .wt-app .wt-row-tip .wt-row-tip-title { display: block; font-size: 12.5px; font-weight: 650; color: var(--wt-fg); overflow-wrap: anywhere; }
        .wt-app .wt-row-tip .wt-row-tip-sub { display: block; font-size: 11.5px; color: var(--wt-muted-fg); overflow-wrap: anywhere; }
        .wt-row-tip-kv { display: flex; flex-direction: column; gap: 4px; min-width: 0; }
        .wt-row-tip-field { display: grid; grid-template-columns: 58px minmax(0, 1fr); gap: 8px; align-items: start; min-width: 0; }
        .wt-app .wt-row-tip .wt-row-tip-label { display: block; font-size: 11px; color: var(--wt-muted-fg); line-height: 1.5; }
        .wt-app .wt-row-tip .wt-row-tip-value { display: block; min-width: 0; font-size: 11.5px; color: var(--wt-fg2); line-height: 1.5; white-space: normal; overflow-wrap: anywhere; word-break: break-word; }
        .wt-app .wt-row-tip .wt-row-tip-value.mono { font-family: "Cascadia Mono", "Cascadia Code", Consolas, monospace; font-size: 11px; }
        .wt-app .wt-row-tip .wt-row-tip-note { display: block; font-size: 11px; color: var(--wt-muted-fg); line-height: 1.5; overflow-wrap: anywhere; }
        .wt-svc-icon-fallback { width: 24px; height: 24px; border-radius: 5px; flex: none; display: inline-flex; align-items: center; justify-content: center; background: var(--wt-surface); color: var(--wt-muted-fg); box-sizing: border-box; }
        .wt-mt-cell { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; display: flex; align-items: center; gap: 6px; padding: 0 8px; }
        .wt-mt-cell-text { flex: 1 1 auto; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-mt-scope { flex: 1 1 auto; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-mt-head .wt-mt-cell:first-child, .wt-mt-row .wt-mt-cell:first-child { padding-left: 0; }
        .wt-mt-head .wt-mt-cell:last-child, .wt-mt-row .wt-mt-cell:last-child { padding-right: 0; }
        .wt-mt-cell.num { justify-content: flex-end; font-variant-numeric: tabular-nums; }
        .wt-mt-cell.name { gap: 8px; }
        .wt-mt-cell.mono { font-family: "Cascadia Mono", "Cascadia Code", Consolas, monospace; font-size: 11px; }
        .wt-mt-cell.muted { color: var(--wt-muted-fg); }
        .wt-mt-hcell { cursor: pointer; user-select: none; }
        .wt-mt-name-text { min-width: 0; display: flex; flex-direction: column; gap: 0; line-height: 1.25; }
        .wt-mt-name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; color: var(--wt-fg); font-weight: 500; }
        .wt-mt-sub { font-size: 11px; color: var(--wt-muted-fg); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-mt-sub-inline { font-size: 11px; color: var(--wt-muted-fg); margin-left: 2px; }
        .wt-mt-invalid { color: var(--wt-danger); }
        .wt-mt-note { font-size: 12px; color: var(--wt-muted-fg); white-space: nowrap; }
        .wt-mini-badge { font-size: 10px; padding: 1px 5px; border-radius: 4px; background: var(--wt-surface); color: var(--wt-muted-fg); border: none; white-space: nowrap; }
        .wt-mt-switch-text { font-size: 12px; color: var(--wt-muted-fg); }
        .wt-mt-status-cell { gap: 8px; }
        .wt-mt-chevron { width: 12px; color: var(--wt-muted-fg); flex: none; }
        .wt-mt-indent { padding-left: 22px; }
        .wt-mt-empty { height: 100%; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 6px; padding: 32px; color: var(--wt-muted-fg); text-align: center; }
        .wt-mt-empty-ico { width: 34px; height: 34px; border-radius: 8px; background: var(--wt-muted); display: flex; align-items: center; justify-content: center; font-size: 16px; }
        .wt-sheet-actions-inline { display: flex; flex-wrap: wrap; gap: 6px; padding: 6px 0 10px; }
        .wt-dropzone { border: 1px dashed var(--wt-border-strong); border-radius: 8px; padding: 18px 14px; display: flex; flex-direction: column; align-items: center; gap: 4px; background: var(--wt-surface); cursor: pointer; text-align: center; }
        .wt-dropzone-title { font-size: 13px; font-weight: 600; color: var(--wt-fg); }
        .wt-dropzone-sub { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-row { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
        .wt-row .wt-input { flex: 1 1 220px; min-width: 0; }
        .wt-progress { height: 6px; border-radius: 999px; background: var(--wt-muted); overflow: hidden; }
        .wt-progress-fill { height: 100%; background: var(--wt-primary); }
        .wt-occ-summary { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
        .wt-occ-list { display: flex; flex-direction: column; gap: 6px; max-height: 220px; overflow: auto; }
        .wt-occ-row { display: flex; align-items: center; gap: 8px; padding: 7px 9px; border: none; border-radius: 6px; background: var(--wt-surface); }
        .wt-occ-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .wt-columns-dialog { width: min(720px, 94%); }
        .wt-col-dialog-body { gap: 12px; }
        .wt-col-search-row { display: flex; align-items: center; gap: 12px; }
        .wt-col-search { flex: 1; width: auto; max-width: none; height: 34px; }
        .wt-col-options-meta { flex: none; }
        .wt-col-count { font-size: 11.5px; color: var(--wt-muted-fg); font-variant-numeric: tabular-nums; white-space: nowrap; }
        .wt-col-filter-row { display: flex; flex-direction: column; gap: 8px; }
        .wt-col-categories { display: flex; flex-wrap: wrap; gap: 5px; }
        .wt-col-category { display: inline-flex; align-items: center; gap: 6px; height: 27px; padding: 0 9px; border-radius: 6px; border: 1px solid transparent; background: var(--wt-muted); color: var(--wt-muted-fg); font-size: 12px; cursor: pointer; box-sizing: border-box; }
        .wt-col-category:hover { color: var(--wt-fg); background: var(--wt-hover); }
        .wt-col-category.active { background: var(--wt-primary-soft); color: var(--wt-primary); font-weight: 600; }
        .wt-col-category-count { font-size: 10.5px; opacity: 0.72; font-variant-numeric: tabular-nums; }
        .wt-col-options-card { display: flex; align-items: center; justify-content: space-between; gap: 16px; padding: 10px 12px; border-radius: 8px; background: var(--wt-surface); }
        .wt-col-option-text { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
        .wt-col-dialog-list { display: flex; flex-direction: column; gap: 4px; max-height: 340px; overflow-y: auto; padding: 5px; border-radius: 10px; background: var(--wt-bg); border: 1px solid var(--wt-border-subtle); }
        .wt-col-row { display: grid; grid-template-columns: 30px minmax(0, 1fr) auto auto; align-items: center; gap: 10px; padding: 7px 10px; border-radius: 7px; background: var(--wt-card); }
        .wt-col-row.is-hidden .wt-col-row-title { color: var(--wt-muted-fg); font-weight: 500; }
        .wt-col-row.is-hidden .wt-col-row-icon { opacity: 0.55; }
        .wt-col-row-icon { width: 28px; height: 28px; border-radius: 6px; display: flex; align-items: center; justify-content: center; background: var(--wt-surface); color: var(--wt-fg2); }
        .wt-col-row-text { min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .wt-col-row-title { font-size: 13px; font-weight: 550; color: var(--wt-fg); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-col-row-desc { font-size: 11px; color: var(--wt-muted-fg); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-col-order { display: flex; align-items: center; gap: 2px; }
        .wt-col-order .wt-icon-btn { width: 24px; height: 24px; }
        .wt-col-empty { padding: 32px 16px; display: flex; flex-direction: column; align-items: center; gap: 4px; color: var(--wt-muted-fg); text-align: center; }
        .wt-col-empty-icon { color: var(--wt-muted-2); margin-bottom: 4px; }
        .wt-col-empty .wt-empty-title { font-size: 13px; color: var(--wt-fg2); }
        .wt-col-empty .wt-empty-sub { font-size: 11px; }
        .wt-choice-wrap { flex-wrap: wrap; }
        .wt-notice-warning { border-color: var(--wt-warning-border); color: var(--wt-warning); background: var(--wt-warning-soft); }
        .wt-sheet-card .wt-detail-card-title { padding: 0 0 6px; }
        .wt-pt { position: relative; }
        .wt-col-ghost {
            position: absolute; z-index: 50; pointer-events: none; padding: 4px 9px; border-radius: 4px;
            background: var(--wt-primary); color: #ffffff; font-size: 12px; font-weight: 600;
            box-shadow: var(--wt-shadow-tip); white-space: nowrap;
        }
        .wt-col-insert { position: absolute; top: 0; width: 2px; height: 54px; background: var(--wt-primary); z-index: 60; pointer-events: none; }
        .wt-window-row { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 8px 10px; border-radius: 8px; background: var(--wt-elevated); border: 1px solid var(--wt-border-subtle); }
        .wt-window-row:last-child { padding-bottom: 8px; }
        .wt-window-title { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 12px; color: var(--wt-fg2); }
        .wt-window-actions { display: flex; flex-wrap: wrap; gap: 4px; flex: none; }

        .wt-app .wt-pt-scroll,
        .wt-app .wt-mt-scroll,
        .wt-app .wt-perf-side,
        .wt-app .wt-res-list,
        .wt-app .wt-perf-main,
        .wt-app .wt-page-history,
        .wt-app .wt-hist-timeline,
        .wt-app .wt-hist-table,
        .wt-app .wt-hist-warn-list,
        .wt-app .wt-warn-history-scroll,
        .wt-app .wt-hist-diag-stack .wt-diag-strip,
        .wt-app .wt-cores-block.expanded,
        .wt-app .wt-stat-rows,
        .wt-app .wt-sheet-body,
        .wt-app .wt-settings-nav,
        .wt-app .wt-settings-scroll,
        .wt-app .wt-settings-content,
        .wt-app .wt-legal-scroll,
        .wt-app .wt-dialog-body,
        .wt-app .wt-menu,
        .wt-app .wt-palette-list,
        .wt-app .wt-occ-list,
        .wt-app .wt-col-dialog-list {
            scrollbar-width: thin;
            scrollbar-color: var(--wt-scroll-thumb) transparent;
        }
        /* ---------- responsive container queries ---------- */
        @container app (max-width: 1079px) {
            .wt-proto-pill { display: none; }
            .wt-page-performance .wt-perf-overview { gap: 8px; }
            .wt-page-performance .wt-perf-head { gap: 10px; }
            .wt-page-performance .wt-perf-head-main { flex: 1; min-width: 0; }
            .wt-page-performance .wt-chart-head { padding: 2px 2px 0; }
            .wt-page-performance .wt-chart-body { overflow: hidden; padding: 0; }
            .wt-page-performance .wt-chart-body.is-cores { overflow: hidden; }
            .wt-page-performance .wt-chart-tile { flex: 1 1 0; min-height: 0; padding: 0; }
            .wt-page-performance .wt-cores-block.expanded { flex: 1 1 0; overflow: hidden; }
            .wt-page-performance .wt-cores-block.expanded .wt-cores-grid { gap: 6px; }
            .wt-page-performance .wt-cores-block.expanded .wt-core { padding: 5px 6px 4px; }
            .wt-page-performance .wt-cores-block.expanded .wt-core-top { gap: 3px; }
            .wt-page-performance .wt-core-freq { display: none; }
            .wt-page-performance .wt-stats-card {
                padding: 2px; grid-template-columns: minmax(0, 1fr) minmax(200px, 256px); gap: 12px 24px;
            }
            .wt-page-performance .wt-stat-rows { gap: 12px 20px; }
            .wt-page-performance .wt-sr-label { font-size: 11.5px; }
            .wt-page-performance .wt-sr-val { font-size: 22px; }
            .wt-page-performance .wt-stats-card.is-network .wt-sr-val { font-size: 25px; }
            .wt-page-performance .wt-sr-alt { font-size: 11px; }
            .wt-page-performance .wt-hw-rows { gap: 2px; }
            .wt-page-performance .wt-hw-row { gap: 10px; padding: 0; }
            .wt-page-performance .wt-hw-label { font-size: 11.5px; }
            .wt-page-performance .wt-hw-val { font-size: 12.5px; }
            .wt-page-performance .wt-hw-row.is-ipv6 .wt-hw-val { font-size: 10px; }
            .wt-page-performance .wt-kv-value.is-ipv6 { font-size: 10.5px; }
            .wt-page-performance .wt-metric-tip { display: none; }
            .wt-page-performance .wt-chart-plot, .wt-page-performance .wt-chart-host { min-height: 0; }
            .wt-detail-grid { grid-template-columns: minmax(0, 1fr); }
        }
        @container app (max-width: 959px) {
            .wt-page > .wt-toolbar { padding: 8px 14px; row-gap: 8px; }
            .wt-page > .wt-toolbar .wt-toolbar-spacer { display: none; }
            .wt-page > .wt-toolbar .wt-search { flex: 1 1 220px; width: auto; }
            .wt-tab-badge { display: none; }
            .wt-status-extra { display: none; }
            .wt-settings-body { flex-direction: column; }
            .wt-settings-nav { width: auto; flex-direction: row; overflow-x: auto; overflow-y: hidden; border-right: none; border-bottom: 1px solid var(--wt-line); padding: 8px 10px; }
            .wt-settings-nav-item { flex: none; height: 32px; }
            .wt-settings-scroll { padding: 18px 16px 32px; }
            .wt-settings-section { margin-bottom: 24px; }
        }
        @container app (max-width: 860px) {
            /* 800-860 px remains a desktop shell: resource sidebar stays on the left and the
               detail sheet stays on the right. The 520 px minimum height is handled by the
               compact-height queries below so charts keep their geometry and scroll vertically. */
            .wt-page-performance .wt-perf { flex-direction: row; gap: 0; }
            .wt-page-performance .wt-perf-side { width: var(--wt-perf-side-w, 300px); max-width: calc(100% - 528px); max-height: none; flex-direction: column; overflow-x: hidden; overflow-y: hidden; }
            .wt-page-performance .wt-perf-side-splitter { display: flex; }
            .wt-page-performance .wt-res-list { flex-direction: column; overflow-x: hidden; overflow-y: auto; gap: 4px; }
            .wt-page-performance .wt-res-item { flex: 1 1 0; width: 100%; min-width: 0; height: auto; min-height: 48px; max-height: 76px; }
            .wt-page-performance .wt-res-chart { max-height: 56px; }
            .wt-page-performance .wt-res-top { align-items: center; gap: 6px; }
            .wt-app .wt-page-performance .wt-res-name { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; overflow-wrap: normal; }
            .wt-page-performance .wt-stats-card { grid-template-columns: minmax(0, 1fr) minmax(168px, 200px); gap: 8px 16px; }
            .wt-page-performance .wt-stat-rows { gap: 8px 12px; }
            .wt-page-performance .wt-sr-label { font-size: 11.5px; }
            .wt-page-performance .wt-sr-val { font-size: 20px; }
            .wt-page-performance .wt-stats-card.is-network .wt-sr-val { font-size: 22px; }
            .wt-page-performance .wt-sr-alt { font-size: 10.5px; }
            .wt-page-performance .wt-hw-label { font-size: 11px; }
            .wt-page-performance .wt-hw-val { font-size: 12px; }
            .wt-page-performance .wt-hw-row.is-ipv6 .wt-hw-val { font-size: 9.5px; }
            .wt-page-performance .wt-gpu-engine-menu.cols-3 { width: 460px; }
        }
        @container app (max-width: 799px) {
            .wt-page-performance .wt-perf { flex-direction: column; gap: 8px; padding: 8px 10px; }
            .wt-page-performance .wt-perf-side { width: auto; max-width: none; max-height: 112px; flex-direction: row; overflow-x: auto; overflow-y: hidden; padding: 0; }
            .wt-page-performance .wt-perf-side-splitter { display: none; }
            .wt-page-performance .wt-res-list { flex-direction: row; overflow-x: auto; overflow-y: hidden; gap: 8px; }
            .wt-page-performance .wt-res-item { flex: 0 0 280px; width: 280px; min-width: 280px; height: 96px; min-height: 0; max-height: none; }
            .wt-page-performance .wt-res-chart { max-height: none; }
            .wt-page-performance .wt-perf-main { padding: 10px 12px 12px; }
            .wt-sheet-panel {
                top: auto; left: 0; right: 0; bottom: 0; width: auto; max-width: none; height: var(--wt-sheet-h, 72%);
                border-left: none; border-top: 1px solid var(--wt-border-subtle); border-radius: 14px 14px 0 0; box-shadow: var(--wt-shadow-sheet-bottom);
            }
            .wt-sheet-panel.wt-sheet-enter { animation-name: wt-sheet-in-up; }
            .wt-sheet-panel.wt-sheet-leave { animation-name: wt-sheet-out-down; }
            .wt-sheet-resizer-v { display: none; }
            .wt-sheet-resizer-h { display: flex; position: absolute; top: 0; left: 0; right: 0; height: 8px; z-index: 5; }
        }
        @container app (min-height: 860px) {
            .wt-page-performance .wt-gpu-overview { gap: 10px; }
        }
        @container app (max-height: 680px) {
            .wt-tabs { height: 36px; }
            .wt-page-performance .wt-perf { padding: 8px 16px; }
            .wt-page-performance .wt-perf-main { padding: 8px 14px 10px; gap: 8px; }
            .wt-page-performance .wt-perf-head { min-height: 32px; }
            .wt-page-performance .wt-res-item { padding: 4px 8px; }
            .wt-page-performance .wt-res-top { align-items: center; gap: 6px; }
            .wt-app .wt-page-performance .wt-res-name { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; overflow-wrap: normal; }
            .wt-page-performance .wt-metric-big { font-size: 26px; }
            .wt-page-performance .wt-chart-tile { padding: 0; }
            .wt-page-performance .wt-stats-card { gap: 10px 24px; }
            .wt-page-performance .wt-stat-rows { gap: 8px 16px; }
            .wt-page-performance .wt-sr-label { font-size: 11px; }
            .wt-page-performance .wt-sr-val { font-size: 20px; }
            .wt-page-performance .wt-stats-card.is-network .wt-sr-val { font-size: 22px; }
            .wt-page-performance .wt-sr-alt { font-size: 10.5px; }
            .wt-page-performance .wt-hw-rows { gap: 1px; }
            .wt-page-performance .wt-hw-label { font-size: 11px; }
            .wt-page-performance .wt-hw-val { font-size: 12px; }
            .wt-page-performance .wt-hw-row.is-ipv6 .wt-hw-val { font-size: 9.5px; }
            .wt-page-performance .wt-chart-plot, .wt-page-performance .wt-chart-host { min-height: 0; }
            .wt-page-performance .wt-cores-block.expanded .wt-cores-grid { gap: 6px; }
            .wt-page-performance .wt-cores-block.expanded .wt-core { padding: 3px 5px; gap: 2px; }
            .wt-page-performance .wt-cores-block.expanded .wt-core-top { font-size: 9.5px; gap: 2px; }
            .wt-page-performance .wt-battery-tiles { margin-top: 2px; gap: 4px; }
            .wt-page-performance .wt-quick-tile { padding: 2px 6px; border-radius: 4px; }
            .wt-page-performance .wt-quick-tile-value { font-size: 12px; }
            .wt-page-performance .wt-quick-tile-label { font-size: 9.5px; }
            .wt-page-performance .wt-chart-body.is-battery .wt-chart-tile { flex: 0.7 1 0; }
            .wt-page-performance .wt-chart-body.is-battery .wt-battery-extras { flex: 1.3 1 0; }
            .wt-page-performance .wt-gpu-chart-row { min-height: 24px; }
            .wt-dialog { max-height: 92%; }
            .wt-palette { max-height: 88vh; }
            .wt-palette-list { max-height: none; }
        }
        @container app (max-height: 680px) {
            .wt-sheet-header { padding: 12px 12px 10px 16px; gap: 10px; }
            .wt-sheet-icon { width: 40px; height: 40px; border-radius: 9px; }
            .wt-sheet-icon .wt-app-icon.lg, .wt-sheet-icon .wt-app-glyph.lg { width: 32px; height: 32px; max-width: 32px; max-height: 32px; }
            .wt-sheet-title { font-size: 15px; }
            .wt-sheet-sub { font-size: 11.5px; }
            .wt-sheet-badges { margin-top: 4px; gap: 4px; }
            .wt-sheet-actions { gap: 5px; padding: 8px 12px 9px; }
            .wt-sheet-actions .wt-btn { height: 26px; padding: 0 8px; font-size: 11.5px; }
            .wt-sheet-actions-inline { gap: 4px; padding: 4px 0 6px; }
            .wt-sheet-body { padding: 11px 14px 18px; gap: 10px; }
            .wt-sheet-card, .wt-sheet-body > .wt-info-card { padding: 10px 12px; gap: 7px; }
            .wt-sheet-panel .wt-detail-grid { gap: 6px; }
            .wt-detail-stat { padding: 8px 10px; gap: 2px; }
            .wt-detail-stat-value { font-size: 14px; }
            .wt-kv-row { padding: 4px 0; gap: 12px; }
            .wt-kv-key { width: 88px; }
        }
        @container app (max-height: 560px) {
            /* At the 520 px minimum height, keep chart geometry and scroll the overview vertically
               instead of squeezing plots, labels and cards until they overlap. */
            .wt-page-performance .wt-perf-overview,
            .wt-page-performance .wt-gpu-overview {
                overflow-y: auto; overflow-x: hidden; scrollbar-width: thin;
                scrollbar-color: var(--wt-scroll-thumb) transparent;
            }
            .wt-page-performance .wt-chart-body { flex: 1 0 auto; overflow: hidden; padding: 0; }
            .wt-page-performance .wt-chart-tile { flex: 1 0 auto; min-height: 0; }
            .wt-page-performance .wt-chart-wrap { flex: 1 0 auto; min-height: 0; }
            .wt-page-performance .wt-chart-plot,
            .wt-page-performance .wt-chart-host { min-height: 142px; }
            .wt-page-performance .wt-extra-block.wt-extra-chart { flex: 1 0 auto; }
            .wt-page-performance .wt-extra-chart .wt-subchart-host { min-height: 84px; }
            .wt-page-performance .wt-chart-body.is-battery .wt-chart-tile { flex: 1 0 auto; }
            .wt-page-performance .wt-battery-extras { flex: 1 0 auto; overflow: visible; }
            .wt-page-performance .wt-battery-extras .wt-extra-block { flex: 1 0 auto; }
            .wt-page-performance .wt-cores-block.expanded { flex: 1 0 auto; overflow: visible; }
            .wt-page-performance .wt-cores-block.expanded .wt-cores-grid { flex: 1 0 auto; height: auto; }
            .wt-page-performance .wt-cores-block.expanded .wt-cores-grid.is-fit {
                grid-auto-rows: minmax(72px, 1fr); min-height: var(--wt-core-min-h, 0px);
            }
            .wt-page-performance .wt-cores-block.expanded .wt-cores-scroll { min-height: 170px; }
            .wt-page-performance .wt-numa-grid { flex: 1 0 auto; }
            .wt-page-performance .wt-gpu-block { flex: 1 0 auto; }
            .wt-page-performance .wt-gpu-block:nth-child(1) { flex: 2.1 0 auto; }
            .wt-page-performance .wt-gpu-engines-grid { flex: 1 0 auto; min-height: 184px; grid-auto-rows: minmax(88px, 1fr); }
            .wt-page-performance .wt-gpu-engines-grid.cols-1 { min-height: 142px; grid-auto-rows: minmax(142px, 1fr); }
            .wt-page-performance .wt-gpu-engine-plot { min-height: 52px; }
            .wt-page-performance .wt-gpu-engine-card.is-single .wt-gpu-engine-plot { min-height: 86px; }
            .wt-page-performance .wt-gpu-mem-plot { min-height: 90px; }
        }
        @keyframes wt-page-in {
            from { opacity: 0; transform: translateY(3px); }
            to { opacity: 1; transform: translateY(0); }
        }
        @keyframes wt-overlay-in {
            from { opacity: 0; }
            to { opacity: 1; }
        }
        @keyframes wt-dialog-in {
            from { opacity: 0; transform: translateY(6px) scale(0.985); }
            to { opacity: 1; transform: none; }
        }
        @keyframes wt-sheet-in-right {
            from { transform: translate3d(100%, 0, 0); }
            to { transform: translate3d(0, 0, 0); }
        }
        @keyframes wt-sheet-out-right {
            from { transform: translate3d(0, 0, 0); }
            to { transform: translate3d(100%, 0, 0); }
        }
        @keyframes wt-sheet-in-up {
            from { transform: translate3d(0, 100%, 0); }
            to { transform: translate3d(0, 0, 0); }
        }
        @keyframes wt-sheet-out-down {
            from { transform: translate3d(0, 0, 0); }
            to { transform: translate3d(0, 100%, 0); }
        }
        .wt-content.wt-motion-page { animation: wt-page-in var(--wt-motion-base) var(--wt-ease-out) both; }
        .wt-overlay.wt-motion-in { animation: wt-overlay-in var(--wt-motion-fast) var(--wt-ease-out) both; }
        .wt-overlay.wt-motion-in > .wt-dialog,
        .wt-overlay.wt-motion-in > .wt-settings,
        .wt-overlay.wt-motion-in > .wt-palette { animation: wt-dialog-in var(--wt-motion-base) var(--wt-ease-out) both; }
        .wt-app[data-wt-reduce-motion="true"] {
            --wt-motion-fast: 0ms;
            --wt-motion-base: 0ms;
            --wt-motion-layout: 0ms;
            --wt-motion-sheet-in: 0ms;
            --wt-motion-sheet-out: 0ms;
        }
        .wt-app[data-wt-reduce-motion="true"] *,
        .wt-app[data-wt-reduce-motion="true"] *::before,
        .wt-app[data-wt-reduce-motion="true"] *::after { transition: none !important; animation: none !important; }
        @media (prefers-reduced-motion: reduce) {
            .wt-app { --wt-motion-fast: 0ms; --wt-motion-base: 0ms; --wt-motion-layout: 0ms; --wt-motion-sheet-in: 0ms; --wt-motion-sheet-out: 0ms; }
            .wt-app * { transition: none !important; animation: none !important; }
        }

        /* ---------- 0.3.0 history / diagnosis ---------- */
        .wt-page-history { --wt-hist-side-w: 340px; --wt-hist-chart-h: 320px; --wt-hist-bottom-h: 820px; padding: 14px 18px 16px; gap: 12px; overflow: auto; }
        .wt-hist-header { flex: none; display: flex; flex-direction: column; gap: 8px; }
        .wt-hist-badge.imported { color: var(--wt-primary); background: var(--wt-primary-soft); }
        .wt-hist-actions { flex-wrap: wrap; gap: 6px; padding-bottom: 0; }
        .wt-hist-head { align-items: flex-start; }
        .wt-hist-body { flex: none; display: flex; flex-direction: column; gap: 12px; }
        .wt-hist-notice { display: flex; flex-direction: column; gap: 2px; }
        .wt-hist-notice-title { font-weight: 600; color: var(--wt-fg2); }
        .wt-hist-notice-text { color: var(--wt-muted-fg); }
        .wt-kpi-grid { display: grid; grid-template-columns: repeat(5, minmax(0, 1fr)); gap: 12px; align-items: stretch; }
        .wt-kpi-card { display: flex; flex-direction: column; gap: 2px; padding: 10px 12px 9px; border-radius: 8px; background: var(--wt-card); cursor: pointer; min-width: 0; min-height: 96px; box-sizing: border-box; transition: background-color var(--wt-motion-fast) var(--wt-ease-standard), box-shadow var(--wt-motion-base) var(--wt-ease-standard); }
        .wt-kpi-card:hover { background: var(--wt-res-hover); }
        .wt-kpi-card.active { background: var(--wt-res-sel); box-shadow: inset 2.5px 0 0 var(--wt-primary); }
        .wt-kpi-head { font-size: 11px; font-weight: 550; color: var(--wt-muted-fg); }
        .wt-kpi-val { font-size: 17px; font-weight: 400; color: var(--wt-fg2); font-variant-numeric: tabular-nums; letter-spacing: -0.01em; }
        .wt-kpi-sub { font-size: 10px; color: var(--wt-muted-fg); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-kpi-spark { height: 26px; margin-top: auto; }
        .wt-history-grid { display: grid; grid-template-columns: minmax(0, 1fr) var(--wt-hist-side-w); grid-auto-rows: var(--wt-hist-chart-h); gap: 12px; align-items: stretch; }
        .wt-hist-chart-card { height: 100%; min-height: 0; }
        .wt-hist-legend { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-hist-chart-host { flex: 1; min-height: 0; display: flex; position: relative; }
        .wt-hist-chart-host .wt-chart-svg { width: 100%; height: 100%; }
        .wt-hist-replay-marker { position: absolute; top: 0; bottom: 0; width: 1px; background: var(--wt-primary); opacity: 0.9; pointer-events: none; }
        .wt-hist-replay-marker-label { position: absolute; top: 2px; left: 4px; padding: 1px 5px; border-radius: 3px; background: var(--wt-primary); color: var(--wt-primary-fg); font-size: 10px; white-space: nowrap; }
        .wt-hist-chart-empty { flex: 1; min-height: 150px; display: flex; align-items: center; justify-content: center; color: var(--wt-muted-fg); font-size: 12px; background: var(--wt-surface); border-radius: 6px; }
        .wt-hist-xaxis { padding-left: 4px; }
        .wt-hist-timeline-card { padding: 12px 14px; display: flex; flex-direction: column; gap: 8px; height: 100%; min-height: 0; overflow: hidden; }
        .wt-hist-card-head { flex: none; display: flex; align-items: center; justify-content: space-between; gap: 8px; }
        .wt-hist-card-actions { display: flex; align-items: center; gap: 6px; flex: none; }
        .wt-hist-card-title { font-size: 13px; font-weight: 600; }
        .wt-hist-muted { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-hist-timeline { flex: 1; min-height: 0; overflow: auto; display: flex; flex-direction: column; }
        .wt-tl-item { display: flex; gap: 9px; padding: 7px 4px; border-radius: 5px; cursor: pointer; }
        .wt-tl-item:hover { background: var(--wt-res-hover); }
        .wt-tl-item.active { background: var(--wt-res-sel); box-shadow: inset 2.5px 0 0 var(--wt-primary); }
        .wt-tl-dot { flex: none; width: 7px; height: 7px; margin-top: 5px; border-radius: 999px; background: var(--wt-primary); }
        .wt-tl-item.warn .wt-tl-dot { background: var(--wt-warning); }
        .wt-tl-item.danger .wt-tl-dot { background: var(--wt-danger); }
        .wt-tl-body { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .wt-tl-top { display: flex; align-items: baseline; justify-content: space-between; gap: 8px; }
        .wt-tl-title { font-size: 12px; font-weight: 600; }
        .wt-tl-time { flex: none; font-size: 10px; color: var(--wt-muted-2); font-variant-numeric: tabular-nums; }
        .wt-tl-desc { font-size: 11px; color: var(--wt-muted-fg); white-space: normal; line-height: 1.45; }
        .wt-hist-foot { flex: none; font-size: 11px; color: var(--wt-muted-fg); line-height: 1.45; white-space: normal; }
        .wt-hist-empty-line { font-size: 12px; color: var(--wt-muted-fg); line-height: 1.5; padding: 6px 2px; white-space: normal; }
        .wt-history-bottom { display: grid; grid-template-columns: minmax(0, 1fr) var(--wt-hist-side-w); grid-auto-rows: var(--wt-hist-bottom-h); gap: 12px; align-items: stretch; }
        .wt-hist-top-card { padding: 12px 14px; display: flex; flex-direction: column; gap: 8px; min-width: 0; height: 100%; min-height: 0; overflow: hidden; }
        .wt-hist-top-toolbar { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
        .wt-hist-top-toolbar .wt-search { flex: 1 1 220px; min-width: 160px; }
        .wt-hist-table { flex: 1; min-height: 0; display: flex; flex-direction: column; min-width: 0; overflow: auto; }
        .wt-hist-row { display: grid; grid-template-columns: minmax(140px, 1.4fr) 84px 78px 78px 78px 96px 86px 56px; gap: 8px; align-items: center; padding: 6px 6px; border-radius: 6px; font-size: 12px; cursor: pointer; min-width: 720px; }
        .wt-hist-row:not(.head):hover { background: var(--wt-res-hover); }
        .wt-hist-row.head { cursor: default; color: var(--wt-table-head-fg); font-size: 12px; font-weight: 500; padding-bottom: 7px; background: var(--wt-table-head); border-bottom: 1px solid var(--wt-border-subtle); border-radius: 6px 6px 0 0; }
        .wt-hist-cell { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-hist-cell.num { text-align: right; font-variant-numeric: tabular-nums; }
        .wt-hist-cell.name { font-weight: 550; }
        .wt-hist-cell.spark { height: 20px; display: flex; align-items: center; }
        .wt-hist-cell.spark .wt-spark-svg { width: 74px; height: 20px; }
        .wt-hist-cell.delta.up { color: var(--wt-warning); }
        .wt-hist-cell.delta.down { color: var(--wt-success); }
        .wt-hist-cell.muted { color: var(--wt-muted-2); }
        .wt-hist-table-empty { padding: 14px 6px; font-size: 12px; color: var(--wt-muted-fg); }
        .wt-hist-diag-stack { position: relative; z-index: 2; min-width: 0; height: 100%; min-height: 0; display: flex; flex-direction: column; overflow: visible; padding: 12px 14px; border-radius: 8px; background: var(--wt-card); border: 1px solid var(--wt-border-subtle); box-shadow: none; box-sizing: border-box; }
        .wt-hist-diag-stack .wt-diag-strip { flex: 1; min-height: 0; overflow: auto; gap: 8px; }
        .wt-hist-diag-stack .wt-diag-head { flex: none; }
        .wt-hist-diag-stack .wt-diag-card { background: var(--wt-surface); border-radius: 6px; }
        .wt-hist-diag-stack .wt-diag-card.critical { background: var(--wt-danger-soft); }
        .wt-diag-strip { display: flex; flex-direction: column; gap: 8px; min-width: 0; }
        .wt-diag-strip.compact { margin: 0; }
        .wt-page-processes > .wt-diag-strip { flex: none; margin: 0 14px 8px; flex-direction: column; gap: 6px; }
        .wt-diag-strip-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 0 2px; flex-wrap: wrap; }
        .wt-diag-strip-title { display: flex; align-items: center; gap: 6px; font-size: 11px; font-weight: 600; color: var(--wt-muted-fg); }
        .wt-diag-strip-controls { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
        .wt-diag-switch-label { display: inline-flex; align-items: center; gap: 6px; font-size: 11px; color: var(--wt-muted-fg); cursor: pointer; }
        .wt-diag-switch-label .wt-switch { width: 30px; height: 17px; }
        .wt-diag-switch-label .wt-switch-knob { width: 13px; height: 13px; }
        .wt-diag-switch-label .wt-switch.on .wt-switch-knob { left: 15px; }
        .wt-diag-card.wt-diag-banner { padding: 6px 9px 6px 12px; gap: 0; background: var(--wt-card); border: 1px solid var(--wt-border-subtle); border-left: 3px solid var(--wt-primary); border-radius: 7px; box-shadow: none; }
        .wt-diag-card.wt-diag-banner.warning { border-left-color: var(--wt-warning); }
        .wt-diag-card.wt-diag-banner.critical { background: var(--wt-danger-soft); border-color: var(--wt-danger-border); border-left-color: var(--wt-danger); }
        .wt-diag-banner .wt-diag-banner-head { gap: 6px; min-width: 0; flex-wrap: nowrap; }
        .wt-diag-banner .wt-diag-banner-head .wt-icon-btn { width: 22px; height: 22px; flex: none; }
        .wt-diag-banner .wt-diag-banner-head .wt-diag-title { flex: 0 1 auto; max-width: 34%; }
        .wt-diag-banner .wt-diag-banner-summary { flex: 1; min-width: 40px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 11px; color: var(--wt-fg2); line-height: 1.5; }
        .wt-diag-banner .wt-diag-banner-actions { flex: none; flex-direction: row; flex-wrap: nowrap; gap: 4px; justify-content: flex-end; }
        .wt-diag-banner .wt-diag-banner-actions .wt-btn { height: 22px; padding: 0 7px; font-size: 11px; gap: 4px; }
        .wt-diag-compact-row { display: flex; align-items: stretch; gap: 6px; min-width: 0; }
        .wt-diag-compact { flex: 1 1 0; min-width: 0; height: 34px; padding: 0 8px 0 10px; border-radius: 6px; background: var(--wt-card); border: 1px solid var(--wt-border-subtle); border-left: 3px solid var(--wt-primary); display: flex; align-items: center; cursor: pointer; box-sizing: border-box; }
        .wt-diag-compact:hover { background: var(--wt-res-hover); }
        .wt-diag-compact.warning { border-left-color: var(--wt-warning); }
        .wt-diag-compact.critical { border-left-color: var(--wt-danger); background: var(--wt-danger-soft); border-color: var(--wt-danger-border); }
        .wt-diag-compact-title { font-size: 11px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-diag-compact-more { flex: none; width: 38px; height: 34px; border-radius: 6px; background: var(--wt-card); border: 1px solid var(--wt-border-subtle); color: var(--wt-fg2); display: flex; align-items: center; justify-content: center; cursor: pointer; font-size: 15px; font-weight: 600; box-sizing: border-box; }
        .wt-diag-compact-more:hover { background: var(--wt-res-hover); }
        .wt-diag-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
        .wt-diag-head-actions { display: flex; align-items: center; gap: 6px; min-width: 0; flex-wrap: wrap; justify-content: flex-end; }
        .wt-diag-card { display: flex; flex-direction: column; gap: 5px; padding: 10px 11px; border-radius: 7px; background: var(--wt-card); border-left: 3px solid var(--wt-primary); min-width: 0; }
        .wt-diag-card.warning { border-left-color: var(--wt-warning); }
        .wt-diag-card.critical { border-left-color: var(--wt-danger); background: var(--wt-danger-soft); }
        .wt-diag-card-head { display: flex; align-items: center; gap: 6px; }
        .wt-diag-sev { flex: none; font-size: 10px; font-weight: 600; padding: 1px 5px; border-radius: 4px; background: var(--wt-primary-soft); color: var(--wt-primary); }
        .wt-diag-sev.warning { background: var(--wt-warning-soft); color: var(--wt-warning); }
        .wt-diag-sev.critical { background: var(--wt-danger-soft); color: var(--wt-danger); }
        .wt-diag-sev.error { background: var(--wt-danger-soft); color: var(--wt-danger); }
        .wt-diag-title { flex: 1; min-width: 0; font-size: 12px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-diag-confidence { flex: none; font-size: 10px; color: var(--wt-muted-fg); font-variant-numeric: tabular-nums; }
        .wt-diag-summary { font-size: 11px; color: var(--wt-fg2); line-height: 1.5; white-space: normal; }
        .wt-diag-evidence { display: flex; flex-direction: column; gap: 2px; }
        .wt-diag-evidence-row { display: flex; justify-content: space-between; gap: 8px; padding: 3px 4px; border-radius: 4px; font-size: 11px; }
        .wt-diag-evidence-row.clickable { cursor: pointer; }
        .wt-diag-evidence-row.clickable:hover { background: var(--wt-res-hover); }
        .wt-diag-evidence-label { color: var(--wt-muted-fg); flex: none; }
        .wt-diag-evidence-value { text-align: right; min-width: 0; overflow-wrap: anywhere; }
        .wt-diag-explanation { font-size: 10px; color: var(--wt-muted-fg); line-height: 1.45; white-space: normal; }
        .wt-diag-actions { display: flex; flex-wrap: wrap; gap: 5px; }
        .wt-card.wt-hist-replay-card { flex: none; min-height: auto; display: flex; flex-direction: column; gap: 7px; padding: 12px 14px; border-left: 3px solid var(--wt-primary); }
        .wt-hist-warn-list { flex: 1; min-height: 0; overflow: auto; display: flex; flex-direction: column; gap: 5px; }
        .wt-hist-warn-list .wt-warn-history-summary { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .wt-warn-history-tip { position: absolute; z-index: 40; right: calc(100% + 10px); left: auto; width: 320px; max-width: 60vw; display: none; flex-direction: column; gap: 3px; padding: 9px 11px; border-radius: 8px; border: 1px solid var(--wt-border-subtle); background: var(--wt-elevated); color: var(--wt-card-fg); box-shadow: var(--wt-shadow-tip); pointer-events: none; box-sizing: border-box; }
        .wt-app .wt-warn-history-tip .wt-warn-history-tip-title { display: block; width: 100%; font-size: 12px; font-weight: 650; line-height: 1.4; white-space: normal; overflow-wrap: anywhere; word-break: break-word; }
        .wt-app .wt-warn-history-tip .wt-warn-history-tip-summary { display: block; width: 100%; font-size: 11.5px; color: var(--wt-fg2); line-height: 1.55; white-space: normal; overflow-wrap: anywhere; word-break: break-word; }
        .wt-warn-history-tip-arrow { position: absolute; right: -6px; top: 14px; width: 0; height: 0; border-top: 5px solid transparent; border-bottom: 5px solid transparent; border-left: 6px solid var(--wt-elevated); }
        .wt-hist-replay-metrics { font-size: 12px; color: var(--wt-fg2); font-variant-numeric: tabular-nums; white-space: normal; }
        .wt-hist-replay-list { display: flex; flex-wrap: wrap; gap: 6px; }
        .wt-hist-replay-chip { display: inline-flex; align-items: center; gap: 6px; padding: 4px 8px; border-radius: 5px; background: var(--wt-surface); font-size: 11px; cursor: pointer; }
        .wt-hist-replay-chip:hover { background: var(--wt-res-hover); }
        .wt-hidden { display: none; }
        .wt-settings-section-label { font-size: 12px; font-weight: 600; color: var(--wt-fg2); margin-top: 6px; }
        .wt-hist-settings-card { display: flex; flex-direction: column; gap: 6px; padding: 10px 12px; border-radius: 6px; background: var(--wt-surface); }
        .wt-hist-settings-status { font-size: 12px; color: var(--wt-fg2); line-height: 1.5; white-space: normal; }
        .wt-rule-row { display: flex; align-items: center; justify-content: space-between; gap: 10px; padding: 8px 10px; border-radius: 6px; background: var(--wt-surface); }
        .wt-warn-history-scroll { max-height: 300px; overflow-y: auto; overflow-x: hidden; padding-right: 2px; }
        .wt-warn-disclosure { display: flex; align-items: center; gap: 8px; width: 100%; min-height: 36px; padding: 0 10px; border-radius: 6px; border: none; background: var(--wt-surface); color: var(--wt-fg); cursor: pointer; font-size: 12px; font-weight: 600; box-sizing: border-box; }
        .wt-warn-disclosure:hover { background: var(--wt-hover); }
        .wt-warn-disclosure .wt-ico { flex: none; color: var(--wt-muted-fg); }
        .wt-warn-disclosure-title { flex: 1 1 auto; min-width: 0; }
        .wt-warn-disclosure-count { flex: none; font-size: 11px; font-weight: 400; color: var(--wt-muted-fg); font-variant-numeric: tabular-nums; }
        .wt-warn-disclosure-action { flex: none; font-size: 11px; font-weight: 400; color: var(--wt-primary); }
        .wt-warn-history-list { display: flex; flex-direction: column; gap: 5px; }
        .wt-warn-history-row { display: flex; flex-direction: column; gap: 3px; padding: 8px 10px; border-radius: 6px; background: var(--wt-surface); min-width: 0; }
        .wt-warn-history-row.clickable { cursor: pointer; }
        .wt-warn-history-row.clickable:hover { background: var(--wt-res-hover); }
        .wt-warn-history-head { display: flex; align-items: center; gap: 6px; min-width: 0; }
        .wt-warn-history-title { flex: 1; min-width: 0; font-size: 12px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .wt-warn-history-meta { flex: none; font-size: 10px; color: var(--wt-muted-2); font-variant-numeric: tabular-nums; }
        .wt-warn-history-summary { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.45; white-space: normal; overflow-wrap: anywhere; }
        .wt-rule-editor { display: flex; flex-direction: column; gap: 8px; padding: 10px 12px; border-radius: 6px; background: var(--wt-surface); }
        .wt-rule-editor .wt-input { width: 100%; box-sizing: border-box; }
        .wt-diag-section { display: flex; flex-direction: column; gap: 5px; margin-top: 8px; padding-top: 8px; border-top: 1px solid var(--wt-line); }
        .wt-diag-section.wt-diag-section-first { margin-top: 0; padding-top: 0; border-top: none; }
        .wt-diag-section-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
        .wt-diag-section-title { font-size: 12px; font-weight: 600; color: var(--wt-fg2); }
        .wt-diag-note { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.5; white-space: normal; }
        .wt-diag-chain { display: flex; flex-direction: column; gap: 4px; }
        .wt-diag-chain-node { padding: 5px 7px; border-radius: 5px; background: var(--wt-surface); font-size: 11px; line-height: 1.45; overflow-wrap: anywhere; }
        .wt-diag-chain-node.clickable { cursor: pointer; }
        .wt-diag-chain-node.clickable:hover { background: var(--wt-res-hover); }
        .wt-diag-chain-node.deadlock { background: var(--wt-danger-soft); color: var(--wt-danger); }
        .wt-diag-leak { display: flex; flex-direction: column; gap: 4px; margin-top: 8px; padding: 8px 10px; border-radius: 6px; background: var(--wt-warning-soft); }
        .wt-diag-leak .wt-diag-actions { margin-top: 2px; }
        .wt-diag-detail-card { gap: 6px; }
        .wt-trust-actions { display: flex; flex-wrap: wrap; gap: 6px; padding-top: 2px; }
        .wt-detail-tools { display: flex; flex-direction: column; }
        .wt-detail-tool { display: flex; align-items: flex-start; justify-content: space-between; gap: 10px; flex-wrap: wrap; padding: 8px 0; }
        .wt-detail-tool:first-child { padding-top: 2px; }
        .wt-detail-tool:last-child { padding-bottom: 2px; }
        .wt-detail-tool + .wt-detail-tool { border-top: 1px solid var(--wt-line); }
        .wt-detail-tool-main { flex: 1 1 170px; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .wt-detail-tool-title { font-size: 12px; font-weight: 600; color: var(--wt-fg); line-height: 1.35; }
        .wt-detail-tool-desc { font-size: 11px; color: var(--wt-muted-fg); line-height: 1.5; white-space: normal; overflow-wrap: anywhere; }
        .wt-detail-tool-action { flex: none; max-width: 100%; }
        .wt-detail-tool-action .wt-btn { height: 26px; padding: 0 9px; font-size: 11.5px; border-radius: 6px; }
        .wt-app .wt-diag-note,
        .wt-app .wt-detail-tool-title,
        .wt-app .wt-detail-tool-desc,
        .wt-app .wt-detail-card-sub,
        .wt-app .wt-kv-value { white-space: normal; overflow-wrap: anywhere; }
        .wt-app .wt-diag-chain-node,
        .wt-app .wt-diag-chain-node text { white-space: normal; overflow-wrap: anywhere; }
        /* Soft daylight sheen from above for dark elevated surfaces (texture / unified ambient light). */
        .wt-app[data-wt-dark="true"] .wt-card,
        .wt-app[data-wt-dark="true"] .wt-dialog,
        .wt-app[data-wt-dark="true"] .wt-palette,
        .wt-app[data-wt-dark="true"] .wt-menu,
        .wt-app[data-wt-dark="true"] .wt-toast,
        .wt-app[data-wt-dark="true"] .wt-settings,
        .wt-app[data-wt-dark="true"] .wt-sheet,
        .wt-app[data-wt-dark="true"] .wt-sheet-panel {
            background-image: linear-gradient(180deg, rgba(255, 255, 255, 0.035) 0%, rgba(255, 255, 255, 0.012) 34%, rgba(255, 255, 255, 0) 68%);
        }
        @container app (max-width: 1040px) {
            .wt-kpi-grid { grid-template-columns: repeat(3, minmax(0, 1fr)); }
            .wt-history-grid, .wt-history-bottom { grid-template-columns: minmax(0, 1fr); }
        }
        @container app (max-width: 760px) {
            .wt-kpi-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
        }
        """;
}
