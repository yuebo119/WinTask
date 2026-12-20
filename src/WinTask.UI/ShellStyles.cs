namespace WinTask.UI;

/// <summary>Global stylesheet for the WinTask shell, process page, performance page and overlays.</summary>
public static class ShellStyles
{
    public const string Css = """
        .wt-app {
            --wt-bg: var(--background, #ffffff);
            --wt-fg: var(--foreground, #18181b);
            --wt-muted: var(--muted, #f4f4f5);
            --wt-muted-fg: var(--muted-foreground, #71717a);
            --wt-border: var(--border, #e4e4e7);
            --wt-card: var(--card, #ffffff);
            --wt-card-fg: var(--card-foreground, #18181b);
            --wt-primary: var(--primary, #2563eb);
            --wt-primary-fg: var(--primary-foreground, #ffffff);
            --wt-destructive: var(--destructive, #dc2626);
            --wt-accent: var(--accent, #f4f4f5);
            --wt-input: var(--input, #e4e4e7);
            --wt-secondary: var(--secondary, #f4f4f5);
            --wt-ring: var(--ring, #2563eb);
            --wt-hover: rgba(24, 24, 27, 0.04);
            --wt-sel: rgba(37, 99, 235, 0.12);
            --wt-group-bg: rgba(24, 24, 27, 0.03);
            --wt-heat-low-bg: rgba(34, 197, 94, 0.14);
            --wt-heat-low-fg: #15803d;
            --wt-heat-mid-bg: rgba(245, 158, 11, 0.18);
            --wt-heat-mid-fg: #b45309;
            --wt-heat-high-bg: rgba(249, 115, 22, 0.22);
            --wt-heat-high-fg: #c2410c;
            --wt-heat-critical-bg: rgba(239, 68, 68, 0.24);
            --wt-heat-critical-fg: #b91c1c;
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
            font-family: "Segoe UI Variable", "Segoe UI", "Microsoft YaHei UI", "Microsoft YaHei", sans-serif;
            font-size: 13px;
            line-height: 1.45;
        }
        .wt-app[data-wt-dark="true"] {
            --wt-bg: var(--background, #09090b);
            --wt-fg: var(--foreground, #fafafa);
            --wt-muted: var(--muted, #27272a);
            --wt-muted-fg: var(--muted-foreground, #a1a1aa);
            --wt-border: var(--border, #27272a);
            --wt-card: var(--card, #09090b);
            --wt-card-fg: var(--card-foreground, #fafafa);
            --wt-accent: var(--accent, #27272a);
            --wt-input: var(--input, #27272a);
            --wt-secondary: var(--secondary, #27272a);
            --wt-hover: rgba(250, 250, 250, 0.06);
            --wt-sel: rgba(96, 165, 250, 0.2);
            --wt-group-bg: rgba(250, 250, 250, 0.05);
            --wt-heat-low-bg: rgba(34, 197, 94, 0.2);
            --wt-heat-low-fg: #86efac;
            --wt-heat-mid-bg: rgba(245, 158, 11, 0.24);
            --wt-heat-mid-fg: #fcd34d;
            --wt-heat-high-bg: rgba(249, 115, 22, 0.28);
            --wt-heat-high-fg: #fdba74;
            --wt-heat-critical-bg: rgba(239, 68, 68, 0.32);
            --wt-heat-critical-fg: #fca5a5;
        }
        .wt-app[data-wt-contrast="high"] {
            --wt-border: #000000;
            --wt-muted-fg: #27272a;
            --wt-hover: rgba(0, 0, 0, 0.08);
            --wt-sel: rgba(0, 0, 255, 0.16);
        }
        .wt-app[data-wt-contrast="high"][data-wt-dark="true"] {
            --wt-border: #ffffff;
            --wt-muted-fg: #f4f4f5;
            --wt-hover: rgba(255, 255, 255, 0.12);
            --wt-sel: rgba(147, 197, 253, 0.28);
        }
        .wt-app[data-wt-contrast="high"] .wt-btn,
        .wt-app[data-wt-contrast="high"] .wt-card,
        .wt-app[data-wt-contrast="high"] .wt-info-card,
        .wt-app[data-wt-contrast="high"] .wt-stat-card,
        .wt-app[data-wt-contrast="high"] .wt-chart-card,
        .wt-app[data-wt-contrast="high"] .wt-dialog,
        .wt-app[data-wt-contrast="high"] .wt-menu,
        .wt-app[data-wt-contrast="high"] .wt-input {
            border-width: 2px;
        }
        .wt-app[data-wt-contrast="high"] .wt-tab.active,
        .wt-app[data-wt-contrast="high"] .wt-pt-data.selected {
            outline: 2px solid var(--wt-primary);
            outline-offset: -2px;
        }
        .wt-app *, .wt-app *::before, .wt-app *::after { box-sizing: border-box; }
        .wt-app text, .wt-app span { white-space: nowrap; }

        /* ---------- shell ---------- */
        .wt-titlebar {
            display: flex;
            align-items: center;
            height: 44px;
            flex: none;
            gap: 8px;
            padding-left: 12px;
            border-bottom: 1px solid var(--wt-border);
            background: var(--wt-bg);
            user-select: none;
        }
        .wt-title-left { display: flex; align-items: center; gap: 8px; flex: none; }
        .wt-brand-logo {
            width: 22px; height: 22px; border-radius: 6px;
            display: flex; align-items: center; justify-content: center;
            background: linear-gradient(135deg, #2563eb, #06b6d4);
            color: #ffffff; font-weight: 800; font-size: 12px;
        }
        .wt-brand-name { font-weight: 650; font-size: 13px; }
        .wt-brand-img { border-radius: 6px; flex: none; }
        .wt-about-icon { border-radius: 12px; }
        .wt-version-pill, .wt-proto-pill {
            font-size: 10px; padding: 1px 6px; border-radius: 999px;
            border: 1px solid var(--wt-border); color: var(--wt-muted-fg);
            background: var(--wt-muted);
        }
        .wt-proto-pill { color: var(--wt-primary); border-color: transparent; }
        .wt-cmd-trigger {
            display: flex; align-items: center; gap: 8px;
            height: 30px; width: 320px; flex: 0 1 320px; min-width: 120px;
            padding: 0 10px; margin-left: 12px;
            border: 1px solid var(--wt-border); border-radius: 8px;
            background: var(--wt-muted); color: var(--wt-muted-fg);
            cursor: pointer; font-size: 12px;
        }
        .wt-cmd-trigger:hover { border-color: var(--wt-input); color: var(--wt-fg); }
        .wt-cmd-placeholder { flex: 1; overflow: hidden; text-overflow: ellipsis; text-align: left; }
        .wt-kbd {
            font-size: 10px; padding: 0 5px; border-radius: 4px;
            border: 1px solid var(--wt-border); background: var(--wt-card); color: var(--wt-muted-fg);
        }
        .wt-drag { flex: 1; height: 100%; min-width: 12px; }
        .wt-title-right { display: flex; align-items: center; gap: 2px; height: 100%; flex: none; }
        .wt-icon-btn {
            width: 32px; height: 32px; border-radius: 6px;
            display: flex; align-items: center; justify-content: center;
            cursor: pointer; color: var(--wt-fg); font-size: 14px;
        }
        .wt-icon-btn:hover { background: var(--wt-accent); }
        .wt-win-sep { width: 1px; height: 18px; background: var(--wt-border); margin: 0 4px; }
        .wt-win-btn {
            width: 44px; height: 44px; display: flex; align-items: center; justify-content: center;
            cursor: pointer; color: var(--wt-fg); font-size: 12px;
        }
        .wt-win-btn:hover { background: var(--wt-accent); }
        .wt-win-btn.close:hover { background: #e81123; color: #ffffff; }

        .wt-menubar {
            display: flex; align-items: center; height: 30px; flex: none; gap: 2px;
            padding: 0 8px; border-bottom: 1px solid var(--wt-border);
            background: var(--wt-bg); font-size: 12px; position: relative;
        }
        .wt-menu-trigger { padding: 3px 8px; border-radius: 4px; cursor: pointer; }
        .wt-menu-trigger:hover, .wt-menu-trigger.open { background: var(--wt-accent); }

        .wt-tabs {
            display: flex; align-items: center; height: 40px; flex: none; gap: 2px;
            padding: 0 12px; border-bottom: 1px solid var(--wt-border); background: var(--wt-bg);
        }
        .wt-tab {
            display: flex; align-items: center; gap: 6px; height: 30px; padding: 0 12px;
            border-radius: 6px; cursor: pointer; color: var(--wt-muted-fg); font-size: 12px;
            border: 1px solid transparent;
        }
        .wt-tab:hover { background: var(--wt-accent); color: var(--wt-fg); }
        .wt-tab.active { background: var(--wt-muted); color: var(--wt-fg); font-weight: 600; border-color: var(--wt-border); }
        .wt-tab-badge { font-size: 10px; padding: 0 4px; border-radius: 4px; background: var(--wt-muted); color: var(--wt-muted-fg); font-weight: 500; }
        .wt-sampling { margin-left: auto; display: flex; align-items: center; gap: 6px; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-pulse-dot { width: 6px; height: 6px; border-radius: 999px; background: #22c55e; display: inline-block; }
        .wt-pulse-dot.paused { background: #f59e0b; }

        .wt-content { flex: 1; min-height: 0; min-width: 0; display: flex; position: relative; overflow: hidden; }
        .wt-page { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; padding: 12px; gap: 10px; overflow: hidden; }
        .wt-statusbar {
            display: flex; align-items: center; justify-content: space-between; gap: 8px;
            height: 30px; flex: none; padding: 0 12px; border-top: 1px solid var(--wt-border);
            background: var(--wt-bg); font-size: 11px; color: var(--wt-muted-fg);
        }
        .wt-status-group { display: flex; align-items: center; gap: 8px; min-width: 0; overflow: hidden; }
        .wt-status-sep { width: 1px; height: 12px; background: var(--wt-border); flex: none; }
        .wt-status-badge { display: inline-flex; align-items: center; gap: 4px; padding: 1px 6px; border-radius: 4px; border: 1px solid var(--wt-border); background: var(--wt-muted); color: var(--wt-fg); }
        .wt-live-dot { width: 6px; height: 6px; border-radius: 999px; background: #22c55e; display: inline-block; }
        .wt-live-dot.paused { background: #f59e0b; }

        /* ---------- common controls ---------- */
        .wt-btn {
            display: inline-flex; align-items: center; justify-content: center; gap: 6px;
            height: 30px; padding: 0 12px; border-radius: 6px;
            border: 1px solid var(--wt-border); background: var(--wt-card); color: var(--wt-card-fg);
            font-size: 12px; cursor: pointer; white-space: nowrap;
        }
        .wt-btn:hover { background: var(--wt-accent); }
        .wt-btn.primary { background: var(--wt-primary); border-color: transparent; color: var(--wt-primary-fg); }
        .wt-btn.danger { background: var(--wt-destructive); border-color: transparent; color: #ffffff; }
        .wt-btn.danger-soft { color: var(--wt-destructive); background: rgba(220, 38, 38, 0.08); border-color: transparent; }
        .wt-btn.ghost { background: transparent; border-color: transparent; }
        .wt-btn.ghost:hover { background: var(--wt-accent); }
        .wt-btn.small { height: 24px; padding: 0 8px; font-size: 11px; }
        .wt-btn.icon { width: 30px; padding: 0; }
        .wt-btn.disabled { opacity: 0.5; cursor: default; }
        .wt-input {
            height: 30px; padding: 0 10px; border-radius: 6px; border: 1px solid var(--wt-input);
            background: var(--wt-bg); color: var(--wt-fg); font-size: 12px; outline: none; min-width: 0;
        }
        .wt-input:focus { border-color: var(--wt-ring); }
        .wt-select {
            height: 30px; padding: 0 8px; border-radius: 6px; border: 1px solid var(--wt-input);
            background: var(--wt-card); color: var(--wt-card-fg); font-size: 12px; cursor: pointer;
        }
        .wt-card {
            flex: 1; min-height: 0; min-width: 0; display: flex; flex-direction: column;
            border: 1px solid var(--wt-border); border-radius: 8px; background: var(--wt-card); overflow: hidden;
        }
        .wt-chip { padding: 2px 7px; border-radius: 4px; background: var(--wt-muted); font-size: 11px; color: var(--wt-muted-fg); }

        /* ---------- process page ---------- */
        .wt-toolbar { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; min-height: 32px; flex: none; }
        .wt-toolbar-spacer { flex: 1; min-width: 4px; }
        .wt-seg { display: inline-flex; gap: 2px; padding: 2px; border-radius: 6px; background: var(--wt-muted); }
        .wt-seg-btn { height: 26px; padding: 0 10px; border-radius: 4px; display: inline-flex; align-items: center; gap: 5px; font-size: 12px; color: var(--wt-muted-fg); cursor: pointer; }
        .wt-seg-btn.active { background: var(--wt-card); color: var(--wt-card-fg); font-weight: 600; border: 1px solid var(--wt-border); }
        .wt-search {
            display: flex; align-items: center; gap: 6px; height: 30px; padding: 0 8px;
            border: 1px solid var(--wt-input); border-radius: 6px; background: var(--wt-bg);
            flex: 1 1 160px; max-width: 360px; min-width: 140px;
        }
        .wt-search input { flex: 1; min-width: 0; border: none; outline: none; background: transparent; color: var(--wt-fg); font-size: 12px; height: 100%; }
        .wt-selbar {
            display: flex; align-items: center; gap: 8px; flex-wrap: wrap;
            min-height: 34px; padding: 4px 10px; border-radius: 6px; border: 1px solid var(--wt-border);
            background: var(--wt-muted); font-size: 12px; flex: none;
        }
        .wt-sel-count { font-weight: 600; }

        .wt-pt { flex: 1; height: 100%; min-height: 0; min-width: 0; display: flex; flex-direction: column; font-size: 12px; }
        .wt-pt-hscroll { flex: 1; min-height: 0; overflow-x: auto; overflow-y: hidden; display: flex; }
        .wt-pt-inner { flex: 1; height: 100%; min-height: 0; min-width: var(--wt-minw, 700px); display: flex; flex-direction: column; }
        .wt-pt-body { flex: 1; min-height: 0; display: flex; flex-direction: column; }
        .wt-pt-row {
            display: grid; grid-template-columns: var(--wt-cols); align-items: center;
            height: var(--wt-row-h, 32px); flex: none; box-sizing: border-box;
            background: transparent;
        }
        .wt-pt-head {
            height: 36px; background: var(--wt-muted); color: var(--wt-muted-fg);
            font-weight: 600; border-bottom: 1px solid var(--wt-border);
        }
        .wt-pt-head-cell {
            position: relative; display: flex; align-items: center; height: 100%;
            padding: 0 8px; overflow: hidden; white-space: nowrap; cursor: pointer; user-select: none;
        }
        .wt-pt-head-cell.num { justify-content: flex-end; }
        .wt-pt-head-cell.name { position: relative; z-index: 3; background: var(--wt-muted); transform: translateX(var(--wt-pt-scrollx, 0px)); }
        .wt-head-content { display: flex; align-items: center; overflow: hidden; text-overflow: ellipsis; }
        .wt-head-title { overflow: hidden; text-overflow: ellipsis; }
        .wt-head-summary { color: var(--wt-muted-fg); font-weight: 500; }
        .wt-sort-arrow { color: var(--wt-primary); font-size: 10px; }
        .wt-col-resizer {
            position: absolute; top: 0; right: -3px; width: 7px; height: 100%;
            cursor: col-resize; z-index: 4; background: transparent;
        }
        .wt-col-resizer:hover, .wt-col-resizer:focus-visible { background: rgba(37, 99, 235, 0.35); outline: none; }
        .wt-pt-data {
            border-bottom: 1px solid var(--wt-border); cursor: default;
        }
        .wt-pt-data.selected { background: var(--wt-sel); }
        .wt-pt-group { background: var(--wt-group-bg); font-weight: 600; }
        .wt-pt-cell {
            height: 100%; padding: 0 8px; overflow: hidden; white-space: nowrap; text-overflow: ellipsis;
            display: flex; align-items: center; gap: 6px; min-width: 0;
        }
        .wt-pt-cell.num { justify-content: flex-end; font-variant-numeric: tabular-nums; }
        .wt-pt-cell.name { position: relative; z-index: 2; background: var(--wt-pt-name-bg, transparent); transform: translateX(var(--wt-pt-scrollx, 0px)); }
        .wt-pt-data.selected .wt-pt-cell.name { background: var(--wt-sel); }
        .wt-pt-group .wt-pt-cell.name { background: var(--wt-muted); }
        .wt-d1 .wt-pt-cell.name { padding-left: 24px; }
        .wt-d2 .wt-pt-cell.name { padding-left: 38px; }
        .wt-d3 .wt-pt-cell.name { padding-left: 52px; }
        .wt-d4 .wt-pt-cell.name { padding-left: 66px; }
        .wt-d5 .wt-pt-cell.name { padding-left: 80px; }
        .wt-d6 .wt-pt-cell.name { padding-left: 94px; }
        .wt-chevron { width: 14px; flex: none; text-align: center; cursor: pointer; color: var(--wt-muted-fg); }
        .wt-chevron-space { width: 14px; flex: none; }
        .wt-proc-icon {
            width: 16px; height: 16px; border-radius: 4px; flex: none; display: inline-flex; align-items: center; justify-content: center;
            background: rgba(37, 99, 235, 0.14); color: var(--wt-primary); font-size: 10px; font-weight: 700;
        }
        .wt-proc-icon.group { background: var(--wt-muted); color: var(--wt-fg); }
        .wt-proc-name { overflow: hidden; text-overflow: ellipsis; }
        .wt-group-count { color: var(--wt-muted-fg); font-weight: 500; }
        .wt-row-more {
            margin-left: auto; width: 22px; height: 22px; border-radius: 4px; flex: none;
            display: inline-flex; align-items: center; justify-content: center; opacity: 0.45; cursor: pointer; color: var(--wt-muted-fg);
        }
        .wt-row-more:hover { background: var(--wt-accent); color: var(--wt-fg); opacity: 1; }
        .wt-status-badge { padding: 1px 6px; border-radius: 4px; font-size: 11px; background: var(--wt-muted); color: var(--wt-muted-fg); }
        .wt-status-badge.running { background: rgba(34, 197, 94, 0.14); color: #15803d; }
        .wt-status-badge.efficiency { background: rgba(37, 99, 235, 0.14); color: #1d4ed8; }
        .wt-status-badge.suspended { background: rgba(245, 158, 11, 0.18); color: #b45309; }
        .wt-status-badge.hung { background: rgba(239, 68, 68, 0.18); color: #b91c1c; }
        .wt-status-badge.group { background: transparent; padding: 0; }
        .wt-app[data-wt-dark="true"] .wt-status-badge.running { color: #86efac; }
        .wt-app[data-wt-dark="true"] .wt-status-badge.efficiency { color: #93c5fd; }
        .wt-app[data-wt-dark="true"] .wt-status-badge.suspended { color: #fcd34d; }
        .wt-app[data-wt-dark="true"] .wt-status-badge.hung { color: #fca5a5; }
        .wt-heat { padding: 1px 6px; border-radius: 4px; font-variant-numeric: tabular-nums; }
        .heat-low { background: var(--wt-heat-low-bg); color: var(--wt-heat-low-fg); }
        .heat-mid { background: var(--wt-heat-mid-bg); color: var(--wt-heat-mid-fg); }
        .heat-high { background: var(--wt-heat-high-bg); color: var(--wt-heat-high-fg); }
        .heat-critical { background: var(--wt-heat-critical-bg); color: var(--wt-heat-critical-fg); }
        .heat-none, .na { background: transparent; color: var(--wt-muted-fg); }
        .wt-power-badge { padding: 1px 6px; border-radius: 4px; font-size: 11px; }
        .wt-power-badge.p0 { background: rgba(34, 197, 94, 0.14); color: #15803d; }
        .wt-power-badge.p1 { background: rgba(56, 189, 248, 0.16); color: #0369a1; }
        .wt-power-badge.p2 { background: rgba(37, 99, 235, 0.14); color: #1d4ed8; }
        .wt-power-badge.p3 { background: rgba(245, 158, 11, 0.2); color: #b45309; }
        .wt-power-badge.p4 { background: rgba(239, 68, 68, 0.2); color: #b91c1c; }
        .wt-power-badge.pna { background: transparent; color: var(--wt-muted-fg); }
        .wt-app[data-wt-dark="true"] .wt-power-badge.p0 { color: #86efac; }
        .wt-app[data-wt-dark="true"] .wt-power-badge.p1 { color: #7dd3fc; }
        .wt-app[data-wt-dark="true"] .wt-power-badge.p2 { color: #93c5fd; }
        .wt-app[data-wt-dark="true"] .wt-power-badge.p3 { color: #fcd34d; }
        .wt-app[data-wt-dark="true"] .wt-power-badge.p4 { color: #fca5a5; }
        .wt-pt-empty { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 6px; color: var(--wt-muted-fg); }
        .wt-empty-title { font-size: 14px; font-weight: 600; color: var(--wt-fg); }
        .wt-empty-sub { font-size: 12px; }

        /* ---------- detail sheet ---------- */
        .wt-sheet-panel {
            position: absolute; top: 0; right: 0; bottom: 0; width: 448px; max-width: 78%;
            display: flex; flex-direction: column; background: var(--wt-card); color: var(--wt-card-fg);
            border-left: 1px solid var(--wt-border); box-shadow: -12px 0 32px rgba(0, 0, 0, 0.12);
            z-index: 30; overflow: hidden;
        }
        .wt-sheet-header { padding: 14px 16px; border-bottom: 1px solid var(--wt-border); display: flex; align-items: flex-start; justify-content: space-between; gap: 10px; }
        .wt-sheet-title { font-size: 15px; font-weight: 650; }
        .wt-sheet-sub { font-size: 12px; color: var(--wt-muted-fg); }
        .wt-sheet-body { flex: 1; min-height: 0; overflow: auto; padding: 14px 16px; display: flex; flex-direction: column; gap: 14px; }
        .wt-sheet-section { display: flex; flex-direction: column; gap: 6px; }
        .wt-section-title { font-size: 11px; font-weight: 600; color: var(--wt-muted-fg); text-transform: uppercase; letter-spacing: 0.03em; }
        .wt-kv { display: grid; grid-template-columns: 104px minmax(0, 1fr); gap: 4px 10px; font-size: 12px; }
        .wt-kv-key { color: var(--wt-muted-fg); }
        .wt-kv-value { overflow-wrap: anywhere; white-space: normal; }
        .wt-kv-value.mono { font-family: "Cascadia Mono", Consolas, monospace; font-size: 11px; }
        .wt-mini-chart { height: 56px; display: flex; align-items: flex-end; gap: 1px; padding: 4px; border: 1px solid var(--wt-border); border-radius: 6px; background: var(--wt-bg); }
        .wt-mini-bar { flex: 1; background: var(--wt-primary); opacity: 0.6; border-radius: 1px 1px 0 0; }

        /* ---------- performance page ---------- */
        .wt-perf { flex: 1; min-height: 0; min-width: 0; display: flex; }
        .wt-perf-side {
            width: 252px; flex: none; display: flex; flex-direction: column;
            border: 1px solid var(--wt-border); border-radius: 8px; background: var(--wt-card); overflow: hidden;
        }
        .wt-res-head { height: 32px; flex: none; padding: 0 12px; display: flex; align-items: center; justify-content: space-between; font-size: 11px; color: var(--wt-muted-fg); border-bottom: 1px solid var(--wt-border); }
        .wt-res-list { flex: 1; min-height: 0; overflow: auto; padding: 6px; display: flex; flex-direction: column; gap: 2px; }
        .wt-res-item { display: flex; flex-direction: column; gap: 4px; padding: 7px 8px; border-radius: 6px; border: 1px solid transparent; cursor: pointer; }
        .wt-res-item:hover { background: var(--wt-hover); }
        .wt-res-item.active { background: var(--wt-accent); border-color: var(--wt-border); }
        .wt-res-top { display: flex; align-items: center; gap: 6px; min-width: 0; }
        .wt-res-icon { width: 22px; height: 22px; border-radius: 6px; flex: none; display: flex; align-items: center; justify-content: center; background: var(--wt-muted); font-size: 10px; font-weight: 700; color: var(--wt-muted-fg); }
        .wt-res-name { font-weight: 600; font-size: 12px; overflow: hidden; text-overflow: ellipsis; }
        .wt-res-value { margin-left: auto; font-size: 12px; font-variant-numeric: tabular-nums; flex: none; }
        .wt-res-sub { font-size: 11px; color: var(--wt-muted-fg); overflow: hidden; text-overflow: ellipsis; }
        .wt-spark { height: 32px; display: flex; align-items: flex-end; gap: 1px; }
        .wt-spark-bar { flex: 1; min-height: 1px; background: var(--wt-primary); opacity: 0.45; border-radius: 1px 1px 0 0; }
        .wt-perf-main { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 10px; padding-left: 12px; overflow: auto; }
        .wt-perf-head { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; flex: none; }
        .wt-perf-title { font-size: 18px; font-weight: 650; }
        .wt-perf-subtitle { font-size: 12px; color: var(--wt-muted-fg); }
        .wt-perf-actions { margin-left: auto; display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
        .wt-perf-overview { display: grid; grid-template-columns: minmax(0, 1fr) 294px; gap: 10px; align-items: start; }
        .wt-perf-main-col { display: flex; flex-direction: column; gap: 10px; min-width: 0; }
        .wt-core-grid { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 8px; }
        .wt-core-cell { border: 1px solid var(--wt-border); border-radius: 6px; padding: 8px; display: flex; flex-direction: column; gap: 6px; min-width: 0; background: var(--wt-bg); }
        .wt-numa-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; }
        .wt-numa-bar { height: 8px; border-radius: 4px; background: var(--wt-muted); overflow: hidden; }
        .wt-numa-fill { height: 100%; background: var(--wt-primary); border-radius: 4px; }
        .wt-mem-bar { height: 12px; border-radius: 6px; overflow: hidden; display: flex; background: var(--wt-muted); }
        .wt-mem-seg { height: 100%; }
        .wt-mem-used { background: var(--wt-primary); }
        .wt-mem-compressed { background: #8b5cf6; }
        .wt-mem-available { background: #22c55e; }
        .wt-mem-reserved { background: #f59e0b; }
        .wt-legend-note { color: var(--wt-muted-fg); }
        .wt-legend-note.compressed { color: #8b5cf6; }
        .wt-legend-note.available { color: #16a34a; }
        .wt-legend-note.reserved { color: #b45309; }
        .wt-chart-value.small { font-size: 14px; font-weight: 600; }
        .wt-chart-card { border: 1px solid var(--wt-border); border-radius: 8px; background: var(--wt-card); padding: 12px; display: flex; flex-direction: column; gap: 8px; min-height: 280px; min-width: 0; }
        .wt-chart-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; font-size: 12px; font-weight: 600; }
        .wt-chart-value { font-size: 20px; font-weight: 650; font-variant-numeric: tabular-nums; }
        .wt-chart-area { height: 190px; display: flex; align-items: flex-end; gap: 1px; padding: 4px 4px 0; border-left: 1px solid var(--wt-border); border-bottom: 1px solid var(--wt-border); min-width: 0; }
        .wt-chart-slot { flex: 1; height: 100%; display: flex; align-items: flex-end; gap: 1px; min-width: 1px; }
        .wt-chart-bar { flex: 1; min-height: 1px; background: var(--wt-primary); opacity: 0.72; border-radius: 1px 1px 0 0; }
        .wt-chart-bar.second { background: #f59e0b; opacity: 0.75; }
        .wt-chart-bar.empty { opacity: 0; min-height: 0; }
        .wt-chart-foot { display: flex; justify-content: space-between; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-legend { display: flex; align-items: center; gap: 12px; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-legend-dot { width: 8px; height: 8px; border-radius: 2px; display: inline-block; margin-right: 4px; background: var(--wt-primary); }
        .wt-legend-dot.second { background: #f59e0b; }
        .wt-stats { display: flex; flex-direction: column; gap: 8px; min-width: 0; }
        .wt-stat-card { border: 1px solid var(--wt-border); border-radius: 8px; background: var(--wt-card); padding: 10px 12px; display: flex; flex-direction: column; gap: 2px; min-width: 0; }
        .wt-stat-label { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-stat-value { font-size: 18px; font-weight: 650; font-variant-numeric: tabular-nums; }
        .wt-stat-value.small { font-size: 13px; font-weight: 600; }
        .wt-stat-sub { font-size: 11px; color: var(--wt-muted-fg); overflow: hidden; text-overflow: ellipsis; }
        .wt-stat-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; }
        .wt-detail-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; align-items: start; }
        .wt-info-card { border: 1px solid var(--wt-border); border-radius: 8px; background: var(--wt-card); padding: 12px; display: flex; flex-direction: column; gap: 8px; min-width: 0; overflow: hidden; }
        .wt-info-title { font-size: 12px; font-weight: 650; }
        .wt-info-table { width: 100%; border-collapse: collapse; font-size: 12px; table-layout: fixed; }
        .wt-info-table td { padding: 3px 0; border-bottom: 1px solid var(--wt-border); vertical-align: top; overflow-wrap: anywhere; white-space: normal; }
        .wt-info-table td:first-child { color: var(--wt-muted-fg); width: 42%; }
        .wt-info-table tr:last-child td { border-bottom: none; }
        .wt-chip-row { display: flex; flex-wrap: wrap; gap: 4px; }
        .wt-health-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
        .wt-health-card { border: 1px solid var(--wt-border); border-radius: 8px; background: var(--wt-bg); padding: 8px 10px; display: flex; flex-direction: column; gap: 2px; }
        .wt-health-label { font-size: 11px; color: var(--wt-muted-fg); }
        .wt-health-value { font-size: 16px; font-weight: 650; font-variant-numeric: tabular-nums; }
        .wt-smart-table { width: 100%; border-collapse: collapse; font-size: 11px; }
        .wt-smart-table th { text-align: left; color: var(--wt-muted-fg); font-weight: 500; padding: 3px 4px; border-bottom: 1px solid var(--wt-border); }
        .wt-smart-table td { padding: 3px 4px; border-bottom: 1px solid var(--wt-border); overflow-wrap: anywhere; }
        .wt-notice-box { padding: 8px 10px; border-radius: 6px; background: var(--wt-muted); color: var(--wt-muted-fg); font-size: 12px; line-height: 1.5; white-space: normal; }
        .wt-placeholder { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 10px; color: var(--wt-muted-fg); text-align: center; padding: 24px; }
        .wt-placeholder-title { font-size: 18px; font-weight: 650; color: var(--wt-fg); }
        .wt-placeholder-badge { font-size: 11px; padding: 2px 8px; border-radius: 999px; background: var(--wt-muted); color: var(--wt-muted-fg); }

        /* ---------- overlays ---------- */
        .wt-overlay { position: absolute; inset: 0; z-index: 50; display: flex; align-items: center; justify-content: center; background: rgba(0, 0, 0, 0.42); }
        .wt-overlay.palette { align-items: flex-start; padding-top: 9vh; background: rgba(0, 0, 0, 0.32); }
        .wt-dialog { width: min(480px, 92%); max-height: 88%; display: flex; flex-direction: column; overflow: hidden; border-radius: 10px; border: 1px solid var(--wt-border); background: var(--wt-card); color: var(--wt-card-fg); box-shadow: 0 24px 64px rgba(0, 0, 0, 0.35); }
        .wt-dialog.wide { width: min(620px, 94%); }
        .wt-dialog-header { padding: 16px 16px 6px; display: flex; flex-direction: column; gap: 4px; }
        .wt-dialog-title { font-size: 15px; font-weight: 650; }
        .wt-dialog-desc { font-size: 12px; color: var(--wt-muted-fg); white-space: normal; line-height: 1.5; }
        .wt-dialog-body { padding: 8px 16px 12px; overflow: auto; display: flex; flex-direction: column; gap: 10px; }
        .wt-dialog-footer { padding: 12px 16px; display: flex; justify-content: flex-end; gap: 8px; border-top: 1px solid var(--wt-border); flex-wrap: wrap; }
        .wt-menu {
            position: absolute; z-index: 65; min-width: 210px; max-width: 320px; max-height: 72%;
            overflow: auto; padding: 4px; display: flex; flex-direction: column; gap: 1px;
            border: 1px solid var(--wt-border); border-radius: 8px; background: var(--wt-card); color: var(--wt-card-fg);
            box-shadow: 0 12px 32px rgba(0, 0, 0, 0.22);
        }
        .wt-menu-item { min-height: 28px; padding: 4px 10px; border-radius: 4px; display: flex; align-items: center; gap: 8px; font-size: 12px; cursor: pointer; white-space: nowrap; }
        .wt-menu-item:hover { background: var(--wt-accent); }
        .wt-menu-item.disabled { opacity: 0.5; cursor: default; }
        .wt-menu-item.disabled:hover { background: transparent; }
        .wt-menu-item.destructive { color: var(--wt-destructive); }
        .wt-menu-item.checked::before { content: "✓"; color: var(--wt-primary); }
        .wt-menu-shortcut { margin-left: auto; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-menu-reason { font-size: 10px; color: var(--wt-muted-fg); margin-left: 4px; }
        .wt-menu-check { width: 12px; color: var(--wt-primary); font-size: 11px; }
        .wt-menu-check-space { width: 12px; flex: none; }
        .wt-menu-group { display: flex; flex-direction: column; gap: 1px; padding-left: 10px; }
        .wt-menu-sep { height: 1px; background: var(--wt-border); margin: 4px 2px; }
        .wt-menu-title { font-size: 11px; color: var(--wt-muted-fg); padding: 4px 10px 2px; }
        .wt-palette { width: min(620px, 92%); max-height: 76vh; display: flex; flex-direction: column; overflow: hidden; border-radius: 10px; border: 1px solid var(--wt-border); background: var(--wt-card); color: var(--wt-card-fg); box-shadow: 0 24px 64px rgba(0, 0, 0, 0.35); }
        .wt-palette-input { height: 44px; padding: 0 14px; border: none; border-bottom: 1px solid var(--wt-border); outline: none; background: transparent; color: var(--wt-fg); font-size: 14px; }
        .wt-palette-list { overflow: auto; max-height: 396px; padding: 4px; display: flex; flex-direction: column; gap: 1px; }
        .wt-palette-item { padding: 7px 10px; border-radius: 6px; display: flex; align-items: center; gap: 8px; font-size: 13px; cursor: pointer; }
        .wt-palette-item:hover, .wt-palette-item.active { background: var(--wt-accent); }
        .wt-palette-kind { margin-left: auto; font-size: 11px; color: var(--wt-muted-fg); }
        .wt-palette-group { font-size: 11px; color: var(--wt-muted-fg); padding: 6px 10px 2px; }
        .wt-toast-region { position: absolute; right: 16px; bottom: 42px; z-index: 80; display: flex; flex-direction: column; gap: 8px; pointer-events: none; }
        .wt-toast { padding: 8px 14px; border-radius: 8px; background: var(--wt-fg); color: var(--wt-bg); font-size: 12px; box-shadow: 0 10px 28px rgba(0, 0, 0, 0.28); max-width: 380px; white-space: normal; }
        .wt-toast.error { background: #b91c1c; color: #ffffff; }
        .wt-toast.warning { background: #b45309; color: #ffffff; }
        .wt-toast.success { background: #15803d; color: #ffffff; }
        .wt-appmenu { position: absolute; top: 44px; right: 8px; width: 280px; max-height: 82%; }
        .wt-classic-menu { position: absolute; top: 30px; left: 8px; width: 240px; }
        .wt-settings { position: relative; width: 740px; height: 572px; max-width: 94%; max-height: 94%; display: flex; overflow: hidden; border-radius: 10px; border: 1px solid var(--wt-border); background: var(--wt-card); color: var(--wt-card-fg); box-shadow: 0 24px 64px rgba(0, 0, 0, 0.35); }
        .wt-settings-nav { width: 170px; flex: none; padding: 12px 8px; display: flex; flex-direction: column; gap: 2px; border-right: 1px solid var(--wt-border); background: var(--wt-muted); overflow: auto; }
        .wt-settings-nav-item { height: 30px; padding: 0 10px; border-radius: 6px; display: flex; align-items: center; font-size: 12px; cursor: pointer; }
        .wt-settings-nav-item:hover { background: var(--wt-accent); }
        .wt-settings-nav-item.active { background: var(--wt-card); font-weight: 600; border: 1px solid var(--wt-border); }
        .wt-settings-content { flex: 1; min-width: 0; padding: 16px 18px; overflow: auto; display: flex; flex-direction: column; gap: 12px; }
        .wt-settings-title { font-size: 15px; font-weight: 650; }
        .wt-field-row { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 4px 0; }
        .wt-field-text { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
        .wt-field-label { font-size: 13px; }
        .wt-field-desc { font-size: 11px; color: var(--wt-muted-fg); white-space: normal; line-height: 1.4; }
        .wt-switch { width: 36px; height: 20px; border-radius: 999px; background: var(--wt-border); position: relative; cursor: pointer; flex: none; }
        .wt-switch.on { background: var(--wt-primary); }
        .wt-switch-knob { width: 16px; height: 16px; border-radius: 999px; background: #ffffff; position: absolute; top: 2px; left: 2px; box-shadow: 0 1px 2px rgba(0, 0, 0, 0.2); }
        .wt-switch.on .wt-switch-knob { left: 18px; }
        .wt-choice-row { display: flex; gap: 6px; flex-wrap: wrap; }
        .wt-choice { padding: 4px 10px; border-radius: 999px; border: 1px solid var(--wt-border); font-size: 12px; cursor: pointer; }
        .wt-choice.active { background: var(--wt-primary); border-color: transparent; color: var(--wt-primary-fg); }
        .wt-shortcut-table { width: 100%; border-collapse: collapse; font-size: 12px; }
        .wt-shortcut-table td { padding: 4px 0; border-bottom: 1px solid var(--wt-border); }
        .wt-shortcut-table td:last-child { text-align: right; color: var(--wt-muted-fg); font-family: "Cascadia Mono", Consolas, monospace; font-size: 11px; }
        .wt-brand-preview { width: 72px; height: 72px; border-radius: 16px; display: flex; align-items: center; justify-content: center; background: linear-gradient(135deg, #2563eb, #06b6d4); color: #ffffff; font-size: 34px; font-weight: 800; }

        /* ---------- responsive container queries ---------- */
        @container app (max-width: 1279px) {
            .wt-version-pill { display: none; }
            .wt-cmd-trigger { width: 300px; flex-basis: 300px; }
            .wt-perf-side { width: 224px; }
            .wt-perf-overview { grid-template-columns: minmax(0, 1fr) 264px; }
        }
        @container app (max-width: 1079px) {
            .wt-proto-pill { display: none; }
            .wt-cmd-trigger { width: 240px; flex-basis: 240px; }
            .wt-perf-side { width: 200px; }
            .wt-perf-overview { grid-template-columns: minmax(0, 1fr); }
            .wt-detail-grid { grid-template-columns: minmax(0, 1fr); }
        }
        @container app (max-width: 959px) {
            .wt-cmd-trigger { display: none; }
            .wt-tab-badge { display: none; }
            .wt-status-extra { display: none; }
            .wt-perf { flex-direction: column; gap: 8px; }
            .wt-perf-side { width: auto; max-height: 96px; }
            .wt-res-list { flex-direction: row; overflow-x: auto; overflow-y: hidden; }
            .wt-res-item { min-width: 150px; }
            .wt-spark { display: none; }
            .wt-perf-main { padding-left: 0; }
            .wt-settings { flex-direction: column; }
            .wt-settings-nav { width: auto; flex-direction: row; overflow-x: auto; overflow-y: hidden; border-right: none; border-bottom: 1px solid var(--wt-border); padding: 6px 8px; }
            .wt-settings-nav-item { flex: none; }
        }
        @container app (min-width: 1280px) {
            .wt-core-grid { grid-template-columns: repeat(8, minmax(0, 1fr)); }
        }
        @container app (max-width: 860px) {
            .wt-sheet-panel {
                top: auto; left: 0; right: 0; bottom: 0; width: auto; max-width: none; height: 72%;
                border-left: none; border-top: 1px solid var(--wt-border); box-shadow: 0 -12px 32px rgba(0, 0, 0, 0.12);
            }
        }
        @container app (max-height: 680px) {
            .wt-tabs { height: 36px; }
            .wt-page { padding: 8px; gap: 6px; }
            .wt-chart-area { height: 140px; }
            .wt-chart-card { min-height: 230px; }
            .wt-dialog { max-height: 92%; }
            .wt-palette-list { max-height: min(300px, 46vh); }
        }
        @media (prefers-reduced-motion: reduce) {
            .wt-app * { transition: none !important; animation: none !important; }
        }
        """;
}
