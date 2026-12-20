/* ==========================================================================
   WinTask 0.1.0 — 高保真交互原型逻辑
   说明：全部数据为演示用模拟数据（1 秒节拍）；正式实现见 docs/ 与 AwAUI 方案。
   ========================================================================== */
(() => {
  'use strict';

  // ------------------------------------------------------------------------
  // 0. 基础工具
  // ------------------------------------------------------------------------
  const $ = (sel, root = document) => root.querySelector(sel);
  const $$ = (sel, root = document) => Array.from(root.querySelectorAll(sel));
  const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
  const round1 = (v) => Math.round(v * 10) / 10;
  const round2 = (v) => Math.round(v * 100) / 100;
  const avg = (arr) => arr.length ? arr.reduce((a, b) => a + b, 0) / arr.length : 0;
  const pad2 = (n) => String(n).padStart(2, '0');
  const timeStr = (d) => `${pad2(d.getHours())}:${pad2(d.getMinutes())}:${pad2(d.getSeconds())}`;
  const dateTimeStr = (d) => `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())} ${timeStr(d)}`;
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const escAttr = esc;

  function icon(name, size = 16, extra = '') {
    const st = `${size !== 16 ? `width:${size}px;height:${size}px;` : ''}${extra}`;
    return `<svg class="icon"${st ? ` style="${st}"` : ''} aria-hidden="true"><use href="#i-${name}"></use></svg>`;
  }

  function hexRgb(hex) {
    const n = parseInt(hex.slice(1), 16);
    return `${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}`;
  }
  function hexToRgba(hex, a) { return `rgba(${hexRgb(hex)}, ${a})`; }

  const ICON_NAMES = ['cpu', 'memory', 'disk', 'network', 'gpu', 'battery', 'search', 'pause', 'play', 'refresh', 'settings', 'x',
    'chevron-right', 'chevron-down', 'chevron-up', 'arrow-up', 'arrow-down', 'more', 'plus', 'square', 'zap', 'shield', 'check',
    'alert', 'info', 'list', 'tree', 'apps', 'minimize', 'maximize', 'copy', 'folder', 'external', 'leaf', 'clock', 'server', 'rocket',
    'plug', 'history', 'columns', 'sun', 'moon', 'keyboard', 'sliders', 'power', 'thermometer', 'wifi', 'terminal', 'user'];

  // ------------------------------------------------------------------------
  // 1. 应用图标（抽象化的应用标识，避免使用真实商标素材）
  // ------------------------------------------------------------------------
  const APP_GLYPHS = {
    blender: { bg: 'linear-gradient(145deg,#fb923c,#ea580c)', glyph: '<circle cx="12" cy="12" r="6" fill="none" stroke="#fff" stroke-width="2"/><path d="M12 6h7" stroke="#fff" stroke-width="2" stroke-linecap="round"/>' },
    edge: { bg: 'linear-gradient(145deg,#22d3ee,#2563eb)', glyph: '<text x="12" y="16.4" text-anchor="middle" font-size="13.5" font-weight="700" fill="#fff" font-family="Segoe UI, sans-serif">e</text>' },
    vscode: { bg: 'linear-gradient(145deg,#38bdf8,#1d4ed8)', glyph: '<path d="m9 8-4 4 4 4M15 8l4 4-4 4" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>' },
    explorer: { bg: 'linear-gradient(145deg,#fbbf24,#f59e0b)', glyph: '<path d="M3.5 7.5a2 2 0 0 1 2-2h3l2 2h8a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z" fill="#fff"/>' },
    terminal: { bg: 'linear-gradient(145deg,#475569,#1e293b)', glyph: '<path d="m5 8 4 4-4 4M11 16h8" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>' },
    zcode: { bg: 'linear-gradient(145deg,#8b5cf6,#4f46e5)', glyph: '<path d="M7 6h10l-6.5 12H17" fill="none" stroke="#fff" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/><circle cx="18.5" cy="6" r="1.4" fill="#fff"/>' },
    spotify: { bg: 'linear-gradient(145deg,#1ed760,#15803d)', glyph: '<path d="M6.5 9.5c4-1.3 7.8-.9 11 1M7.3 13c3.2-1 6.2-.7 8.8.9M8.1 16.3c2.4-.7 4.6-.5 6.6.7" fill="none" stroke="#fff" stroke-width="1.9" stroke-linecap="round"/>' },
    docker: { bg: 'linear-gradient(145deg,#38bdf8,#0284c7)', glyph: '<rect x="5" y="10.5" width="3" height="3" fill="#fff"/><rect x="9" y="10.5" width="3" height="3" fill="#fff"/><rect x="13" y="10.5" width="3" height="3" fill="#fff"/><rect x="9" y="6.8" width="3" height="3" fill="#fff"/><path d="M4 16.4c4.5 1.2 10.5 1 14-1.2 1-.6 1.7-1.5 2-2.6-2.6 0-4.4.8-5.6 1.8" fill="none" stroke="#fff" stroke-width="1.8" stroke-linecap="round"/>' },
    windows: { bg: 'linear-gradient(145deg,#60a5fa,#2563eb)', glyph: '<rect x="5" y="5" width="6" height="6" rx=".8" fill="#fff"/><rect x="13" y="5" width="6" height="6" rx=".8" fill="#fff"/><rect x="5" y="13" width="6" height="6" rx=".8" fill="#fff"/><rect x="13" y="13" width="6" height="6" rx=".8" fill="#fff"/>' },
    dwm: { bg: 'linear-gradient(145deg,#0ea5e9,#0369a1)', glyph: '<rect x="4.5" y="6.5" width="10" height="8" rx="1.5" fill="none" stroke="#fff" stroke-width="1.8"/><rect x="9.5" y="9.5" width="10" height="8" rx="1.5" fill="#fff" opacity=".92"/>' },
    shield: { bg: 'linear-gradient(145deg,#3b82f6,#1e40af)', glyph: '<path d="M12 4.5 18.5 7v5c0 4.2-2.8 6.6-6.5 8-3.7-1.4-6.5-3.8-6.5-8V7L12 4.5Z" fill="none" stroke="#fff" stroke-width="1.9" stroke-linejoin="round"/><path d="m9 12 2.2 2.2L15.2 10" fill="none" stroke="#fff" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"/>' },
    onedrive: { bg: 'linear-gradient(145deg,#38bdf8,#1d4ed8)', glyph: '<path d="M8 17h8a3.5 3.5 0 0 0 .7-6.9A5 5 0 0 0 7.2 9.3 3.9 3.9 0 0 0 8 17Z" fill="#fff"/>' },
    nvidia: { bg: 'linear-gradient(145deg,#84cc16,#4d7c0f)', glyph: '<path d="M4.5 12c2.5-3.2 5-4.8 7.5-4.8s5 1.6 7.5 4.8c-2.5 3.2-5 4.8-7.5 4.8S7 15.2 4.5 12Z" fill="none" stroke="#fff" stroke-width="1.8"/><circle cx="12" cy="12" r="2.2" fill="#fff"/>' },
    search: { bg: 'linear-gradient(145deg,#2dd4bf,#0f766e)', glyph: '<circle cx="10.5" cy="10.5" r="4.5" fill="none" stroke="#fff" stroke-width="2"/><path d="m14 14 4 4" stroke="#fff" stroke-width="2" stroke-linecap="round"/>' },
    update: { bg: 'linear-gradient(145deg,#60a5fa,#1d4ed8)', glyph: '<path d="M12 5v10M8 9l4-4 4 4M6 18h12" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>' },
    audio: { bg: 'linear-gradient(145deg,#f472b6,#be185d)', glyph: '<path d="M5 10v4h3l4 3V7l-4 3H5Z" fill="#fff"/><path d="M15 9.5a4 4 0 0 1 0 5M17.5 7a7 7 0 0 1 0 10" fill="none" stroke="#fff" stroke-width="1.8" stroke-linecap="round"/>' },
    keyboard: { bg: 'linear-gradient(145deg,#94a3b8,#475569)', glyph: '<rect x="4" y="7" width="16" height="10" rx="2" fill="none" stroke="#fff" stroke-width="1.8"/><path d="M8 10.5h.01M12 10.5h.01M16 10.5h.01M8.5 13.5h7" stroke="#fff" stroke-width="1.8" stroke-linecap="round"/>' },
    printer: { bg: 'linear-gradient(145deg,#94a3b8,#334155)', glyph: '<path d="M7 9V5h10v4M7 17H5a1 1 0 0 1-1-1v-6a1 1 0 0 1 1-1h14a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1h-2M7 14h10v5H7z" fill="none" stroke="#fff" stroke-width="1.8" stroke-linejoin="round"/>' },
    service: { bg: 'linear-gradient(145deg,#818cf8,#4f46e5)', glyph: '<path d="M12 4.5 18.5 8v8L12 19.5 5.5 16V8L12 4.5Z" fill="none" stroke="#fff" stroke-width="1.8" stroke-linejoin="round"/><circle cx="12" cy="12" r="2.4" fill="#fff"/>' },
    interrupt: { bg: 'linear-gradient(145deg,#64748b,#334155)', glyph: '<path d="M13 4 6.5 13H11l-1 7 6.5-9H12l1-7Z" fill="#fff"/>' },
    setup: { bg: 'linear-gradient(145deg,#fb923c,#c2410c)', glyph: '<path d="M12 4.5 18.5 8v8L12 19.5 5.5 16V8L12 4.5Z" fill="none" stroke="#fff" stroke-width="1.8" stroke-linejoin="round"/><path d="M12 8v5M12 15.5h.01" stroke="#fff" stroke-width="2" stroke-linecap="round"/>' },
    steam: { bg: 'linear-gradient(145deg,#38bdf8,#1e3a8a)', glyph: '<circle cx="12" cy="12" r="7" fill="none" stroke="#fff" stroke-width="1.8"/><circle cx="9.4" cy="9.6" r="2" fill="#fff"/><circle cx="14.6" cy="14.4" r="2" fill="#fff"/><path d="m10.8 10.7 2.4 2.3" stroke="#fff" stroke-width="1.8" stroke-linecap="round"/>' },
    figma: { bg: 'linear-gradient(145deg,#a855f7,#7c3aed)', glyph: '<circle cx="9.6" cy="6.6" r="2.5" fill="#fff"/><circle cx="14.4" cy="6.6" r="2.5" fill="#fff"/><circle cx="9.6" cy="12" r="2.5" fill="#fff"/><circle cx="14.4" cy="12" r="2.5" fill="#fff"/><circle cx="9.6" cy="17.4" r="2.5" fill="#fff"/>' },
    generic: { bg: 'linear-gradient(145deg,#64748b,#334155)', glyph: '<rect x="5" y="5.5" width="14" height="13" rx="2" fill="none" stroke="#fff" stroke-width="1.8"/><path d="M5 10h14" stroke="#fff" stroke-width="1.8"/>' },
    network: { bg: 'linear-gradient(145deg,#2dd4bf,#0f766e)', glyph: '<path d="M5 12.5a10 10 0 0 1 14 0M8.2 15.6a5.5 5.5 0 0 1 7.6 0M12 19h.01" fill="none" stroke="#fff" stroke-width="2" stroke-linecap="round"/>' },
    clock: { bg: 'linear-gradient(145deg,#fbbf24,#b45309)', glyph: '<circle cx="12" cy="12" r="7" fill="none" stroke="#fff" stroke-width="1.9"/><path d="M12 8.5V12l2.4 1.5" fill="none" stroke="#fff" stroke-width="1.9" stroke-linecap="round"/>' },
  };

  function appIcon(kind, size = 20) {
    const def = APP_GLYPHS[kind] || APP_GLYPHS.generic;
    const g = Math.round(size * 0.66);
    return `<span class="app-icon" style="width:${size}px;height:${size}px;background:${def.bg}" aria-hidden="true"><svg viewBox="0 0 24 24" style="width:${g}px;height:${g}px">${def.glyph}</svg></span>`;
  }

  // ------------------------------------------------------------------------
  // 2. 模拟数据（结构与真实快照字段对齐；所有数值均为演示数据）
  // ------------------------------------------------------------------------
  const GROUPS = [
    {
      id: 'g-blender', name: 'Blender', icon: 'blender', extraCount: 1,
      desc: '3D 创作与 Cycles 渲染', path: 'C:\\Program Files\\Blender Foundation\\Blender 4.2\\blender.exe',
      cmd: '"blender.exe" "C:\\Users\\Demo\\Projects\\scene.blend"', pid: 28740, publisher: 'Blender Foundation',
      parent: 'explorer.exe', threads: 56, handles: 3494, priority: '正常', start: '2026-12-20 16:42:10',
      overhead: { cpu: 0.2, mem: 68.4, disk: 0, net: 0, gpu: 0 },
      children: [
        { id: 'c-blender-main', name: 'Blender', icon: 'blender', pid: 28740, cpu: 1.4, mem: 286.4, disk: 0.1, net: 0, gpu: 6.2, desc: '主窗口与交互视图', cmd: '"blender.exe" "C:\\Users\\Demo\\Projects\\scene.blend"', path: 'C:\\Program Files\\Blender Foundation\\Blender 4.2\\blender.exe', publisher: 'Blender Foundation', parent: 'explorer.exe', threads: 24, handles: 1284, priority: '正常', start: '2026-12-20 16:42:10', gpuEngine: '3D' },
        { id: 'c-blender-render', name: 'blender.exe (Cycles 渲染)', icon: 'blender', pid: 31024, cpu: 12.8, mem: 896.2, disk: 12.3, net: 0, gpu: 58.2, desc: 'Cycles 渲染工作线程', cmd: 'blender.exe -b scene.blend -E CYCLES -f 120', path: 'C:\\Program Files\\Blender Foundation\\Blender 4.2\\blender.exe', publisher: 'Blender Foundation', parent: 'blender.exe (28740)', threads: 32, handles: 2210, priority: '低于正常', start: '2026-12-20 16:42:14', gpuEngine: 'Compute' },
      ],
    },
    {
      id: 'g-edge', name: 'Microsoft Edge', icon: 'edge', extraCount: 3,
      desc: '网页浏览器', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
      cmd: '"msedge.exe" --profile-directory=Default', pid: 14208, publisher: 'Microsoft Corporation', parent: 'explorer.exe',
      start: '2026-12-20 09:14:22',
      overhead: { cpu: 0.3, mem: 168.2, disk: 0, net: 0.1, gpu: 0 },
      children: [
        { id: 'c-edge-browser', name: 'Microsoft Edge', icon: 'edge', pid: 14208, cpu: 3.0, mem: 612.4, disk: 0.1, net: 1.1, gpu: 1.2, desc: '浏览器主进程', cmd: '"msedge.exe" --profile-directory=Default', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', publisher: 'Microsoft Corporation', parent: 'explorer.exe', threads: 48, handles: 1640, gpuEngine: '3D' },
        { id: 'c-edge-gpu', name: 'Microsoft Edge (GPU 进程)', icon: 'edge', pid: 11872, cpu: 0.7, mem: 168.8, disk: 0, net: 0, gpu: 2.2, desc: 'GPU 合成与光栅化', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', publisher: 'Microsoft Corporation', parent: 'msedge.exe (14208)', threads: 22, handles: 820, gpuEngine: '3D' },
        { id: 'c-edge-renderer', name: 'Microsoft Edge (渲染器)', icon: 'edge', pid: 15620, cpu: 0.4, mem: 214.6, disk: 0.2, net: 0, gpu: 0.2, status: '效率模式', desc: '页面渲染与 JavaScript', cmd: '"msedge.exe" --type=renderer --renderer-process-limit=1', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', publisher: 'Microsoft Corporation', parent: 'msedge.exe (14208)', threads: 31, handles: 1320, gpuEngine: '3D' },
        { id: 'c-edge-net', name: 'Microsoft Edge (网络服务)', icon: 'edge', pid: 13244, cpu: 0.1, mem: 42.2, disk: 0, net: 0.1, gpu: 0, desc: '网络请求代理', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', publisher: 'Microsoft Corporation', parent: 'msedge.exe (14208)', threads: 12, handles: 410, gpuEngine: '3D' },
        { id: 'c-edge-util', name: 'Microsoft Edge (实用工具)', icon: 'edge', pid: 9048, cpu: 0.1, mem: 77.4, disk: 0, net: 0, gpu: 0, status: '效率模式', desc: '音频与后台服务', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe', publisher: 'Microsoft Corporation', parent: 'msedge.exe (14208)', threads: 14, handles: 480, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-zcode', name: 'ZCode', icon: 'zcode', extraCount: 0,
      desc: 'AI 协作与代码编辑器', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe',
      pid: 16384, publisher: 'ZCode', start: '2026-12-20 10:02:18',
      overhead: { cpu: 0.3, mem: 96.4, disk: 0.4, net: 0, gpu: 0 },
      children: [
        { id: 'c-zcode-main', name: 'ZCode', icon: 'zcode', pid: 16384, cpu: 3.2, mem: 386.4, disk: 1.2, net: 0.6, gpu: 0.8, desc: '主窗口与编辑器界面', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe', publisher: 'ZCode', parent: 'explorer.exe', threads: 64, handles: 2840, gpuEngine: '3D' },
        { id: 'c-zcode-renderer', name: 'ZCode (窗口渲染器)', icon: 'zcode', pid: 17320, cpu: 2.4, mem: 312.2, disk: 0, net: 0.2, gpu: 0.6, desc: '渲染进程', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe', publisher: 'ZCode', parent: 'ZCode.exe (16384)', threads: 38, handles: 1620, gpuEngine: '3D' },
        { id: 'c-zcode-ext', name: 'ZCode (扩展宿主)', icon: 'zcode', pid: 18444, cpu: 1.4, mem: 214.6, disk: 0.2, net: 0, gpu: 0, desc: '扩展宿主进程', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe', publisher: 'ZCode', parent: 'ZCode.exe (16384)', threads: 26, handles: 980, gpuEngine: '3D' },
        { id: 'c-zcode-node', name: 'node.exe (语言服务器)', icon: 'zcode', pid: 19208, cpu: 1.2, mem: 128.2, disk: 2.6, net: 0, gpu: 0, desc: 'TypeScript 语言服务器', cmd: 'node.exe tsserver.js --useInferredProjectPerProjectRoot', path: 'C:\\Program Files\\nodejs\\node.exe', publisher: 'OpenJS Foundation', parent: 'ZCode.exe (16384)', threads: 18, handles: 640, gpuEngine: '3D' },
        { id: 'c-zcode-pwsh', name: 'pwsh.exe (集成终端)', icon: 'terminal', pid: 20112, cpu: 0.4, mem: 68.4, disk: 0, net: 0, gpu: 0, desc: '集成终端中的 PowerShell', cmd: 'pwsh.exe -NoLogo', path: 'C:\\Program Files\\PowerShell\\7\\pwsh.exe', publisher: 'Microsoft Corporation', parent: 'ZCode.exe (16384)', threads: 14, handles: 420, gpuEngine: '3D' },
        { id: 'c-zcode-rg', name: 'rg.exe (工作区搜索)', icon: 'terminal', pid: 20988, cpu: 0.2, mem: 42.2, disk: 0, net: 0, gpu: 0, desc: '文本搜索索引', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\resources\\rg.exe', publisher: '—', parent: 'ZCode.exe (16384)', threads: 6, handles: 110, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-vscode', name: 'Visual Studio Code', icon: 'vscode', extraCount: 1,
      desc: '代码编辑器（另一工作区）', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe',
      pid: 8312, publisher: 'Microsoft Corporation', start: '2026-12-20 08:58:40',
      overhead: { cpu: 0.1, mem: 96.4, disk: 0, net: 0, gpu: 0 },
      children: [
        { id: 'c-vscode-main', name: 'Code', icon: 'vscode', pid: 8312, cpu: 1.6, mem: 246.2, disk: 0.2, net: 0.05, gpu: 0.6, desc: '主进程', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe', publisher: 'Microsoft Corporation', parent: 'explorer.exe', threads: 42, handles: 1560, gpuEngine: '3D' },
        { id: 'c-vscode-ext', name: 'Code (扩展宿主)', icon: 'vscode', pid: 9120, cpu: 0.4, mem: 182.4, disk: 0, net: 0, gpu: 0, desc: '扩展宿主进程', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe', publisher: 'Microsoft Corporation', parent: 'Code.exe (8312)', threads: 24, handles: 820, gpuEngine: '3D' },
        { id: 'c-vscode-ts', name: 'Code (TypeScript 服务器)', icon: 'vscode', pid: 9640, cpu: 0.3, mem: 164.4, disk: 0, net: 0, gpu: 0, desc: '语言服务', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe', publisher: 'Microsoft Corporation', parent: 'Code.exe (8312)', threads: 16, handles: 610, gpuEngine: '3D' },
        { id: 'c-vscode-win', name: 'Code (窗口渲染器)', icon: 'vscode', pid: 10244, cpu: 0.2, mem: 142.2, disk: 0, net: 0, gpu: 0, desc: '窗口渲染', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe', publisher: 'Microsoft Corporation', parent: 'Code.exe (8312)', threads: 18, handles: 540, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-docker', name: 'Docker Desktop', icon: 'docker', extraCount: 4,
      desc: '容器运行时与桌面管理', path: 'C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe',
      pid: 7420, publisher: 'Docker Inc.', start: '2026-12-20 08:55:12',
      overhead: { cpu: 0.2, mem: 98.4, disk: 1.4, net: 0, gpu: 0 },
      children: [
        { id: 'c-docker-ui', name: 'Docker Desktop', icon: 'docker', pid: 7420, cpu: 0.6, mem: 248.4, disk: 0.2, net: 0, gpu: 0.2, desc: '桌面界面与托盘', path: 'C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe', publisher: 'Docker Inc.', parent: 'explorer.exe', threads: 38, handles: 1440, gpuEngine: '3D' },
        { id: 'c-docker-backend', name: 'com.docker.backend', icon: 'docker', pid: 8144, cpu: 1.2, mem: 286.2, disk: 1.2, net: 0, gpu: 0, desc: 'Docker 后端服务', path: 'C:\\Program Files\\Docker\\Docker\\resources\\com.docker.backend.exe', publisher: 'Docker Inc.', parent: 'Docker Desktop.exe (7420)', threads: 46, handles: 1880, gpuEngine: '3D' },
        { id: 'c-docker-vpnkit', name: 'vpnkit.exe', icon: 'docker', pid: 7920, cpu: 0.2, mem: 84.4, disk: 0, net: 0.2, gpu: 0, desc: '容器网络转发', path: 'C:\\Program Files\\Docker\\Docker\\resources\\vpnkit.exe', publisher: 'Docker Inc.', parent: 'com.docker.backend.exe', threads: 12, handles: 360, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-steam', name: 'Steam', icon: 'steam', extraCount: 1,
      desc: '游戏平台客户端', path: 'C:\\Program Files (x86)\\Steam\\steam.exe', cmd: '"steam.exe" -silent',
      pid: 5184, publisher: 'Valve Corporation', start: '2026-12-20 09:30:12',
      overhead: { cpu: 0.1, mem: 36.4, disk: 0, net: 0, gpu: 0 },
      children: [
        { id: 'c-steam-main', name: 'Steam', icon: 'steam', pid: 5184, cpu: 0.6, mem: 186.4, disk: 0.2, net: 0.1, gpu: 0.2, desc: '主进程与客户端', path: 'C:\\Program Files (x86)\\Steam\\steam.exe', publisher: 'Valve Corporation', parent: 'explorer.exe', threads: 44, handles: 1620, gpuEngine: '3D' },
        { id: 'c-steam-renderer', name: 'steamwebhelper (渲染器)', icon: 'steam', pid: 6044, cpu: 0.5, mem: 142.2, disk: 0, net: 0, gpu: 0.3, status: '效率模式', desc: '商店与库页面渲染', path: 'C:\\Program Files (x86)\\Steam\\bin\\cef\\cef.win7x64\\steamwebhelper.exe', publisher: 'Valve Corporation', parent: 'steam.exe (5184)', threads: 28, handles: 980, gpuEngine: '3D' },
        { id: 'c-steam-gpu', name: 'steamwebhelper (GPU 进程)', icon: 'steam', pid: 6428, cpu: 0.2, mem: 84.4, disk: 0, net: 0, gpu: 0.4, desc: '页面合成', path: 'C:\\Program Files (x86)\\Steam\\bin\\cef\\cef.win7x64\\steamwebhelper.exe', publisher: 'Valve Corporation', parent: 'steam.exe (5184)', threads: 16, handles: 420, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-figma', name: 'Figma', icon: 'figma', extraCount: 1,
      desc: '界面设计工具', path: 'C:\\Users\\Demo\\AppData\\Local\\Figma\\Figma.exe',
      pid: 12980, publisher: 'Figma, Inc.', start: '2026-12-20 13:05:44',
      overhead: { cpu: 0, mem: 42.4, disk: 0, net: 0, gpu: 0 },
      children: [
        { id: 'c-figma-main', name: 'Figma', icon: 'figma', pid: 12980, cpu: 0.4, mem: 212.4, disk: 0, net: 0.1, gpu: 0.4, desc: '设计文件窗口', path: 'C:\\Users\\Demo\\AppData\\Local\\Figma\\Figma.exe', publisher: 'Figma, Inc.', parent: 'explorer.exe', threads: 34, handles: 1180, gpuEngine: '3D' },
        { id: 'c-figma-helper', name: 'Figma (辅助进程)', icon: 'figma', pid: 13512, cpu: 0.1, mem: 78.2, disk: 0, net: 0, gpu: 0, desc: '字体与文件缓存', path: 'C:\\Users\\Demo\\AppData\\Local\\Figma\\Figma.exe', publisher: 'Figma, Inc.', parent: 'Figma.exe (12980)', threads: 14, handles: 460, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-explorer', name: 'Windows 资源管理器', icon: 'explorer', extraCount: 1,
      desc: 'Windows 桌面与文件管理器', path: 'C:\\Windows\\explorer.exe', cmd: 'C:\\Windows\\explorer.exe', pid: 4820,
      publisher: 'Microsoft Corporation', parent: 'userinit.exe', threads: 96, handles: 3420, priority: '正常', start: '2026-12-20 08:51:02',
      overhead: { cpu: 1.2, mem: 186.4, disk: 0, net: 0, gpu: 0.1 }, children: [],
    },
    {
      id: 'g-terminal', name: 'Windows 终端', icon: 'terminal', extraCount: 0,
      desc: '命令行终端', path: 'C:\\Program Files\\WindowsApps\\Microsoft.WindowsTerminal\\wt.exe',
      pid: 10208, publisher: 'Microsoft Corporation', start: '2026-12-20 10:15:36',
      overhead: { cpu: 0, mem: 8.2, disk: 0, net: 0, gpu: 0 },
      children: [
        { id: 'c-wt', name: 'Windows Terminal', icon: 'terminal', pid: 10208, cpu: 0.2, mem: 42.2, disk: 0, net: 0, gpu: 0, desc: '终端窗口', path: 'C:\\Program Files\\WindowsApps\\Microsoft.WindowsTerminal\\wt.exe', publisher: 'Microsoft Corporation', parent: 'explorer.exe', threads: 22, handles: 680, gpuEngine: '3D' },
        { id: 'c-pwsh', name: 'pwsh.exe', icon: 'terminal', pid: 11960, cpu: 0.4, mem: 58.4, disk: 0.1, net: 0, gpu: 0, desc: 'PowerShell 7', cmd: 'pwsh.exe -NoLogo', path: 'C:\\Program Files\\PowerShell\\7\\pwsh.exe', publisher: 'Microsoft Corporation', parent: 'WindowsTerminal.exe (10208)', threads: 14, handles: 440, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-spotify', name: 'Spotify', icon: 'spotify', extraCount: 2,
      desc: '音乐流媒体', path: 'C:\\Users\\Demo\\AppData\\Roaming\\Spotify\\Spotify.exe',
      pid: 6528, publisher: 'Spotify AB', start: '2026-12-20 11:20:04',
      overhead: { cpu: 0.1, mem: 48.4, disk: 0, net: 0, gpu: 0 },
      children: [
        { id: 'c-spotify-main', name: 'Spotify', icon: 'spotify', pid: 6528, cpu: 0.8, mem: 312.4, disk: 0, net: 0.3, gpu: 0.2, status: '效率模式', desc: '主进程与播放', path: 'C:\\Users\\Demo\\AppData\\Roaming\\Spotify\\Spotify.exe', publisher: 'Spotify AB', parent: 'explorer.exe', threads: 58, handles: 1920, gpuEngine: '3D' },
        { id: 'c-spotify-helper', name: 'Spotify (辅助进程)', icon: 'spotify', pid: 7012, cpu: 0.1, mem: 62.2, disk: 0, net: 0, gpu: 0, status: '效率模式', desc: '后台辅助', path: 'C:\\Users\\Demo\\AppData\\Roaming\\Spotify\\Spotify.exe', publisher: 'Spotify AB', parent: 'Spotify.exe (6528)', threads: 12, handles: 360, gpuEngine: '3D' },
      ],
    },
    {
      id: 'g-setup', name: 'setup.exe', icon: 'setup', extraCount: 1,
      desc: '旧版安装程序（无响应）', path: 'C:\\Users\\Demo\\Downloads\\setup.exe', cmd: '"setup.exe" /S', pid: 11248,
      publisher: '—', parent: 'explorer.exe', threads: 4, handles: 86, priority: '正常', start: '2026-12-20 17:58:41',
      status: '无响应', overhead: { cpu: 0, mem: 22.4, disk: 0, net: 0, gpu: 0 }, children: [],
    },
    {
      id: 'g-windows', name: 'Windows 进程', icon: 'windows', extraCount: 59,
      desc: 'Windows 系统核心进程', path: 'C:\\Windows\\System32', pid: 4, publisher: 'Microsoft Corporation',
      overhead: { cpu: 0.4, mem: 198.4, disk: 0.2, net: 0, gpu: 0.1 },
      children: [
        { id: 'c-dwm', name: '桌面窗口管理器', icon: 'dwm', pid: 1264, cpu: 1.1, mem: 148.6, disk: 0, net: 0, gpu: 3.2, critical: true, desc: '桌面窗口管理器 — 管理窗口显示与合成', cmd: 'dwm.exe', path: 'C:\\Windows\\System32\\dwm.exe', publisher: 'Microsoft Corporation', parent: 'wininit.exe', threads: 28, handles: 1102, priority: '正常', start: '2026-12-20 08:50:58', gpuEngine: '3D' },
        { id: 'c-system', name: '系统', icon: 'windows', pid: 4, cpu: 0.3, mem: 24.2, disk: null, net: null, gpu: null, critical: true, desc: 'NT Kernel & System', cmd: '—', path: 'C:\\Windows\\System32\\ntoskrnl.exe', publisher: 'Microsoft Corporation', parent: '—', threads: 198, handles: 2860, priority: '高', start: '2026-12-20 08:50:41' },
        { id: 'c-interrupt', name: '系统中断', icon: 'interrupt', pid: null, cpu: 0.4, mem: null, disk: null, net: null, gpu: null, critical: true, desc: '硬件中断处理', cmd: '—', path: '—', publisher: '—', parent: '—', threads: null, handles: null, priority: '—', start: '—' },
        { id: 'c-defender', name: 'Antimalware Service Executable', icon: 'shield', pid: 3248, cpu: 10.4, mem: 312.4, disk: 5.8, net: 0, gpu: 0, desc: 'Microsoft Defender 防病毒服务', cmd: '"MsMpEng.exe"', path: 'C:\\ProgramData\\Microsoft\\Windows Defender\\Platform\\4.18.24110.7-0\\MsMpEng.exe', publisher: 'Microsoft Corporation', parent: 'services.exe', threads: 76, handles: 2860, priority: '正常', start: '2026-12-20 08:51:04' },
        { id: 'c-wsc', name: '安全中心服务', icon: 'shield', pid: 2488, cpu: 0.2, mem: 18.4, disk: 0, net: 0, gpu: 0, desc: 'Windows 安全中心', cmd: 'svchost.exe -k LocalServiceNetworkRestricted -p', path: 'C:\\Windows\\System32\\svchost.exe', publisher: 'Microsoft Corporation', parent: 'services.exe', threads: 12, handles: 320, priority: '正常', start: '2026-12-20 08:51:00' },
      ],
    },
    {
      id: 'g-background', name: '后台进程', icon: 'generic', extraCount: 122,
      desc: '后台服务与托盘程序', path: '—', publisher: '—', pid: null,
      overhead: { cpu: 0.6, mem: 418.4, disk: 0.2, net: 0.1, gpu: 0.1 },
      children: [
        { id: 'c-onedrive', name: 'OneDrive', icon: 'onedrive', pid: 6812, cpu: 0.2, mem: 112.4, disk: 0, net: 0.1, gpu: 0, status: '效率模式', desc: 'Microsoft OneDrive 同步', path: 'C:\\Users\\Demo\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe', publisher: 'Microsoft Corporation', parent: 'explorer.exe', threads: 32, handles: 1280, gpuEngine: '3D' },
        { id: 'c-nvcontainer', name: 'NVIDIA Container', icon: 'nvidia', pid: 4120, cpu: 0.2, mem: 64.2, disk: 0, net: 0, gpu: 0.1, desc: 'NVIDIA 驱动容器服务', path: 'C:\\Windows\\System32\\nvcontainer.exe', publisher: 'NVIDIA Corporation', parent: 'services.exe', threads: 16, handles: 620, gpuEngine: '3D' },
        { id: 'c-search', name: 'Windows 搜索', icon: 'search', pid: 2864, cpu: 0.6, mem: 92.4, disk: 1.2, net: 0, gpu: 0, status: '效率模式', desc: '搜索索引器 (SearchIndexer)', path: 'C:\\Windows\\System32\\SearchIndexer.exe', publisher: 'Microsoft Corporation', parent: 'services.exe', threads: 26, handles: 920, gpuEngine: '3D' },
        { id: 'c-update', name: 'Windows 更新', icon: 'update', pid: 7316, cpu: 1.4, mem: 148.6, disk: 2.4, net: 0.2, gpu: 0, desc: 'Windows 更新工作进程 (TiWorker)', path: 'C:\\Windows\\WinSxS\\TiWorker.exe', publisher: 'Microsoft Corporation', parent: 'services.exe', threads: 22, handles: 880, gpuEngine: '3D' },
        { id: 'c-audio', name: 'Realtek 音频服务', icon: 'audio', pid: 6032, cpu: 0, mem: 28.4, disk: 0, net: 0, gpu: 0, desc: 'Realtek 高清晰音频', path: 'C:\\Windows\\System32\\RAVBg64.exe', publisher: 'Realtek Semiconductor', parent: 'services.exe', threads: 8, handles: 280, gpuEngine: '3D' },
        { id: 'c-ctfmon', name: 'ctfmon.exe (输入法)', icon: 'keyboard', pid: 5724, cpu: 0.1, mem: 18.2, disk: 0, net: 0, gpu: 0, desc: '输入法与文本服务', path: 'C:\\Windows\\System32\\ctfmon.exe', publisher: 'Microsoft Corporation', parent: 'explorer.exe', threads: 11, handles: 360, gpuEngine: '3D' },
        { id: 'c-spooler', name: 'Print Spooler', icon: 'printer', pid: 2116, cpu: 0, mem: 14.8, disk: 0, net: 0, gpu: 0, desc: '打印后台处理服务', path: 'C:\\Windows\\System32\\spoolsv.exe', publisher: 'Microsoft Corporation', parent: 'services.exe', threads: 9, handles: 260, gpuEngine: '3D' },
        { id: 'c-backup', name: '旧版备份工具', icon: 'service', pid: 9420, cpu: 0, mem: 12.6, disk: 0, net: 0, gpu: 0, status: '已挂起', desc: '已挂起的后台同步工具', path: 'C:\\Program Files (x86)\\LegacyBackup\\backup.exe', publisher: '—', parent: 'explorer.exe', threads: 3, handles: 64, priority: '低于正常', gpuEngine: '3D' },
      ],
    },
  ];

  // ---- 服务（0.2.0 规划预览数据，模拟值） ----
  const SERVICES = [
    { id: 'svc-wuauserv', key: 'wuauserv', name: 'Windows Update', icon: 'update', pid: 3120, status: '运行中', startup: '手动', group: 'Windows 更新', desc: '启用检测、下载和安装 Windows 及其他软件的更新。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\svchost.exe -k netsvcs -p', deps: 'rpcss', dependents: 'UsoSvc, WaaSMedicSvc', protected: false },
    { id: 'svc-windefend', key: 'WinDefend', name: 'Microsoft Defender Antivirus Service', icon: 'shield', pid: 3248, status: '运行中', startup: '自动', group: '安全', desc: 'Microsoft Defender 防病毒的核心服务，提供实时保护与扫描。', account: 'LocalSystem', path: 'C:\\ProgramData\\Microsoft\\Windows Defender\\Platform\\MsMpEng.exe', deps: 'rpcss, wscsvc', dependents: '—', protected: true },
    { id: 'svc-wsearch', key: 'WSearch', name: 'Windows Search', icon: 'search', pid: 2864, status: '运行中', startup: '自动（延迟启动）', group: '搜索', desc: '为文件、电子邮件与其他内容提供内容索引与属性缓存。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\SearchIndexer.exe -Embedding', deps: 'rpcss', dependents: '—', protected: false },
    { id: 'svc-spooler', key: 'Spooler', name: 'Print Spooler', icon: 'printer', pid: 2116, status: '运行中', startup: '自动', group: '打印', desc: '管理本地与网络打印队列及打印作业。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\spoolsv.exe', deps: 'rpcss', dependents: '—', protected: true },
    { id: 'svc-dhcp', key: 'Dhcp', name: 'DHCP Client', icon: 'network', pid: 1840, status: '运行中', startup: '自动', group: '网络', desc: '注册并更新 IP 地址与 DNS 记录。', account: 'LocalServiceNetworkRestricted', path: 'C:\\Windows\\System32\\svchost.exe -k LocalServiceNetworkRestricted -p', deps: 'nsi, Afd', dependents: '—', protected: true },
    { id: 'svc-dnscache', key: 'Dnscache', name: 'DNS Client', icon: 'network', pid: 1928, status: '运行中', startup: '自动', group: '网络', desc: '缓存域名解析结果并注册本机的 DNS 记录。', account: 'NetworkService', path: 'C:\\Windows\\System32\\svchost.exe -k NetworkService -p', deps: 'nsi', dependents: '—', protected: false },
    { id: 'svc-rpcss', key: 'RpcSs', name: 'Remote Procedure Call (RPC)', icon: 'service', pid: 1024, status: '运行中', startup: '自动', group: '系统核心', desc: '提供 COM 与 DCOM 服务器的基础服务。', account: 'NetworkService', path: 'C:\\Windows\\System32\\svchost.exe -k rpcss -p', deps: '—', dependents: '大量系统服务', protected: true },
    { id: 'svc-audio', key: 'Audiosrv', name: 'Windows Audio', icon: 'audio', pid: 2412, status: '运行中', startup: '自动', group: '音频', desc: '管理音频设备的音频会话与音量控制。', account: 'LocalServiceNetworkRestricted', path: 'C:\\Windows\\System32\\svchost.exe -k LocalServiceNetworkRestricted -p', deps: 'AudioEndpointBuilder, rpcss', dependents: '—', protected: true },
    { id: 'svc-cryptsvc', key: 'CryptSvc', name: 'Cryptographic Services', icon: 'shield', pid: 2044, status: '运行中', startup: '手动', group: '系统核心', desc: '提供目录数据库服务、证书管理与加密服务。', account: 'NetworkService', path: 'C:\\Windows\\System32\\svchost.exe -k NetworkService -p', deps: 'rpcss', dependents: '—', protected: false },
    { id: 'svc-bits', key: 'BITS', name: 'Background Intelligent Transfer Service', icon: 'update', pid: null, status: '已停止', startup: '手动', group: '网络', desc: '使用空闲网络带宽在后台传输文件。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\svchost.exe -k netsvcs -p', deps: 'rpcss', dependents: '—', protected: false },
    { id: 'svc-fax', key: 'Fax', name: 'Fax', icon: 'printer', pid: null, status: '已停止', startup: '手动', group: '打印', desc: '允许本机发送和接收传真。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\fxssvc.exe', deps: 'rpcss, Spooler', dependents: '—', protected: false },
    { id: 'svc-msiserver', key: 'msiserver', name: 'Windows Installer', icon: 'setup', pid: null, status: '已停止', startup: '手动', group: '应用程序', desc: '根据 MSI 包安装、修复或移除软件。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\msiexec.exe /V', deps: 'rpcss', dependents: '—', protected: false },
    { id: 'svc-mpssvc', key: 'MpsSvc', name: 'Windows Defender Firewall', icon: 'shield', pid: 2288, status: '运行中', startup: '自动', group: '安全', desc: '提供基于主机的数据包筛选与防火墙策略。', account: 'LocalServiceNoNetworkFirewall', path: 'C:\\Windows\\System32\\svchost.exe -k LocalServiceNoNetworkFirewall -p', deps: 'mpsdrv, bfe', dependents: '—', protected: true },
    { id: 'svc-schedule', key: 'Schedule', name: 'Task Scheduler', icon: 'clock', pid: 1560, status: '运行中', startup: '自动', group: '系统核心', desc: '按计划自动运行任务并响应系统事件。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\svchost.exe -k netsvcs -p', deps: 'rpcss', dependents: '—', protected: true },
    { id: 'svc-sysmain', key: 'SysMain', name: 'SysMain', icon: 'service', pid: 2680, status: '已暂停', startup: '自动', group: '性能', desc: '维护并改进系统性能（Superfetch）。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\svchost.exe -k LocalSystemNetworkRestricted -p', deps: 'rpcss', dependents: '—', protected: false },
    { id: 'svc-wersvc', key: 'WerSvc', name: 'Windows Error Reporting Service', icon: 'alert', pid: null, status: '已停止', startup: '手动', group: '诊断', desc: '收集并报告应用程序崩溃与诊断信息。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\svchost.exe -k WerSvcGroup', deps: 'rpcss', dependents: '—', protected: false },
    { id: 'svc-term', key: 'TermService', name: 'Remote Desktop Services', icon: 'generic', pid: null, status: '已停止', startup: '手动', group: '远程', desc: '允许用户远程连接到这台计算机。', account: 'NetworkService', path: 'C:\\Windows\\System32\\svchost.exe -k NetworkService -p', deps: 'rpcss, umbus', dependents: '—', protected: false },
    { id: 'svc-netman', key: 'NetMan', name: 'Network Connections', icon: 'network', pid: 2216, status: '运行中', startup: '手动', group: '网络', desc: '管理网络和拨号连接对象。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\svchost.exe -k LocalSystemNetworkRestricted -p', deps: 'rpcss, nsi', dependents: '—', protected: false },
    { id: 'svc-winmgmt', key: 'Winmgmt', name: 'Windows Management Instrumentation', icon: 'service', pid: 2320, status: '运行中', startup: '自动', group: '系统核心', desc: '提供 WMI 管理与监视接口。', account: 'LocalSystem', path: 'C:\\Windows\\System32\\svchost.exe -k netsvcs -p', deps: 'rpcss', dependents: '—', protected: true },
    { id: 'svc-eventsystem', key: 'EventSystem', name: 'COM+ Event System', icon: 'service', pid: 1964, status: '运行中', startup: '自动', group: '系统核心', desc: '支持系统事件通知服务。', account: 'LocalService', path: 'C:\\Windows\\System32\\svchost.exe -k LocalService -p', deps: 'rpcss', dependents: '—', protected: false },
    { id: 'svc-timebroker', key: 'TimeBrokerSvc', name: 'Time Broker', icon: 'clock', pid: 2740, status: '运行中', startup: '手动', group: '系统核心', desc: '协调后台任务与 WinRT 应用的执行时间。', account: 'LocalService', path: 'C:\\Windows\\System32\\svchost.exe -k LocalService -p', deps: 'rpcss', dependents: '—', protected: false },
  ];

  // ---- 启动项（0.2.0 规划预览数据） ----
  const STARTUP = [
    { id: 'st-edge', name: 'Microsoft Edge', icon: 'edge', publisher: 'Microsoft Corporation', status: '已启用', impact: '中', level: 2, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe" --no-startup-window', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe' },
    { id: 'st-docker', name: 'Docker Desktop', icon: 'docker', publisher: 'Docker Inc.', status: '已启用', impact: '高', level: 3, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe" -Autorun', path: 'C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe' },
    { id: 'st-steam', name: 'Steam', icon: 'steam', publisher: 'Valve Corporation', status: '已启用', impact: '高', level: 3, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files (x86)\\Steam\\steam.exe" -silent', path: 'C:\\Program Files (x86)\\Steam\\steam.exe' },
    { id: 'st-onedrive', name: 'OneDrive', icon: 'onedrive', publisher: 'Microsoft Corporation', status: '已启用', impact: '中', level: 2, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Users\\Demo\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe" /background', path: 'C:\\Users\\Demo\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe' },
    { id: 'st-zcode', name: 'ZCode', icon: 'zcode', publisher: 'ZCode', status: '已启用', impact: '中', level: 2, type: '启动文件夹', location: '%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Startup\\ZCode.lnk', cmd: '"C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe" --autostart', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe' },
    { id: 'st-figma', name: 'Figma', icon: 'figma', publisher: 'Figma, Inc.', status: '已启用', impact: '低', level: 1, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Users\\Demo\\AppData\\Local\\Figma\\Figma.exe" --background', path: 'C:\\Users\\Demo\\AppData\\Local\\Figma\\Figma.exe' },
    { id: 'st-spotify', name: 'Spotify', icon: 'spotify', publisher: 'Spotify AB', status: '已启用', impact: '低', level: 1, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Users\\Demo\\AppData\\Roaming\\Spotify\\Spotify.exe" --minimized', path: 'C:\\Users\\Demo\\AppData\\Roaming\\Spotify\\Spotify.exe' },
    { id: 'st-nvidia', name: 'NVIDIA App', icon: 'nvidia', publisher: 'NVIDIA Corporation', status: '已启用', impact: '低', level: 1, type: '注册表', location: 'HKLM\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\NVIDIA Corporation\\NVIDIA App\\CEF\\NVIDIA Overlay.exe" --autostart', path: 'C:\\Program Files\\NVIDIA Corporation\\NVIDIA App\\CEF\\NVIDIA Overlay.exe' },
    { id: 'st-realtek', name: 'Realtek Audio Console', icon: 'audio', publisher: 'Realtek Semiconductor', status: '已禁用', impact: '低', level: 1, type: '注册表', location: 'HKLM\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\Realtek\\Audio\\RtkAudUService64.exe" -background', path: 'C:\\Program Files\\Realtek\\Audio\\RtkAudUService64.exe' },
    { id: 'st-backup', name: '旧版备份工具', icon: 'service', publisher: 'Legacy Software', status: '已禁用', impact: '高', level: 3, type: '启动文件夹', location: '%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Startup\\Backup.lnk', cmd: '"C:\\Program Files (x86)\\LegacyBackup\\backup.exe" --tray', path: 'C:\\Program Files (x86)\\LegacyBackup\\backup.exe' },
    { id: 'st-sec', name: 'Windows 安全中心通知', icon: 'shield', publisher: 'Microsoft Corporation', status: '已启用', impact: '无', level: 0, type: '计划任务', location: '\\Microsoft\\Windows\\Security Center\\Notification', cmd: 'SecurityCenterNotification', path: 'C:\\Windows\\System32\\SecurityHealthSystray.exe' },
    { id: 'st-notion', name: 'Notion', icon: 'generic', publisher: 'Notion Labs, Inc.', status: '已启用', impact: '中', level: 2, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Users\\Demo\\AppData\\Local\\Programs\\Notion\\Notion.exe" --startup', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\Notion\\Notion.exe' },
    { id: 'st-slack', name: 'Slack', icon: 'generic', publisher: 'Slack Technologies', status: '已禁用', impact: '中', level: 2, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Users\\Demo\\AppData\\Local\\slack\\slack.exe" --startup', path: 'C:\\Users\\Demo\\AppData\\Local\\slack\\slack.exe' },
    { id: 'st-everything', name: 'Everything', icon: 'search', publisher: 'voidtools', status: '已启用', impact: '低', level: 1, type: '注册表', location: 'HKLM\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\Everything\\Everything.exe" -startup', path: 'C:\\Program Files\\Everything\\Everything.exe' },
    { id: 'st-teams', name: 'Microsoft Teams', icon: 'generic', publisher: 'Microsoft Corporation', status: '已启用', impact: '中', level: 2, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Users\\Demo\\AppData\\Local\\Microsoft\\Teams\\current\\Teams.exe" --system-initiated', path: 'C:\\Users\\Demo\\AppData\\Local\\Microsoft\\Teams\\current\\Teams.exe' },
    { id: 'st-icloud', name: 'iCloud', icon: 'generic', publisher: 'Apple Inc.', status: '已禁用', impact: '低', level: 1, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\Common Files\\Apple\\Internet Services\\iCloudServices.exe"', path: 'C:\\Program Files\\Common Files\\Apple\\Internet Services\\iCloudServices.exe' },
    { id: 'st-adobe', name: 'Adobe Creative Cloud', icon: 'generic', publisher: 'Adobe Inc.', status: '已启用', impact: '高', level: 3, type: '注册表', location: 'HKLM\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\Adobe\\Adobe Creative Cloud\\ACC\\Creative Cloud.exe" --showwindow=false', path: 'C:\\Program Files\\Adobe\\Adobe Creative Cloud\\ACC\\Creative Cloud.exe' },
    { id: 'st-wt', name: 'Windows Terminal', icon: 'terminal', publisher: 'Microsoft Corporation', status: '已禁用', impact: '低', level: 1, type: '启动文件夹', location: '%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Startup\\Windows Terminal.lnk', cmd: '"C:\\Program Files\\WindowsApps\\Microsoft.WindowsTerminal\\wt.exe"', path: 'C:\\Program Files\\WindowsApps\\Microsoft.WindowsTerminal\\wt.exe' },
    { id: 'st-qbit', name: 'qBittorrent', icon: 'generic', publisher: 'qBittorrent Project', status: '已禁用', impact: '低', level: 1, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\qBittorrent\\qbittorrent.exe" --minimized', path: 'C:\\Program Files\\qBittorrent\\qbittorrent.exe' },
    { id: 'st-xbox', name: 'Xbox Game Bar', icon: 'generic', publisher: 'Microsoft Corporation', status: '已启用', impact: '低', level: 1, type: '注册表', location: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', cmd: '"C:\\Program Files\\WindowsApps\\Microsoft.XboxGamingOverlay\\GameBar.exe"', path: 'C:\\Program Files\\WindowsApps\\Microsoft.XboxGamingOverlay\\GameBar.exe' },
  ];

  // ---- 网络连接（0.2.0 规划预览数据） ----
  const CONNECTIONS = [
    { id: 'cn-edge-1', pid: 14208, process: 'Microsoft Edge', icon: 'edge', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52344', remote: '142.250.72.14:443', state: '已建立', recv: '1.2 MB', sent: '184 KB', age: '12 分 42 秒', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe' },
    { id: 'cn-edge-2', pid: 14208, process: 'Microsoft Edge', icon: 'edge', proto: 'TCP', ver: 'IPv6', local: '[2408:8207:1c2::42]:52346', remote: '[2606:4700:4700::1111]:443', state: '已建立', recv: '412 KB', sent: '64 KB', age: '8 分 15 秒', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe' },
    { id: 'cn-edge-3', pid: 14208, process: 'Microsoft Edge', icon: 'edge', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52350', remote: '20.190.151.7:443', state: '已建立', recv: '184 KB', sent: '42 KB', age: '3 分 10 秒', path: 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe' },
    { id: 'cn-zcode-1', pid: 16384, process: 'ZCode', icon: 'zcode', proto: 'TCP', ver: 'IPv4', local: '127.0.0.1:55120', remote: '127.0.0.1:8080', state: '已建立', recv: '248 KB', sent: '96 KB', age: '28 分 04 秒', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe' },
    { id: 'cn-node-listen', pid: 19208, process: 'node.exe (语言服务器)', icon: 'zcode', proto: 'TCP', ver: 'IPv4', local: '0.0.0.0:5173', remote: '*:*', state: '监听', recv: '0 B', sent: '0 B', age: '26 分 18 秒', path: 'C:\\Program Files\\nodejs\\node.exe' },
    { id: 'cn-zcode-2', pid: 18444, process: 'ZCode (扩展宿主)', icon: 'zcode', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52360', remote: '104.18.32.47:443', state: '已建立', recv: '88 KB', sent: '36 KB', age: '6 分 02 秒', path: 'C:\\Users\\Demo\\AppData\\Local\\Programs\\ZCode\\ZCode.exe' },
    { id: 'cn-docker-listen', pid: 8144, process: 'com.docker.backend', icon: 'docker', proto: 'TCP', ver: 'IPv4', local: '127.0.0.1:2375', remote: '*:*', state: '监听', recv: '0 B', sent: '0 B', age: '1 小时 04 分', path: 'C:\\Program Files\\Docker\\Docker\\resources\\com.docker.backend.exe' },
    { id: 'cn-docker-udp', pid: 7920, process: 'vpnkit.exe', icon: 'docker', proto: 'UDP', ver: 'IPv4', local: '0.0.0.0:5353', remote: '*:*', state: '—', recv: '0 B', sent: '0 B', age: '1 小时 04 分', path: 'C:\\Program Files\\Docker\\Docker\\resources\\vpnkit.exe' },
    { id: 'cn-docker-1', pid: 8144, process: 'com.docker.backend', icon: 'docker', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52380', remote: '34.117.188.166:443', state: '已建立', recv: '420 KB', sent: '112 KB', age: '1 分 22 秒', path: 'C:\\Program Files\\Docker\\Docker\\resources\\com.docker.backend.exe' },
    { id: 'cn-steam-1', pid: 5184, process: 'Steam', icon: 'steam', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52390', remote: '23.62.99.180:443', state: '已建立', recv: '1.8 MB', sent: '210 KB', age: '15 分 08 秒', path: 'C:\\Program Files (x86)\\Steam\\steam.exe' },
    { id: 'cn-steam-2', pid: 6044, process: 'steamwebhelper (渲染器)', icon: 'steam', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52394', remote: '23.62.99.181:443', state: '时间等待', recv: '64 KB', sent: '12 KB', age: '42 秒', path: 'C:\\Program Files (x86)\\Steam\\bin\\cef\\cef.win7x64\\steamwebhelper.exe' },
    { id: 'cn-spotify-1', pid: 6528, process: 'Spotify', icon: 'spotify', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52402', remote: '35.186.224.25:443', state: '已建立', recv: '512 KB', sent: '128 KB', age: '8 分 30 秒', path: 'C:\\Users\\Demo\\AppData\\Roaming\\Spotify\\Spotify.exe' },
    { id: 'cn-spotify-udp', pid: 6528, process: 'Spotify', icon: 'spotify', proto: 'UDP', ver: 'IPv4', local: '0.0.0.0:5353', remote: '*:*', state: '—', recv: '0 B', sent: '0 B', age: '8 分 30 秒', path: 'C:\\Users\\Demo\\AppData\\Roaming\\Spotify\\Spotify.exe' },
    { id: 'cn-onedrive-1', pid: 6812, process: 'OneDrive', icon: 'onedrive', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52410', remote: '13.107.42.12:443', state: '已建立', recv: '256 KB', sent: '64 KB', age: '4 分 12 秒', path: 'C:\\Users\\Demo\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe' },
    { id: 'cn-onedrive-2', pid: 6812, process: 'OneDrive', icon: 'onedrive', proto: 'TCP', ver: 'IPv6', local: '[fe80::a1b2:c3d4:e5f6:7a8b]:52426', remote: '[2606:4700:4700::1111]:443', state: '已建立', recv: '128 KB', sent: '32 KB', age: '1 分 05 秒', path: 'C:\\Users\\Demo\\AppData\\Local\\Microsoft\\OneDrive\\OneDrive.exe' },
    { id: 'cn-update-1', pid: 7316, process: 'Windows 更新', icon: 'update', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52418', remote: '13.107.4.50:443', state: '已建立', recv: '3.4 MB', sent: '420 KB', age: '2 分 40 秒', path: 'C:\\Windows\\WinSxS\\TiWorker.exe' },
    { id: 'cn-figma-1', pid: 12980, process: 'Figma', icon: 'figma', proto: 'TCP', ver: 'IPv4', local: '192.168.1.42:52422', remote: '104.18.33.45:443', state: '已建立', recv: '412 KB', sent: '88 KB', age: '9 分 18 秒', path: 'C:\\Users\\Demo\\AppData\\Local\\Figma\\Figma.exe' },
    { id: 'cn-pwsh-1', pid: 11960, process: 'pwsh.exe', icon: 'terminal', proto: 'TCP', ver: 'IPv4', local: '127.0.0.1:55124', remote: '127.0.0.1:5173', state: '已建立', recv: '24 KB', sent: '12 KB', age: '2 分 02 秒', path: 'C:\\Program Files\\PowerShell\\7\\pwsh.exe' },
    { id: 'cn-system-udp', pid: 4, process: '系统', icon: 'windows', proto: 'UDP', ver: 'IPv4', local: '0.0.0.0:67', remote: '*:*', state: '—', recv: '0 B', sent: '0 B', age: '2 小时 14 分', path: 'C:\\Windows\\System32\\ntoskrnl.exe' },
  ];

  const TOTAL_MEM_MB = 16384; // 16 GB 原型机
  const POWER_LEVELS = {
    '非常低': { n: 1, cls: 'p0' },
    '低': { n: 2, cls: 'p1' },
    '中': { n: 3, cls: 'p2' },
    '高': { n: 4, cls: 'p3' },
    '非常高': { n: 5, cls: 'p4' },
  };
  const PAGES = ['processes', 'performance', 'services', 'startup', 'connections', 'history'];
  const PAGE_TITLES = { processes: '进程', performance: '性能', services: '服务', startup: '启动', connections: '连接', history: '历史' };
  const CHART = { cpu: '#3b82f6', mem: '#8b5cf6', disk: '#10b981', netTx: '#f59e0b', netRx: '#3b82f6', gpu: '#06b6d4', gpu2: '#ec4899', battery: '#22c55e' };
  const CORE_WEIGHTS = [0.72, 0.7, 0.68, 0.66, 0.64, 0.62, 0.58, 0.54, 0.46, 0.38, 0.3, 0.24, 0.2, 0.16, 0.13, 0.1];
  const CORE_MEAN_W = CORE_WEIGHTS.reduce((a, b) => a + b, 0) / CORE_WEIGHTS.length;
  const PRIORITIES = ['实时', '高', '高于正常', '正常', '低于正常', '低'];
  const PROJECT_DEFAULT_USER = 'DESKTOP-DEMO01\\Demo';
  const PROC_COLS = [
    { key: 'name', label: '名称', width: null, min: 296, sortable: true, locked: true },
    { key: 'status', label: '状态', width: 88, sortable: false },
    { key: 'cpu', label: 'CPU', width: 104, sortable: true, sum: () => `${totals.cpu.toFixed(1)}%` },
    { key: 'mem', label: '内存', width: 118, sortable: true, sum: () => `${totals.memPct.toFixed(1)}%` },
    { key: 'disk', label: '磁盘', width: 110, sortable: true, sum: () => `${perfState.diskActivity.toFixed(1)}%` },
    { key: 'net', label: '网络', width: 122, sortable: true, sum: () => formatRate(totals.net) },
    { key: 'gpu', label: 'GPU', width: 94, sortable: true, sum: () => `${totals.gpu.toFixed(1)}%` },
    { key: 'power', label: '电源使用情况（估算）', width: 150, sortable: true },
  ];
  const COL_MIN = { name: 200, status: 64, cpu: 68, mem: 76, disk: 76, net: 76, gpu: 68, power: 112 };
  const COL_MAX = { name: 460, status: 180, cpu: 180, mem: 200, disk: 180, net: 200, gpu: 160, power: 230 };
  const SHEET_MIN_W = 360;
  const SHEET_MAX_W = 640;
  const SHEET_DEFAULT_W = 448;
  const SHEET_BOTTOM_MAX = 860;
  const PERF_SIDE_MIN = 188;
  const PERF_SIDE_MAX = 360;
  const PERF_SIDE_DEFAULT = 252;

  // ------------------------------------------------------------------------
  // 3. 全局状态
  // ------------------------------------------------------------------------
  const state = {
    page: null,
    view: 'apps',
    compact: false,
    paused: false,
    interval: 1000,
    sort: { key: null, dir: 'desc' },
    selected: new Set(),
    anchorId: null,
    expanded: new Set(['g-blender', 'g-edge']),
    search: '',
    detailId: null,
    sheet: null,
    dialog: null,
    openMenu: null,
    menuItems: [],
    ctxRefId: null,
    themePref: 'light',
    accent: 'blue',
    reduceMotion: false,
    showStatusbar: true,
    alwaysOnTop: false,
    lastUpdated: new Date(),
    lastFocus: null,
    refs: new Map(),
    visibleIds: [],
    classicMenu: false,
    startupWithWindows: false,
    defaultPage: 'processes',
    trayIcon: false,
    closeToTray: false,
    trayHoverCard: true,
    trayRightClick: 'panel',
    trayOpenBehavior: 'last',
    desktopWidget: false,
    taskbarWidget: false,
    alertWarn: 70,
    alertCrit: 90,
    globalHotkey: true,
    selectedCols: new Set(['name', 'status', 'cpu', 'mem', 'disk', 'net', 'gpu', 'power']),
    colOrder: PROC_COLS.map((c) => c.key),
    colWidths: {},
    sheetWidth: SHEET_DEFAULT_W,
    sheetHeight: null,
    perfSideW: null,
    dragActive: null,
    svcSel: new Set(), svcFilter: 'all', svcSearch: '',
    startSel: new Set(), startFilter: 'all', startSearch: '',
    connSel: new Set(), connFilter: 'all', connSearch: '',
    sheetKind: null,
    historyRange: '24h', historyMetric: 'cpu',
    palette: { query: '', index: 0, items: [] },
    ctxActions: new Map(), ctxSeq: 0,
    appMenuItems: [],
  };
  const perfState = { resource: 'cpu', cpuMode: 'overall', tab: 'overview', smartHex: false, diskActivity: 6.4, batteryPct: 87.0, batteryPower: 3.2, gpu1: 0.8 };
  const totals = { cpu: 0, memMB: 0, memPct: 0, gpu: 0, net: 0, diskMBps: 0, procs: 0, threads: 3124, handles: 118402 };
  let coreNow = [];
  let timer = null;
  let sparkSeq = 0;
  let chartSeq = 0;
  let resizeRaf = null;
  let headClickGuard = false;
  let dragTipEl = null;

  // ------------------------------------------------------------------------
  // 4. 数据规范化 / 计算
  // ------------------------------------------------------------------------
  function finalizeData() {
    let nextPid = 6800;
    for (const g of GROUPS) {
      g.overhead = g.overhead || { cpu: 0, mem: 0, disk: 0, net: 0, gpu: 0 };
      if (g.children.length) {
        g.status = g.status || '';
        g.user = g.user || PROJECT_DEFAULT_USER;
        g.integrity = g.integrity || '中';
        g.session = g.session ?? 1;
        g.priority = g.priority || '正常';
        g.start = g.start || g.children[0]?.start || '2026-12-20 08:51:00';
        g.path = g.path || g.children[0]?.path || '—';
        g.cmd = g.cmd || g.children[0]?.cmd || '—';
        g.publisher = g.publisher || g.children[0]?.publisher || '—';
        g.parent = g.parent || g.children[0]?.parent || '—';
        g.pid = g.pid ?? g.children[0]?.pid ?? null;
        g.desc = g.desc || `应用分组 · ${g.extraCount + g.children.length} 个进程`;
      } else {
        g.user = g.user || PROJECT_DEFAULT_USER;
        g.integrity = g.integrity || '中';
        g.session = g.session ?? 1;
        g.priority = g.priority || '正常';
        g.status = g.status || '';
        g.start = g.start || '2026-12-20 08:51:00';
        g.cmd = g.cmd || '—';
        g.parent = g.parent || '—';
        g.publisher = g.publisher || '—';
        g.pid = g.pid ?? null;
      }
      for (const ch of g.children) {
        if (ch.pid === undefined) ch.pid = nextPid++;
        ch.user = ch.user || g.user || PROJECT_DEFAULT_USER;
        ch.integrity = ch.integrity || '中';
        ch.session = ch.session ?? 1;
        ch.priority = ch.priority || '正常';
        ch.start = ch.start || g.start || '2026-12-20 08:51:00';
        ch.path = ch.path || g.path || '—';
        ch.cmd = ch.cmd || '—';
        ch.publisher = ch.publisher || g.publisher || '—';
        ch.parent = ch.parent || g.parent || '—';
        ch.desc = ch.desc || '';
        ch.threads = ch.threads ?? 12;
        ch.handles = ch.handles ?? 240;
        ch.gpuEngine = ch.gpuEngine || '3D';
        ch.cpuSet = ch.cpuSet || '0–15';
        ch.arch = ch.arch || 'x64';
        ch.status = ch.status || '';
      }
    }
  }

  function computePower(row) {
    const parts = [];
    if (typeof row.cpu === 'number') parts.push([0.50, clamp(row.cpu, 0, 100)]);
    if (typeof row.gpu === 'number') parts.push([0.35, clamp(row.gpu, 0, 100)]);
    if (typeof row.disk === 'number') parts.push([0.15, clamp((row.disk / 50) * 100, 0, 100)]);
    if (!parts.length) return null;
    const wsum = parts.reduce((a, p) => a + p[0], 0);
    const score = parts.reduce((a, p) => a + (p[0] / wsum) * p[1], 0);
    if (score < 5) return '非常低';
    if (score < 20) return '低';
    if (score < 50) return '中';
    if (score < 80) return '高';
    return '非常高';
  }

  function syncGroupStatus(g) {
    if (!g.children.length) return;
    const kids = g.children;
    if (kids.some((c) => c.status === '无响应')) g.status = '无响应';
    else if (kids.every((c) => c.status === '效率模式')) g.status = '效率模式';
    else if (kids.every((c) => c.status === '已挂起')) g.status = '已挂起';
    else g.status = '';
  }

  function recalc() {
    let cpu = 0, mem = 0, gpu = 0, net = 0, disk = 0, procs = 0;
    for (const g of GROUPS) {
      const c = { cpu: g.overhead.cpu || 0, mem: g.overhead.mem || 0, disk: g.overhead.disk || 0, net: g.overhead.net || 0, gpu: g.overhead.gpu || 0 };
      for (const ch of g.children) {
        c.cpu += typeof ch.cpu === 'number' ? ch.cpu : 0;
        c.mem += typeof ch.mem === 'number' ? ch.mem : 0;
        c.disk += typeof ch.disk === 'number' ? ch.disk : 0;
        c.net += typeof ch.net === 'number' ? ch.net : 0;
        c.gpu += typeof ch.gpu === 'number' ? ch.gpu : 0;
      }
      g.cpu = round2(c.cpu);
      g.mem = round1(c.mem);
      g.disk = round2(c.disk);
      g.net = round2(c.net);
      g.gpu = round2(c.gpu);
      g.count = g.extraCount + g.children.length;
      g.power = computePower(g);
      for (const ch of g.children) ch.power = computePower(ch);
      syncGroupStatus(g);
      cpu += g.cpu; mem += g.mem; disk += g.disk; net += g.net; gpu += g.gpu; procs += g.count;
    }
    totals.cpu = round1(clamp(cpu, 0, 100));
    totals.memMB = round1(mem);
    totals.memPct = round1((mem / TOTAL_MEM_MB) * 100);
    totals.gpu = round1(clamp(gpu, 0, 100));
    totals.net = round2(net);
    totals.diskMBps = round1(disk);
    totals.procs = procs;
  }

  // ------------------------------------------------------------------------
  // 5. 格式化
  // ------------------------------------------------------------------------
  function fmtCpu(v) { return v == null ? '—' : `${Number(v).toFixed(1)}%`; }
  function fmtMem(v) {
    if (v == null) return '—';
    const [int, dec] = Number(v).toFixed(1).split('.');
    return `${Number(int).toLocaleString('en-US')}.${dec} MB`;
  }
  function fmtDisk(v) { return v == null ? '—' : `${Number(v).toFixed(1)} MB/s`; }
  function fmtNet(v) { return v == null ? '—' : `${Number(v).toFixed(1)} Mbps`; }
  function fmtGpu(v) { return v == null ? '—' : `${Number(v).toFixed(1)}%`; }
  function formatRate(v) {
    if (v == null) return '—';
    if (v >= 1) return `${Number(v).toFixed(1)} Mbps`;
    return `${Math.round(Number(v) * 1000)} Kbps`;
  }
  function fmtMemGB(v) { return (v / 1024).toFixed(1); }

  function heatFor(key, value) {
    if (value == null || value <= 0) return '';
    if (key === 'cpu') return value < 5 ? 'h1' : value < 25 ? 'h2' : value < 60 ? 'h3' : 'h4';
    if (key === 'mem') {
      const pct = (value / TOTAL_MEM_MB) * 100;
      return pct < 1 ? 'h1' : pct < 5 ? 'h2' : pct < 15 ? 'h3' : 'h4';
    }
    if (key === 'disk') return value < 1 ? 'h1' : value < 10 ? 'h2' : value < 50 ? 'h3' : 'h4';
    if (key === 'net') return value < 0.064 ? 'h1' : value < 1 ? 'h2' : value < 10 ? 'h3' : 'h4';
    if (key === 'gpu') return value < 5 ? 'h1' : value < 25 ? 'h2' : value < 60 ? 'h3' : 'h4';
    return '';
  }
  function heatLabel(h) { return { h1: '低', h2: '中', h3: '高', h4: '极高' }[h] || ''; }

  function powerBars(power) {
    const lvl = POWER_LEVELS[power];
    if (!lvl) return '';
    return [1, 2, 3, 4, 5].map((i) => `<i class="${i <= lvl.n ? 'on' : ''}"></i>`).join('');
  }
  function statusHtml(status) {
    if (status === '效率模式') return `<span class="st eff">${icon('leaf', 12)}效率模式</span>`;
    if (status === '已挂起') return `<span class="st susp">${icon('pause', 12)}已挂起</span>`;
    if (status === '无响应') return `<span class="st hang">${icon('alert', 12)}无响应</span>`;
    return `<span class="st run"><span class="st-dot"></span>运行中</span>`;
  }
  function powerInlineHtml(power) {
    if (!power) return '<span class="na">—</span>';
    const lvl = POWER_LEVELS[power];
    return `<span class="power ${lvl.cls}"><span class="pbars">${powerBars(power)}</span><span>${power}</span></span>`;
  }

  // ------------------------------------------------------------------------
  // 6. 历史数据（种子随机，60 点 ≈ 60 秒）
  // ------------------------------------------------------------------------
  const N = 60;
  const HIST = { cpu: [], mem: [], diskActivity: [], diskRead: [], diskWrite: [], netRecv: [], netSend: [], gpu: [], gpu1: [], battery: [], batteryPower: [], cores: [], numa0: [], numa1: [] };

  function mulberry32(a) {
    return function () {
      a |= 0; a = (a + 0x6D2B79F5) | 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }
  let rand = mulberry32(20261220);

  function pushHist(arr, v) { arr.push(v); arr.shift(); }
  function diskIO() { return { read: totals.diskMBps * 0.66, write: totals.diskMBps * 0.34 }; }
  function netIO() { return { send: HIST.netSend[N - 1] ?? totals.net * 0.24, recv: HIST.netRecv[N - 1] ?? totals.net * 0.76 }; }

  function seededSeries(base, amp, opts = {}) {
    const arr = [];
    let v = base + (opts.start || 0);
    for (let i = 0; i < N; i++) {
      v += (rand() - 0.5) * amp + (base - v) * 0.08;
      if (opts.spikes && opts.spikes[i]) v += opts.spikes[i];
      v = clamp(v, opts.min ?? 0, opts.max ?? 100);
      arr.push(v);
    }
    return arr;
  }

  function normalizeCoreColumn(k, targetAvg) {
    const target = targetAvg * 16;
    for (let pass = 0; pass < 2; pass++) {
      let sum = 0;
      for (let i = 0; i < 16; i++) sum += HIST.cores[i][k];
      if (sum <= 0.0001) { for (let i = 0; i < 16; i++) HIST.cores[i][k] = targetAvg; continue; }
      const factor = target / sum;
      for (let i = 0; i < 16; i++) HIST.cores[i][k] = clamp(HIST.cores[i][k] * factor, 0, 100);
    }
  }

  function initHistories() {
    HIST.cpu = seededSeries(totals.cpu, 5.2, { start: -2.2, min: 1, max: 95, spikes: { 12: 4.5, 27: -2.5, 38: 5.2, 49: 3.0 } });
    HIST.cpu[N - 1] = totals.cpu;

    const mem = [];
    for (let i = 0; i < N; i++) {
      mem.push(round2(Math.max(1, totals.memPct - 1.7 + (i / (N - 1)) * 1.5 + Math.sin(i / 5.5) * 0.14 + (rand() - 0.5) * 0.16)));
    }
    mem[N - 1] = totals.memPct;
    HIST.mem = mem;

    HIST.diskActivity = seededSeries(perfState.diskActivity, 3.0, { start: -1, min: 0.3, max: 92, spikes: { 7: 8, 21: 13, 34: 6, 46: 11 } });
    HIST.diskActivity[N - 1] = perfState.diskActivity;
    const io = diskIO();
    HIST.diskRead = seededSeries(io.read, Math.max(0.4, io.read * 0.25), { start: -0.5, min: 0, max: 100, spikes: { 7: 6, 21: 9, 46: 7 } });
    HIST.diskRead[N - 1] = io.read;
    HIST.diskWrite = seededSeries(io.write, Math.max(0.25, io.write * 0.25), { start: -0.3, min: 0, max: 100, spikes: { 7: 3, 21: 5, 46: 4 } });
    HIST.diskWrite[N - 1] = io.write;

    const net = totals.net;
    HIST.netRecv = seededSeries(net * 0.76, 0.45, { start: -0.2, min: 0, max: 100, spikes: { 15: 1.1, 29: 2.4, 43: 1.5 } });
    HIST.netRecv[N - 1] = net * 0.76;
    HIST.netSend = seededSeries(net * 0.24, 0.16, { start: -0.1, min: 0, max: 100, spikes: { 15: 0.3, 29: 0.6 } });
    HIST.netSend[N - 1] = net * 0.24;

    HIST.gpu = seededSeries(totals.gpu, 5.5, { start: -2, min: 1, max: 99, spikes: { 9: 5, 24: -8, 37: 6, 52: 4 } });
    HIST.gpu[N - 1] = totals.gpu;
    HIST.gpu1 = seededSeries(perfState.gpu1, 0.7, { start: -0.2, min: 0, max: 8, spikes: { 20: 2.2, 45: 1.2 } });
    HIST.gpu1[N - 1] = perfState.gpu1;

    const bat = [];
    for (let i = 0; i < N; i++) bat.push(round2(perfState.batteryPct + (1 - i / (N - 1)) * 0.8 + (rand() - 0.5) * 0.04));
    bat[N - 1] = perfState.batteryPct;
    HIST.battery = bat;
    HIST.batteryPower = seededSeries(perfState.batteryPower, 0.9, { start: 0, min: 0.4, max: 8, spikes: { 18: 1.2, 42: 0.8 } });
    HIST.batteryPower[N - 1] = perfState.batteryPower;

    HIST.cores = CORE_WEIGHTS.map((w) => HIST.cpu.map((c) => clamp(c * (w / CORE_MEAN_W) * (0.88 + rand() * 0.24), 0, 100)));
    for (let k = 0; k < N; k++) normalizeCoreColumn(k, HIST.cpu[k]);
    coreNow = HIST.cores.map((arr) => arr[N - 1]);
    HIST.numa0 = []; HIST.numa1 = [];
    for (let k = 0; k < N; k++) {
      const vals = HIST.cores.map((a) => a[k]);
      HIST.numa0.push(avg(vals.slice(0, 8)));
      HIST.numa1.push(avg(vals.slice(8)));
    }
  }

  function advanceCores() {
    const bases = CORE_WEIGHTS.map((w) => totals.cpu * (w / CORE_MEAN_W));
    coreNow = coreNow.map((v, i) => clamp(v + (rand() - 0.5) * 6 + (bases[i] - v) * 0.12, 0, 100));
    const sum = coreNow.reduce((a, b) => a + b, 0);
    const target = totals.cpu * 16;
    if (sum > 0.001) {
      const f = target / sum;
      coreNow = coreNow.map((v) => clamp(v * f, 0, 100));
    }
    for (let i = 0; i < 16; i++) { HIST.cores[i].push(coreNow[i]); HIST.cores[i].shift(); }
    pushHist(HIST.numa0, avg(coreNow.slice(0, 8)));
    pushHist(HIST.numa1, avg(coreNow.slice(8)));
  }

  function fluctuateRow(row) {
    const fl = (v, pct, abs, min, max, spikeChance = 0, spikeAmt = 0) => {
      if (typeof v !== 'number') return v;
      let nv = v + (rand() - 0.48) * Math.max(v * pct, 0) + (rand() - 0.5) * abs;
      if (spikeChance && rand() < spikeChance) nv += spikeAmt * rand();
      return round2(clamp(nv, min, max));
    };
    row.cpu = fl(row.cpu, 0.14, 0.18, 0, 100);
    if (row.mem != null) row.mem = round1(clamp(row.mem + (rand() - 0.5) * 1.4, 0, 8192));
    row.disk = fl(row.disk, 0.25, 0.2, 0, 120, 0.06, 1.2);
    row.net = fl(row.net, 0.25, 0.05, 0, 50, 0.08, 0.4);
    row.gpu = fl(row.gpu, 0.1, 0.15, 0, 100, 0.04, 1.5);
  }

  // ------------------------------------------------------------------------
  // 7. 选择 / 查找辅助
  // ------------------------------------------------------------------------
  function findRefById(id) {
    if (!id) return null;
    for (const g of GROUPS) {
      if (g.id === id) return { id: g.id, kind: g.children.length ? 'group' : 'single', row: g, group: g };
      for (const ch of g.children) {
        if (ch.id === id) return { id: ch.id, kind: 'child', row: ch, group: g };
      }
    }
    return null;
  }
  function selectedRefs() { return [...state.selected].map(findRefById).filter(Boolean); }
  function svcById(id) { return SERVICES.find((s) => s.id === id) || null; }
  function startupById(id) { return STARTUP.find((s) => s.id === id) || null; }
  function connById(id) { return CONNECTIONS.find((c) => c.id === id) || null; }
  function isRowCritical(ref) {
    const r = ref.row;
    if (r.critical) return true;
    if (r.children && r.children.some((c) => c.critical)) return true;
    return r.name === 'WinTask';
  }
  function isRowEfficient(ref) {
    const r = ref.row;
    if (r.status === '效率模式') return true;
    if (r.children && r.children.length && r.children.some((c) => c.status === '效率模式')) return true;
    return false;
  }

  // ------------------------------------------------------------------------
  // 8. 进程表渲染
  // ------------------------------------------------------------------------
  function matchesQuery(row, group, q) {
    if (!q) return true;
    const parts = [row.name, row.pid, row.path, row.cmd, group && group !== row ? group.name : ''];
    return parts.some((p) => p != null && String(p).toLowerCase().includes(q));
  }
  function rowSortValue(ref) {
    const k = state.sort.key;
    if (!k) return null;
    const r = ref.row;
    if (k === 'name') return r.name;
    if (k === 'power') return r.power ? POWER_LEVELS[r.power].n : null;
    return r[k] ?? null;
  }
  function sortRefs(refs) {
    const { key, dir } = state.sort;
    if (!key) return refs;
    const sign = dir === 'asc' ? 1 : -1;
    return refs.map((r, i) => ({ r, i })).sort((a, b) => {
      const av = rowSortValue(a.r), bv = rowSortValue(b.r);
      const aN = av == null, bN = bv == null;
      if (aN && bN) return a.i - b.i;
      if (aN) return 1;
      if (bN) return -1;
      let c;
      if (typeof av === 'string') c = av.localeCompare(bv, 'zh-Hans-CN', { numeric: true });
      else c = av - bv;
      return c !== 0 ? c * sign : a.i - b.i;
    }).map((x) => x.r);
  }

  function buildVisibleRefs() {
    const q = state.search.trim().toLowerCase();
    const out = [];
    if (state.view === 'list') {
      for (const g of GROUPS) {
        if (g.children.length) {
          for (const ch of g.children) if (matchesQuery(ch, g, q)) out.push({ id: ch.id, kind: 'flat', row: ch, group: g });
        } else if (matchesQuery(g, null, q)) {
          out.push({ id: g.id, kind: 'flat', row: g, group: g });
        }
      }
      return sortRefs(out);
    }
    const groups = sortRefs(GROUPS.map((g) => ({ id: g.id, kind: g.children.length ? 'group' : 'single', row: g, group: g })));
    for (const ref of groups) {
      const g = ref.row;
      if (!g.children.length) {
        if (matchesQuery(g, null, q)) out.push(ref);
        continue;
      }
      const childMatches = q ? g.children.filter((ch) => matchesQuery(ch, g, q)) : g.children;
      const groupMatches = matchesQuery(g, null, q);
      if (q && !childMatches.length && !groupMatches) continue;
      const expanded = q ? true : state.expanded.has(g.id);
      out.push(ref);
      if (expanded) {
        const kids = sortRefs(childMatches.map((ch) => ({ id: ch.id, kind: 'child', row: ch, group: g })));
        out.push(...kids);
      }
    }
    return out;
  }

  function numCell(key, value, fmt) {
    if (value == null) return `<div class="cell num" role="gridcell"><span class="na">—</span></div>`;
    const h = heatFor(key, value);
    const zero = value === 0;
    const cls = ['heat', h, zero ? 'zero' : ''].filter(Boolean).join(' ');
    const tip = zero ? `${fmt(value)} · 无活动` : `${fmt(value)} · 热图档位：${heatLabel(h) || '低'}`;
    return `<div class="cell num" role="gridcell"><span class="${cls}" title="${tip}">${fmt(value)}</span></div>`;
  }
  function powerCell(power) {
    if (!power) return `<div class="cell num" role="gridcell"><span class="na">—</span></div>`;
    const lvl = POWER_LEVELS[power];
    return `<div class="cell num" role="gridcell"><span class="power ${lvl.cls}" title="估算，基于 CPU / GPU / 磁盘活动，非功耗测量"><span class="pbars">${powerBars(power)}</span><span>${power}</span></span></div>`;
  }

  function procCol(key) { return PROC_COLS.find((c) => c.key === key) || null; }
  function allOrderedProcCols() {
    const map = new Map(PROC_COLS.map((c) => [c.key, c]));
    const seen = new Set();
    const out = [];
    for (const k of state.colOrder) {
      if (map.has(k) && !seen.has(k)) { out.push(map.get(k)); seen.add(k); }
    }
    for (const c of PROC_COLS) if (!seen.has(c.key)) out.push(c);
    const name = out.find((c) => c.key === 'name');
    return name ? [name, ...out.filter((c) => c.key !== 'name')] : out;
  }
  function orderedProcCols() { return allOrderedProcCols().filter((c) => state.selectedCols.has(c.key)); }
  function colWidthOf(c) { return state.colWidths[c.key] ?? (c.key === 'name' ? c.min : c.width); }

  function applyProcCols() {
    const scroller = $('#procScroll');
    if (!scroller) return;
    const visible = orderedProcCols();
    const cols = visible.map((c) => {
      const w = state.colWidths[c.key];
      if (w != null) return `${Math.round(w)}px`;
      return c.width == null ? `minmax(${c.min}px, 1fr)` : `${c.width}px`;
    }).join(' ');
    const minw = visible.reduce((a, c) => a + colWidthOf(c), 0);
    scroller.style.setProperty('--proc-cols', cols);
    scroller.style.setProperty('--proc-minw', `${Math.round(minw)}px`);
  }

  function rowHtml(ref) {
    const { row, kind } = ref;
    const isGroup = kind === 'group';
    const isChild = kind === 'child';
    const iconKind = row.icon || (ref.group && ref.group.icon) || 'generic';
    const expanded = state.expanded.has(row.id);
    const selected = state.selected.has(row.id);
    const chev = isGroup
      ? `<button class="expander ${expanded ? 'open' : ''}" data-expand="${row.id}" tabindex="-1" aria-label="${expanded ? '折叠' : '展开'} ${escAttr(row.name)}">${icon('chevron-right', 13)}</button>`
      : '';
    const count = isGroup ? `<span class="pcount">(${row.count})</span>` : '';
    const nameCell = `<div class="cell cell-name" role="gridcell">${chev}${appIcon(iconKind, isChild ? 16 : 20)}<span class="pnamewrap"><span class="pname" title="${escAttr(row.name)}">${esc(row.name)}</span>${count}</span><button class="row-more" data-row-menu="${escAttr(row.id)}" tabindex="-1" aria-label="${escAttr(row.name)} 的更多操作" title="更多操作">${icon('more', 14)}</button></div>`;
    const cells = [];
    const fmtMap = { cpu: fmtCpu, mem: fmtMem, disk: fmtDisk, net: fmtNet, gpu: fmtGpu };
    for (const col of orderedProcCols()) {
      if (col.key === 'name') continue;
      if (col.key === 'status') cells.push(`<div class="cell" role="gridcell">${statusHtml(row.status)}</div>`);
      else if (col.key === 'power') cells.push(row.power ? powerCell(row.power) : powerCell(null));
      else cells.push(numCell(col.key, row[col.key], fmtMap[col.key]));
    }
    return `<div class="proc-row ${isChild ? 'child' : (isGroup ? 'group' : 'single')} ${selected ? 'selected' : ''}" data-id="${escAttr(row.id)}" data-kind="${kind}" role="row" aria-selected="${selected}" tabindex="0">${nameCell}${cells.join('')}</div>`;
  }

  function renderProcHead() {
    const s = state.sort;
    const arrow = (key) => `<span class="sort-arrow">${icon(s.key === key ? (s.dir === 'asc' ? 'arrow-up' : 'arrow-down') : 'arrow-down', 12)}</span>`;
    const head = [];
    for (const col of orderedProcCols()) {
      const isNum = col.key !== 'name';
      const active = s.key === col.key;
      const sum = col.sum ? `<span class="h-sum">${esc(col.sum())}</span>` : '';
      const title = col.key === 'power' ? ' title="估算，基于 CPU / GPU / 磁盘活动，非功耗测量"' : '';
      const minW = COL_MIN[col.key] || 64;
      const maxW = COL_MAX[col.key] || 240;
      const curW = Math.round(colWidthOf(col));
      const sortBtn = `<button class="h-sort" type="button" tabindex="0"${title} aria-label="${escAttr(col.label)}${col.sortable ? '，点击排序' : ''}"><span class="h-label">${col.label}</span>${sum}${col.sortable ? arrow(col.key) : ''}</button>`;
      head.push(`<div class="hcell ${isNum ? 'num ' : ''}${col.sortable ? 'sortable ' : ''}${active ? 'active ' : ''}${col.locked ? 'locked' : ''}"${col.sortable ? ` data-sort="${col.key}"` : ''} data-col="${col.key}" role="columnheader"${col.sortable ? ` aria-sort="${active ? (s.dir === 'asc' ? 'ascending' : 'descending') : 'none'}"` : ''}>${sortBtn}<span class="col-resize" data-resize="${col.key}" role="separator" aria-orientation="vertical" aria-label="调整 ${escAttr(col.label)} 列宽" aria-valuemin="${minW}" aria-valuemax="${maxW}" aria-valuenow="${curW}" tabindex="0" title="拖动调整列宽 · 双击复位"></span></div>`);
    }
    $('#procHead').innerHTML = head.join('');
  }

  function renderTable() {
    const scroller = $('#procScroll');
    const top = scroller.scrollTop, left = scroller.scrollLeft;
    const refs = buildVisibleRefs();
    state.refs = new Map(refs.map((r) => [r.id, r]));
    state.visibleIds = refs.map((r) => r.id);
    scroller.classList.toggle('view-tree', state.view === 'tree');
    const body = $('#procBody');
    if (!refs.length) {
      const q = state.search.trim();
      body.innerHTML = `<div class="empty-state"><div class="empty-ico">${icon('search', 20)}</div><div class="empty-title">没有匹配的进程</div><div class="empty-sub">${q ? `没有找到与“${esc(q)}”匹配的名称、PID 或命令行。` : '当前视图没有可显示的进程。'}</div>${q ? `<button class="btn" data-empty-clear>${icon('x', 13)}清除搜索</button>` : ''}</div>`;
    } else {
      body.innerHTML = refs.map(rowHtml).join('');
    }
    body.classList.toggle('is-empty', !refs.length);
    renderProcHead();
    scroller.scrollTop = top;
    scroller.scrollLeft = left;
    updateToolbarSelection();
    renderStatusRight();
  }

  function updateToolbarSelection() {
    const def = $('#procToolbarDefault');
    const sel = $('#procSelectionBar');
    if (!def || !sel) return;
    const has = state.selected.size > 0;
    def.hidden = has;
    sel.hidden = !has;
    if (!has) { sel.innerHTML = ''; return; }
    const refs = selectedRefs();
    const allPaused = refs.length > 0 && refs.every((r) => r.row.status === '已挂起' || (r.kind === 'group' && r.row.children.length > 0 && r.row.children.every((c) => c.status === '已挂起')));
    const count = selectedProcessCount();
    sel.innerHTML = `<span class="sel-count">已选 <b>${state.selected.size}</b> 项${count > state.selected.size ? ` · 共 ${count} 个进程` : ''}</span>
      <button class="btn danger-soft sm" id="selEndBtn" title="结束选中的任务 (Delete)">${icon('square', 13)}结束任务</button>
      <button class="btn sm" id="selEffBtn" title="切换效率模式">${icon('zap', 13)}效率模式</button>
      <button class="btn sm" id="selPauseBtn" title="暂停 / 恢复">${icon(allPaused ? 'play' : 'pause', 13)}${allPaused ? '恢复' : '暂停'}</button>
      <button class="btn ghost sm" id="selCopyBtn" title="复制选中行 (Ctrl+C)">${icon('copy', 13)}复制</button>
      <button class="btn ghost sm" id="selMoreBtn" title="更多操作">${icon('more', 13)}更多</button>
      <div class="toolbar-spacer"></div>
      <span class="sel-hint">Esc 取消选择 · Enter 查看详情</span>
      <button class="btn ghost sm" id="selClearBtn" title="取消选择 (Esc)">${icon('x', 13)}取消选择</button>`;
  }

  function selectedProcessCount() {
    const refs = selectedRefs();
    if (!refs.length) return 0;
    return buildKillPlan(refs).count;
  }

  function renderStatusRight() {
    const right = $('#statusRight');
    if (!right) return;
    if (state.page === 'processes') {
      const n = state.selected.size;
      const cnt = selectedProcessCount();
      right.innerHTML = n
        ? `<span class="status-note">${icon('check', 13)}已选 ${n} 项${cnt > n ? ` · 共 ${cnt} 个进程` : ''}</span>`
        : `<span class="status-note">${icon('apps', 13)}共 ${totals.procs} 个进程 · 应用分组视图</span>`;
    } else if (state.page === 'performance') {
      right.innerHTML = `<button class="btn sm" id="resmonBtn">${icon('external', 13)}打开资源监视器</button>`;
    } else if (state.page === 'services') {
      const run = SERVICES.filter((s) => s.status === '运行中').length;
      const stop = SERVICES.filter((s) => s.status === '已停止').length;
      const pause = SERVICES.filter((s) => s.status === '已暂停').length;
      right.innerHTML = `<span class="status-note">运行中 ${run} · 已停止 ${stop} · 已暂停 ${pause}</span><button class="btn sm" id="openServicesBtn">${icon('external', 13)}打开服务</button>`;
    } else if (state.page === 'startup') {
      const en = STARTUP.filter((s) => s.status === '已启用').length;
      const dis = STARTUP.filter((s) => s.status === '已禁用').length;
      right.innerHTML = `<span class="status-note">已启用 ${en} · 已禁用 ${dis} · 上次 BIOS 4.8 秒</span><span class="status-note">所有用户启动项需管理员权限</span>`;
    } else if (state.page === 'connections') {
      const est = CONNECTIONS.filter((c) => c.state === '已建立').length;
      const udp = CONNECTIONS.filter((c) => c.proto === 'UDP').length;
      const listen = CONNECTIONS.filter((c) => c.state === '监听').length;
      right.innerHTML = `<span class="status-note">监听 ${listen} · 已建立 ${est} · UDP ${udp}</span><span class="status-note">双击查看详情</span>`;
    } else {
      right.innerHTML = `<span class="status-note">${icon('shield', 13)}本地历史 · 保留 7 天 · 零遥测</span>`;
    }
  }

  // ------------------------------------------------------------------------
  // 9. 详情 Sheet / 硬件详情
  // ------------------------------------------------------------------------
  function rowHistory(row) {
    if (row._hist) return row._hist;
    const base = typeof row.cpu === 'number' ? row.cpu : 0;
    let s = 2166136261;
    for (let i = 0; i < row.id.length; i++) { s ^= row.id.charCodeAt(i); s = Math.imul(s, 16777619); }
    let v = base;
    const arr = [];
    for (let i = 0; i < 60; i++) {
      s = (Math.imul(s, 1664525) + 1013904223) >>> 0;
      const r = s / 4294967296;
      v = clamp(v + (r - 0.5) * Math.max(base * 0.35, 0.4) + (base - v) * 0.09, 0, 100);
      arr.push(v);
    }
    arr[59] = base;
    row._hist = arr;
    return arr;
  }

  function detailModel(ref) {
    const { row, kind, group } = ref;
    const isGroup = kind === 'group';
    const iconKind = row.icon || (group && group.icon) || 'generic';
    const pidVal = row.pid !== undefined ? row.pid : (group ? group.pid : null);
    const kindLabel = isGroup ? `应用分组 · ${row.count} 个进程` : (kind === 'child' ? '子进程' : '进程');
    const hasKids = !!(row.children && row.children.length);
    const sumField = (field) => hasKids ? row.children.reduce((a, c) => a + (typeof c[field] === 'number' ? c[field] : 0), 0) : null;
    const threads = row.threads ?? sumField('threads') ?? '—';
    const handles = row.handles ?? sumField('handles') ?? '—';
    return {
      row, kind, group, isGroup, iconKind,
      name: row.name,
      meta: `PID ${pidVal ?? '—'} · ${isRowCritical(ref) ? '受保护的关键进程' : kindLabel}`,
      status: row.status || '',
      path: row.path || (group && group.path) || '—',
      cmd: row.cmd || (group && group.cmd) || '—',
      parent: row.parent || (group && group.parent) || '—',
      user: row.user || (group && group.user) || PROJECT_DEFAULT_USER,
      start: row.start || (group && group.start) || '—',
      publisher: row.publisher || (group && group.publisher) || '—',
      integrity: row.integrity || '中',
      session: row.session ?? 1,
      threads: threads === '—' ? '—' : Number(threads).toLocaleString('en-US'),
      handles: handles === '—' ? '—' : Number(handles).toLocaleString('en-US'),
      priority: row.priority || '正常',
      cpuSet: row.cpuSet || '0–15',
      arch: 'x64',
      gpuEngine: row.gpuEngine || '3D',
      critical: isRowCritical(ref),
      eff: isRowEfficient(ref),
      hist: rowHistory(row),
    };
  }

  function copyBtn(text) {
    return `<button class="copy-inline" data-copy="${encodeURIComponent(String(text))}" title="复制" aria-label="复制">${icon('copy', 11)}</button>`;
  }
  function sheetResizeHtml() {
    return `<div class="sheet-resize" role="separator" aria-orientation="vertical" aria-label="调整详情面板宽度" aria-valuemin="${SHEET_MIN_W}" aria-valuemax="${SHEET_MAX_W}" aria-valuenow="${Math.round(state.sheetWidth)}" tabindex="0" title="拖动调整宽度 · 双击复位"></div>`;
  }
  function isBottomSheet() { const app = $('#app'); return !!app && app.clientWidth <= SHEET_BOTTOM_MAX; }
  function sheetAreaH() {
    const content = $('#content');
    if (content && content.clientHeight > 0) return content.clientHeight;
    const app = $('#app');
    return app && app.clientHeight > 0 ? app.clientHeight : 600;
  }
  function applySheetDims() {
    const content = $('#content');
    if (!content) return;
    content.style.setProperty('--sheet-w', `${Math.round(state.sheetWidth)}px`);
    if (state.sheetHeight != null) content.style.setProperty('--sheet-h', `${Math.round(state.sheetHeight)}px`);
    else content.style.removeProperty('--sheet-h');
  }
  function applyPerfSideWidth() {
    const page = $('.page-performance');
    if (page) {
      if (state.perfSideW == null) {
        page.classList.remove('has-custom-side');
        page.style.removeProperty('--perf-side-w');
      } else {
        page.classList.add('has-custom-side');
        page.style.setProperty('--perf-side-w', `${Math.round(state.perfSideW)}px`);
      }
    }
    const sp = $('#perfSplitter');
    if (sp) {
      const side = $('#perfSide');
      const actual = side ? side.getBoundingClientRect().width : 0;
      const cur = state.perfSideW ?? (actual > 0 ? clamp(actual, PERF_SIDE_MIN, PERF_SIDE_MAX) : PERF_SIDE_DEFAULT);
      sp.setAttribute('aria-valuenow', String(Math.round(cur)));
    }
  }
  function syncSheetResizeAria() {
    const bottom = isBottomSheet();
    const areaH = sheetAreaH();
    $$('.sheet .sheet-resize').forEach((h) => {
      const sheet = h.closest('.sheet');
      if (!sheet) return;
      h.setAttribute('aria-orientation', bottom ? 'horizontal' : 'vertical');
      h.setAttribute('aria-label', bottom ? '调整详情面板高度' : '调整详情面板宽度');
      h.title = bottom ? '拖动调整高度 · 双击复位' : '拖动调整宽度 · 双击复位';
      if (bottom) {
        h.setAttribute('aria-valuemin', '240');
        h.setAttribute('aria-valuemax', String(Math.max(240, Math.round(areaH * 0.9))));
        const rectH = sheet.getBoundingClientRect().height;
        const curH = state.sheetHeight != null ? state.sheetHeight : (rectH > 0 ? rectH : areaH * 0.72);
        h.setAttribute('aria-valuenow', String(Math.round(curH)));
      } else {
        h.setAttribute('aria-valuemin', String(SHEET_MIN_W));
        h.setAttribute('aria-valuemax', String(SHEET_MAX_W));
        h.setAttribute('aria-valuenow', String(Math.round(state.sheetWidth)));
      }
    });
  }

  function renderDetailSheet() {
    const ref = findRefById(state.detailId);
    if (!ref) { if (state.sheet === 'detail') closeSheet(); return; }
    const m = detailModel(ref);
    const r = ref.row;
    const oldTM = typeof r.cpu === 'number' ? `${(r.cpu * 1.19).toFixed(1)}%` : '—';
    const sheet = $('#detailSheet');
    sheet.innerHTML = `${sheetResizeHtml()}
      <div class="sheet-head">
        <div class="sheet-head-main">
          ${appIcon(m.iconKind, 40)}
          <div class="sheet-title">
            <div class="sheet-name">${esc(m.name)}</div>
            <div class="sheet-meta">${esc(m.meta)}</div>
            <div class="sheet-badges">${statusHtml(m.status)}${m.critical ? `<span class="badge danger">${icon('shield', 11)}受保护</span>` : ''}${m.isGroup ? `<span class="badge">${r.count} 个进程</span>` : ''}</div>
          </div>
        </div>
        <button class="icon-btn sheet-close" data-sheet-close="detail" aria-label="关闭详情">${icon('x')}</button>
      </div>
      <div class="sheet-actions">
        <button class="btn danger-soft sm" data-detail-action="end" ${m.critical ? 'disabled title="受系统保护的关键进程"' : ''}>${icon('square', 13)}结束任务</button>
        <button class="btn sm" data-detail-action="eff" ${m.critical ? 'disabled title="关键进程不支持效率模式"' : ''}>${icon('zap', 13)}${m.eff ? '退出效率模式' : '效率模式'}</button>
        <button class="btn ghost sm" data-detail-action="loc">${icon('folder', 13)}打开文件位置</button>
      </div>
      <div class="sheet-body">
        <section>
          <div class="sec-title"><span>资源使用</span><span class="sec-note">1 秒采样 · 标准口径</span></div>
          <div class="detail-grid">
            <div class="detail-stat"><span class="ds-label">CPU</span><span class="ds-val">${fmtCpu(r.cpu)}</span><span class="ds-sub">旧 TM 口径 ${oldTM} · 近似对照</span></div>
            <div class="detail-stat"><span class="ds-label">内存 · Private Working Set</span><span class="ds-val">${fmtMem(r.mem)}</span><span class="ds-sub">工作集 ${fmtMem(r.mem)}</span></div>
            <div class="detail-stat"><span class="ds-label">磁盘</span><span class="ds-val">${fmtDisk(r.disk)}</span><span class="ds-sub">读取 + 写入合计</span></div>
            <div class="detail-stat"><span class="ds-label">网络</span><span class="ds-val">${fmtNet(r.net)}</span><span class="ds-sub">ETW 按 PID 归属</span></div>
            <div class="detail-stat"><span class="ds-label">GPU · 最忙引擎</span><span class="ds-val">${fmtGpu(r.gpu)}</span><span class="ds-sub">引擎：${esc(m.gpuEngine)}</span></div>
            <div class="detail-stat"><span class="ds-label">电源使用情况（估算）</span><span class="ds-val">${powerInlineHtml(r.power)}</span><span class="ds-sub">非功耗测量</span></div>
          </div>
          <div class="spark-card">
            <div class="spark-head"><span>CPU 使用率</span><span class="muted">最近 60 秒</span></div>
            <div class="detail-spark">${sparkSvg(m.hist, CHART.cpu, { viewW: 400, viewH: 56, auto: true })}</div>
          </div>
        </section>
        <section>
          <div class="sec-title"><span>身份</span><span class="sec-note">按需解析 · 有界缓存</span></div>
          <div class="kv"><span class="kv-k">路径</span><div class="kv-v mono">${esc(m.path)}${m.path !== '—' ? copyBtn(m.path) : ''}</div></div>
          <div class="kv"><span class="kv-k">命令行</span><div class="kv-v"><div class="code-block ${m.cmd === '—' ? 'dash' : ''}">${esc(m.cmd)}${m.cmd !== '—' ? copyBtn(m.cmd) : ''}</div></div></div>
          <div class="kv"><span class="kv-k">父进程</span><div class="kv-v">${esc(String(m.parent))}</div></div>
          <div class="kv"><span class="kv-k">用户</span><div class="kv-v">${esc(m.user)}</div></div>
          <div class="kv"><span class="kv-k">发布者</span><div class="kv-v">${esc(m.publisher)}</div></div>
          <div class="kv"><span class="kv-k">签名</span><div class="kv-v">${m.publisher !== '—' ? `<span class="badge success" style="height:19px">${icon('check', 11)}有效 · Authenticode</span>` : '<span class="na">—</span>'}</div></div>
          <div class="kv"><span class="kv-k">启动时间</span><div class="kv-v">${esc(m.start)}</div></div>
        </section>
        <section>
          <div class="sec-title"><span>详细信息</span></div>
          <div class="sheet-kv-grid">
            <div class="kv"><span class="kv-k">线程数</span><div class="kv-v">${m.threads}</div></div>
            <div class="kv"><span class="kv-k">句柄数</span><div class="kv-v">${m.handles}</div></div>
            <div class="kv"><span class="kv-k">优先级</span><div class="kv-v">${esc(m.priority)}</div></div>
            <div class="kv"><span class="kv-k">完整性级别</span><div class="kv-v">${esc(m.integrity)}</div></div>
            <div class="kv"><span class="kv-k">会话</span><div class="kv-v">${m.session}</div></div>
            <div class="kv"><span class="kv-k">CPU 集</span><div class="kv-v">${esc(m.cpuSet)}</div></div>
            <div class="kv"><span class="kv-k">架构</span><div class="kv-v">${m.arch}</div></div>
            <div class="kv"><span class="kv-k">当前状态</span><div class="kv-v">${esc(m.status || '运行中')}</div></div>
          </div>
        </section>
        <div class="sheet-footnote">${icon('info', 12)}<span>缺失或不可用的字段显示为 —，不伪造 0。电源使用情况为基于 CPU / GPU / 磁盘活动的估算，非功耗测量；旧 TM 口径为近似对照。</span></div>
      </div>`;
  }

  function hwRow(k, v) { return `<div class="hw-row"><span>${esc(k)}</span><b>${esc(v)}</b></div>`; }
  function renderHardwareSheet() {
    const memUsed = fmtMemGB(totals.memMB);
    $('#hardwareSheet').innerHTML = `${sheetResizeHtml()}
      <div class="sheet-head">
        <div class="sheet-head-main">
          <span class="ph-ico" style="width:40px;height:40px;border-radius:11px;margin:0">${icon('cpu', 20)}</span>
          <div class="sheet-title">
            <div class="sheet-name">硬件详情</div>
            <div class="sheet-meta">DESKTOP-DEMO01 · 数据来源：SMBIOS / PDH / D3DKMT</div>
          </div>
        </div>
        <button class="icon-btn sheet-close" data-sheet-close="hardware" aria-label="关闭硬件详情">${icon('x')}</button>
      </div>
      <div class="sheet-body">
        <div class="hw-group">
          <div class="hw-group-title">${icon('cpu', 14)}处理器<span class="src">SMBIOS / CPUID</span></div>
          ${hwRow('型号', 'AMD Ryzen 7 7840HS w/ Radeon 780M')}
          ${hwRow('内核 / 逻辑处理器', '8 / 16')}
          ${hwRow('基准速度', '3.80 GHz')}
          ${hwRow('当前速度', '3.84 GHz')}
          ${hwRow('L1 / L2 / L3 缓存', '512 KB / 8 MB / 16 MB')}
          ${hwRow('插槽 / 虚拟化', '1 / 已启用')}
          ${hwRow('CPU 温度', '—（0.1.0 不读取）')}
        </div>
        <div class="hw-group">
          <div class="hw-group-title">${icon('memory', 14)}内存<span class="src">SMBIOS</span></div>
          ${hwRow('容量', '16.0 GB')}
          ${hwRow('配置', '2 × 8 GB DDR5-5600 SODIMM')}
          ${hwRow('已用插槽', '2 / 2')}
          ${hwRow('当前使用', `${memUsed} GB (${totals.memPct.toFixed(1)}%)`)}
          ${hwRow('为硬件保留', '512 MB')}
        </div>
        <div class="hw-group">
          <div class="hw-group-title">${icon('disk', 14)}磁盘<span class="src">IOCTL / SetupAPI</span></div>
          ${hwRow('型号', 'SK hynix PC801 NVMe 1 TB')}
          ${hwRow('类型 / 容量', 'NVMe SSD / 953.9 GB')}
          ${hwRow('已格式化', '931.5 GB')}
          ${hwRow('系统磁盘 / 页面文件', '是 / 是')}
        </div>
        <div class="hw-group">
          <div class="hw-group-title">${icon('gpu', 14)}GPU<span class="src">D3DKMT / PDH</span></div>
          ${hwRow('GPU 0', 'NVIDIA GeForce RTX 4060 Laptop GPU (8 GB)')}
          ${hwRow('GPU 1', 'AMD Radeon 780M Graphics (共享)')}
          ${hwRow('驱动程序版本', '560.94')}
          ${hwRow('当前利用率 / 温度', `${totals.gpu.toFixed(1)}% / 52 °C`)}
          ${hwRow('DirectX', '12 (FL 12.1)')}
        </div>
        <div class="hw-group">
          <div class="hw-group-title">${icon('monitor', 14)}系统<span class="src">Registry / SMBIOS</span></div>
          ${hwRow('操作系统', 'Windows 11 专业版 23H2 (22631.4460)')}
          ${hwRow('固件 / Secure Boot', 'UEFI / 已启用')}
          ${hwRow('BIOS / 主板', 'N3HET54W (1.24) / LENOVO LNVNB161216')}
          ${hwRow('系统类型', 'x64')}
        </div>
        <div class="hw-group">
          <div class="hw-group-title">${icon('battery', 14)}电池<span class="src">Battery Class / IOCTL</span></div>
          ${hwRow('设计 / 满充容量', '60.0 Wh / 56.2 Wh')}
          ${hwRow('当前容量', '48.9 Wh')}
          ${hwRow('健康度 / 循环次数', '93.7% / 142')}
          ${hwRow('状态', '使用中（放电）')}
        </div>
        <div class="sheet-footnote">${icon('info', 12)}<span>缺失字段显示为 —；CPU 与主板温度不在 0.1.0 范围（不做 可选内核驱动方案 / 内核传感器）。数据来源标注为设计约定，原型使用模拟值。</span></div>
      </div>`;
  }

  function setSheet(which) {
    state.sheet = which;
    applySheetDims();
    const d = $('#detailSheet'), h = $('#hardwareSheet');
    if (d) { d.classList.toggle('open', which === 'detail'); d.setAttribute('aria-hidden', which === 'detail' ? 'false' : 'true'); }
    if (h) { h.classList.toggle('open', which === 'hardware'); h.setAttribute('aria-hidden', which === 'hardware' ? 'false' : 'true'); }
    if (which) requestAnimationFrame(syncSheetResizeAria);
  }
  function closeSheet() {
    const was = state.sheet;
    setSheet(null);
    state.detailId = null;
    state.sheetKind = null;
    if (was) {
      const el = $('#procBody .proc-row.selected, #svcBody .data-row.selected, #startBody .data-row.selected, #connBody .data-row.selected');
      if (el) el.focus({ preventScroll: true });
    }
  }
  function openDetail(id) {
    const ref = findRefById(id);
    if (!ref) return;
    state.sheetKind = 'process';
    state.detailId = id;
    if (!state.selected.has(id) || state.selected.size !== 1) {
      state.selected = new Set([id]);
      state.anchorId = id;
      if (state.page === 'processes') renderTable();
    }
    renderDetailSheet();
    setSheet('detail');
    renderStatusRight();
    const close = $('#detailSheet .sheet-close');
    if (close) close.focus({ preventScroll: true });
  }
  function openHardwareSheet() {
    state.detailId = null;
    state.sheetKind = 'hardware';
    renderHardwareSheet();
    setSheet('hardware');
    const close = $('#hardwareSheet .sheet-close');
    if (close) close.focus({ preventScroll: true });
  }
  function openServiceSheet(id) {
    if (!svcById(id)) return;
    state.sheetKind = 'service'; state.detailId = id;
    renderServiceSheet(); setSheet('detail'); renderStatusRight();
    const close = $('#detailSheet .sheet-close'); if (close) close.focus({ preventScroll: true });
  }
  function openStartupSheet(id) {
    if (!startupById(id)) return;
    state.sheetKind = 'startup'; state.detailId = id;
    renderStartupSheet(); setSheet('detail'); renderStatusRight();
    const close = $('#detailSheet .sheet-close'); if (close) close.focus({ preventScroll: true });
  }
  function openConnectionSheet(id) {
    if (!connById(id)) return;
    state.sheetKind = 'connection'; state.detailId = id;
    renderConnectionSheet(); setSheet('detail'); renderStatusRight();
    const close = $('#detailSheet .sheet-close'); if (close) close.focus({ preventScroll: true });
  }
  function renderActiveSheet() {
    if (state.sheetKind === 'process') renderDetailSheet();
    else if (state.sheetKind === 'service') renderServiceSheet();
    else if (state.sheetKind === 'startup') renderStartupSheet();
    else if (state.sheetKind === 'connection') renderConnectionSheet();
    else if (state.sheetKind === 'hardware') renderHardwareSheet();
    requestAnimationFrame(syncSheetResizeAria);
  }
  function sheetHeadHtml(iconHtml, name, meta, badgesHtml) {
    return `${sheetResizeHtml()}<div class="sheet-head"><div class="sheet-head-main">${iconHtml}<div class="sheet-title"><div class="sheet-name">${esc(name)}</div><div class="sheet-meta">${esc(meta)}</div><div class="sheet-badges">${badgesHtml}</div></div></div><button class="icon-btn sheet-close" data-sheet-close="detail" aria-label="关闭详情">${icon('x')}</button></div>`;
  }
  function serviceStatusHtml(status) {
    if (status === '运行中') return `<span class="st run"><span class="st-dot"></span>运行中</span>`;
    if (status === '已暂停') return `<span class="st paused">${icon('pause', 12)}已暂停</span>`;
    return `<span class="st stopped">${icon('square', 11)}已停止</span>`;
  }
  function renderServiceSheet() {
    const s = svcById(state.detailId);
    if (!s) { if (state.sheet === 'detail') closeSheet(); return; }
    const run = s.status === '运行中', stopped = s.status === '已停止', paused = s.status === '已暂停';
    $('#detailSheet').innerHTML = `
      ${sheetHeadHtml(appIcon(s.icon, 40), s.name, `服务 · ${s.key} · PID ${s.pid ?? '—'}`, `${serviceStatusHtml(s.status)}<span class="badge">${esc(s.group)}</span>${s.protected ? `<span class="badge danger">${icon('shield', 11)}受保护</span>` : ''}`)}
      <div class="sheet-actions">
        <button class="btn danger-soft sm" data-svc-action="stop" ${run ? '' : 'disabled'}>${icon('square', 13)}停止</button>
        <button class="btn sm" data-svc-action="start" ${stopped ? '' : 'disabled'}>${icon('play', 13)}启动</button>
        <button class="btn sm" data-svc-action="restart" ${run ? '' : 'disabled'}>${icon('refresh', 13)}重启</button>
        <button class="btn sm" data-svc-action="pause" ${run ? '' : 'disabled'}>${icon('pause', 13)}暂停</button>
        <button class="btn sm" data-svc-action="resume" ${paused ? '' : 'disabled'}>${icon('play', 13)}恢复</button>
      </div>
      <div class="sheet-body">
        <section>
          <div class="sec-title"><span>启动类型</span><span class="sec-note">修改需要管理员权限与确认</span></div>
          <div class="seg small" role="group" aria-label="启动类型">
            ${['自动', '自动（延迟启动）', '手动', '禁用'].map((t) => `<button class="${s.startup === t ? 'active' : ''}" data-svc-startup="${t}">${t}</button>`).join('')}
          </div>
        </section>
        <section>
          <div class="sec-title"><span>概览</span><span class="sec-note">服务控制管理器（模拟）</span></div>
          <div class="kv"><span class="kv-k">服务名称</span><div class="kv-v mono">${esc(s.key)}</div></div>
          <div class="kv"><span class="kv-k">显示名称</span><div class="kv-v">${esc(s.name)}</div></div>
          <div class="kv"><span class="kv-k">描述</span><div class="kv-v">${esc(s.desc)}</div></div>
          <div class="kv"><span class="kv-k">PID</span><div class="kv-v">${s.pid ?? '—'}</div></div>
          <div class="kv"><span class="kv-k">状态</span><div class="kv-v">${serviceStatusHtml(s.status)}</div></div>
          <div class="kv"><span class="kv-k">启动类型</span><div class="kv-v">${esc(s.startup)}</div></div>
          <div class="kv"><span class="kv-k">分组</span><div class="kv-v">${esc(s.group)}</div></div>
        </section>
        <section>
          <div class="sec-title"><span>配置与依赖</span></div>
          <div class="kv"><span class="kv-k">登录身份</span><div class="kv-v">${esc(s.account)}</div></div>
          <div class="kv"><span class="kv-k">可执行路径</span><div class="kv-v"><div class="code-block">${esc(s.path)}${copyBtn(s.path)}</div></div></div>
          <div class="kv"><span class="kv-k">依赖服务</span><div class="kv-v">${esc(s.deps)}</div></div>
          <div class="kv"><span class="kv-k">依赖它的服务</span><div class="kv-v">${esc(s.dependents)}</div></div>
        </section>
        <div class="sheet-footnote">${icon('info', 12)}<span>0.2.0 规划预览：实际停止、重启或修改启动类型会经过权限校验与确认；受保护服务默认禁止停止，关键依赖不可用时给出结构化错误。</span></div>
      </div>`;
  }
  function impactHtml(level, impact) {
    const cls = { 高: 'high', 中: 'medium', 低: 'low', 无: 'none' }[impact] || 'none';
    return `<span class="impact ${cls}"><span class="impact-bars">${[1, 2, 3].map((i) => `<i class="${i <= level ? 'on' : ''}"></i>`).join('')}</span><span>${esc(impact)}</span></span>`;
  }
  function startupStatusHtml(status) {
    return status === '已启用'
      ? `<span class="st run"><span class="st-dot"></span>已启用</span>`
      : `<span class="st stopped">${icon('square', 11)}已禁用</span>`;
  }
  function startupScope(s) {
    if (s.scope) return s.scope;
    if (s.type === '注册表') return s.location.startsWith('HKLM') ? '注册表（所有用户）' : '注册表（当前用户）';
    if (s.type === '启动文件夹') return '启动文件夹（当前用户）';
    if (s.type === '计划任务') return '计划任务（所有用户）';
    return s.type;
  }
  function startupNeedsAdmin(s) { return startupScope(s).includes('所有用户'); }
  function renderStartupSheet() {
    const s = startupById(state.detailId);
    if (!s) { if (state.sheet === 'detail') closeSheet(); return; }
    const enabled = s.status === '已启用';
    const scope = startupScope(s);
    const needsAdmin = startupNeedsAdmin(s);
    $('#detailSheet').innerHTML = `
      ${sheetHeadHtml(appIcon(s.icon, 40), s.name, `启动项 · ${scope} · ${s.publisher}`, `${startupStatusHtml(s.status)}<span class="badge ${s.level >= 3 ? 'danger' : s.level === 2 ? 'warning' : ''}">启动影响：${esc(s.impact)}</span>${needsAdmin ? `<span class="badge">${icon('shield', 11)}需管理员权限</span>` : ''}`)}
      <div class="sheet-actions">
        <button class="btn danger-soft sm" data-startup-action="disable" ${enabled ? '' : 'disabled'}>${icon('square', 13)}禁用</button>
        <button class="btn sm" data-startup-action="enable" ${enabled ? 'disabled' : ''}>${icon('play', 13)}启用</button>
        <button class="btn ghost sm" data-startup-action="loc">${icon('folder', 13)}打开文件位置</button>
      </div>
      <div class="sheet-body">
        <section>
          <div class="sec-title"><span>概览</span><span class="sec-note">启动项管理器（模拟）</span></div>
          <div class="kv"><span class="kv-k">名称</span><div class="kv-v">${esc(s.name)}</div></div>
          <div class="kv"><span class="kv-k">发布者</span><div class="kv-v">${esc(s.publisher)}</div></div>
          <div class="kv"><span class="kv-k">状态</span><div class="kv-v">${startupStatusHtml(s.status)}</div></div>
          <div class="kv"><span class="kv-k">启动影响</span><div class="kv-v">${impactHtml(s.level, s.impact)}</div></div>
          <div class="kv"><span class="kv-k">位置</span><div class="kv-v">${esc(scope)}</div></div>
          <div class="kv"><span class="kv-k">启动类型</span><div class="kv-v">${esc(s.type)}</div></div>
          <div class="kv"><span class="kv-k">注册表 / 路径</span><div class="kv-v mono">${esc(s.location)}${copyBtn(s.location)}</div></div>
          <div class="kv"><span class="kv-k">所需权限</span><div class="kv-v">${needsAdmin ? `<span class="badge">${icon('shield', 11)}管理员权限（按次 UAC）</span>` : '标准权限'}</div></div>
        </section>
        <section>
          <div class="sec-title"><span>命令</span></div>
          <div class="code-block">${esc(s.cmd)}${copyBtn(s.cmd)}</div>
          <div class="kv" style="margin-top:8px"><span class="kv-k">可执行文件</span><div class="kv-v mono">${esc(s.path)}${copyBtn(s.path)}</div></div>
        </section>
        <div class="sheet-footnote">${icon('info', 12)}<span>禁用后下次启动不再自动运行，可随时重新启用；修改“所有用户”的启动项需要管理员权限，实际版本会按次请求 UAC。原型不写入注册表或启动文件夹。</span></div>
      </div>`;
  }
  function connStateHtml(stateName) {
    if (stateName === '已建立') return `<span class="st run"><span class="st-dot"></span>已建立</span>`;
    if (stateName === '监听') return `<span class="st listen">监听</span>`;
    if (stateName === '时间等待') return `<span class="st timewait">时间等待</span>`;
    return `<span class="na">—</span>`;
  }
  function splitAddr(addr) {
    if (!addr || addr === '*:*') return { host: '*', port: '*' };
    const i = addr.lastIndexOf(':');
    if (i < 0) return { host: addr, port: '—' };
    return { host: addr.slice(0, i), port: addr.slice(i + 1) };
  }
  function renderConnectionSheet() {
    const c = connById(state.detailId);
    if (!c) { if (state.sheet === 'detail') closeSheet(); return; }
    const l = splitAddr(c.local), r = splitAddr(c.remote);
    const canDisconnect = connCanDisconnect(c);
    $('#detailSheet').innerHTML = `
      ${sheetHeadHtml(appIcon(c.icon || 'generic', 40), c.process, `PID ${c.pid} · ${c.proto} ${c.ver}`, `${connStateHtml(c.state)}<span class="badge">${c.proto} · ${c.ver}</span>`)}
      <div class="sheet-actions">
        <button class="btn danger-soft sm" data-conn-action="close" ${canDisconnect ? '' : `disabled title="仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开"`}>${icon('x', 13)}断开连接</button>
        <button class="btn sm" data-conn-action="goto">${icon('apps', 13)}转到进程</button>
        <button class="btn ghost sm" data-conn-action="copy-remote" ${c.remote === '*:*' ? 'disabled title="该连接没有远端地址"' : ''}>${icon('copy', 13)}复制远端地址</button>
      </div>
      <div class="sheet-body">
        <section>
          <div class="sec-title"><span>连接</span><span class="sec-note">ETW / 系统表（模拟）</span></div>
          <div class="kv"><span class="kv-k">进程</span><div class="kv-v">${appIcon(c.icon || 'generic', 16)} ${esc(c.process)}</div></div>
          <div class="kv"><span class="kv-k">PID</span><div class="kv-v">${c.pid}</div></div>
          <div class="kv"><span class="kv-k">协议</span><div class="kv-v"><span class="pill ${c.proto.toLowerCase()}">${c.proto}</span> <span class="pill v ${c.ver === 'IPv6' ? 'v6' : ''}">${c.ver === 'IPv6' ? 'IPv6 · v6' : esc(c.ver)}</span></div></div>
          <div class="kv"><span class="kv-k">本地地址</span><div class="kv-v mono">${esc(l.host)} · 端口 ${esc(l.port)}${copyBtn(c.local)}</div></div>
          <div class="kv"><span class="kv-k">远端地址</span><div class="kv-v mono">${esc(r.host)} · 端口 ${esc(r.port)}${c.remote !== '*:*' ? copyBtn(c.remote) : ''}</div></div>
          <div class="kv"><span class="kv-k">状态</span><div class="kv-v">${connStateHtml(c.state)}</div></div>
        </section>
        <section>
          <div class="sec-title"><span>流量与时长</span></div>
          <div class="detail-grid">
            <div class="detail-stat"><span class="ds-label">接收</span><span class="ds-val">${esc(c.recv)}</span><span class="ds-sub">自连接建立以来</span></div>
            <div class="detail-stat"><span class="ds-label">发送</span><span class="ds-val">${esc(c.sent)}</span><span class="ds-sub">自连接建立以来</span></div>
            <div class="detail-stat"><span class="ds-label">连接时长</span><span class="ds-val">${esc(c.age)}</span><span class="ds-sub">当前连接</span></div>
            <div class="detail-stat"><span class="ds-label">进程路径</span><span class="ds-val" style="font-size:11.5px;font-weight:500" title="${escAttr(c.path)}">${esc(c.path.split('\\').pop() || c.path)}</span><span class="ds-sub">${esc(c.path)}</span></div>
          </div>
        </section>
        <div class="sheet-footnote">${icon('info', 12)}<span>仅 IPv4 TCP 连接可强制断开（确认后执行）；IPv6 与 UDP 不提供强制断开并说明原因；UDP 无连接状态显示为 —。破坏性操作不自动重试。</span></div>
      </div>`;
  }

  // ------------------------------------------------------------------------
  // 10. 性能页渲染
  // ------------------------------------------------------------------------
  function sparkSvg(values, color, opts = {}) {
    const w = opts.viewW || 100, h = opts.viewH || 32;
    const vals = values && values.length ? values : [0, 0];
    let lo, hi;
    if (opts.auto === false) { lo = 0; hi = opts.max || 100; }
    else {
      lo = Math.min(...vals); hi = Math.max(...vals);
      if (hi - lo < 0.001) hi = lo + 1;
    }
    const pad = 1.5;
    const pts = vals.map((v, i) => {
      const x = (i / (vals.length - 1)) * w;
      const y = h - pad - ((clamp(v, lo, hi) - lo) / (hi - lo)) * (h - pad * 2);
      return `${x.toFixed(1)},${y.toFixed(1)}`;
    }).join(' ');
    const gradId = `sg${++sparkSeq}`;
    const cls = opts.cls ? `spark ${opts.cls}` : 'spark';
    return `<svg class="${cls}" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" aria-hidden="true"><defs><linearGradient id="${gradId}" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stop-color="${color}" stop-opacity=".22"/><stop offset="100%" stop-color="${color}" stop-opacity="0"/></linearGradient></defs><polygon points="0,${h} ${pts} ${w},${h}" fill="url(#${gradId})"/><polyline points="${pts}" fill="none" stroke="${color}" stroke-width="1.6" stroke-linejoin="round" stroke-linecap="round" vector-effect="non-scaling-stroke"/></svg>`;
  }

  function resourceItems() {
    const io = netIO();
    const cpu = { id: 'cpu', name: 'CPU', icon: 'cpu', color: CHART.cpu, value: `${totals.cpu.toFixed(1)}%`, sub: '7840HS · 3.84 GHz', hist: HIST.cpu };
    const mem = { id: 'mem', name: '内存', icon: 'memory', color: CHART.mem, value: `${totals.memPct.toFixed(1)}%`, sub: `${fmtMemGB(totals.memMB)} / 16.0 GB · DDR5`, hist: HIST.mem };
    const disk = { id: 'disk', name: '磁盘 0 (C: D:)', icon: 'disk', color: CHART.disk, value: `${perfState.diskActivity.toFixed(1)}%`, sub: 'NVMe SSD · 44 °C', hist: HIST.diskActivity };
    const net = { id: 'net', name: '网络', icon: 'network', color: CHART.netTx, value: formatRate(totals.net), sub: `↓ ${io.recv.toFixed(1)} · ↑ ${io.send.toFixed(1)} Mbps`, hist: HIST.netRecv };
    const gpu = { id: 'gpu', name: 'GPU 0', icon: 'gpu', color: CHART.gpu, value: `${totals.gpu.toFixed(1)}%`, sub: 'RTX 4060 · 52 °C', hist: HIST.gpu };
    const gpu1 = { id: 'gpu1', name: 'GPU 1', icon: 'gpu', color: CHART.gpu2, value: `${perfState.gpu1.toFixed(1)}%`, sub: 'Radeon 780M · 46 °C', hist: HIST.gpu1 };
    const battery = { id: 'battery', name: '电池', icon: 'battery', color: CHART.battery, value: `${perfState.batteryPct.toFixed(0)}%`, sub: `L23M4PG1 · ${perfState.batteryPower.toFixed(1)} W`, hist: HIST.battery };
    return [cpu, mem, disk, net, gpu, gpu1, battery];
  }

  function renderResList() {
    const items = resourceItems();
    $('#resList').innerHTML = items.map((it) => `
      <button class="res-item ${it.id === perfState.resource ? 'active' : ''}" data-res="${it.id}" style="--res-color:${it.color};--res-soft:${hexToRgba(it.color, 0.13)}" aria-pressed="${it.id === perfState.resource}">
        <span class="res-ico">${icon(it.icon, 15)}</span>
        <span class="res-text"><span class="res-name">${it.name}</span><span class="res-sub" id="res-sub-${it.id}">${esc(it.sub)}</span></span>
        <span class="res-right"><span class="res-val" id="res-val-${it.id}">${esc(it.value)}</span><span class="res-spark" id="res-spark-${it.id}">${sparkSvg(it.hist, it.color, { viewW: 64, viewH: 20 })}</span></span>
      </button>`).join('');
    $('#resCount').textContent = `${items.length} 项`;
  }

  function updateSidebar() {
    for (const it of resourceItems()) {
      const val = $(`#res-val-${it.id}`); if (val) val.textContent = it.value;
      const sub = $(`#res-sub-${it.id}`); if (sub) sub.textContent = it.sub;
      const sp = $(`#res-spark-${it.id}`); if (sp) sp.innerHTML = sparkSvg(it.hist, it.color, { viewW: 64, viewH: 20 });
    }
  }

  function coresHtml() {
    return coreNow.map((v, i) => `<div class="core"><div class="core-top"><span>CPU ${i}</span><b>${v.toFixed(0)}%</b></div>${sparkSvg(HIST.cores[i], CHART.cpu, { viewW: 120, viewH: 36, auto: true, cls: 'core-chart' })}</div>`).join('');
  }

  function numaHtml() {
    const n0 = avg(coreNow.slice(0, 8)), n1 = avg(coreNow.slice(8));
    const card = (idx, val, range) => `<div class="numa-card"><div class="numa-head"><span class="numa-title">NUMA 节点 ${idx}</span><span class="numa-val">${val.toFixed(1)}%</span></div><div class="numa-sub">8 个逻辑处理器 · CPU ${range}</div><div class="numa-host" id="numa${idx}Chart"></div></div>`;
    return card(0, n0, '0–7') + card(1, n1, '8–15');
  }

  function cpuStats() {
    return [
      ['利用率', `${totals.cpu.toFixed(1)}%`], ['速度', '3.84 GHz'], ['基准速度', '3.80 GHz'],
      ['进程', totals.procs.toLocaleString('en-US')], ['线程', '3,124'], ['句柄', '118,402'],
      ['正常运行时间', '2:14:36:08'], ['插槽', '1'], ['内核', '8'], ['逻辑处理器', '16'],
      ['虚拟化', '已启用'], ['NUMA 节点', '2'], ['L1 缓存', '512 KB'], ['L2 缓存', '8 MB'], ['L3 缓存', '16 MB'],
    ];
  }
  function memStats() {
    const used = totals.memMB / 1024;
    const avail = Math.max(0, 16 - used - 0.5);
    return [
      ['使用中（已压缩）', `${used.toFixed(1)} GB (0.7 GB)`], ['可用', `${avail.toFixed(1)} GB`],
      ['已提交', '9.8 / 24.0 GB'], ['已缓存', '2.1 GB'], ['分页缓冲池', '412 MB'], ['非分页缓冲池', '286 MB'],
      ['速度', '5600 MT/s'], ['类型', 'DDR5'], ['已用插槽', '2 / 2'], ['外形规格', 'SODIMM'], ['为硬件保留', '512 MB'],
    ];
  }
  function diskStats() {
    const io = diskIO();
    return [
      ['活动时间', `${perfState.diskActivity.toFixed(1)}%`], ['平均响应时间', '2.4 ms'], ['读取速度', `${io.read.toFixed(1)} MB/s`],
      ['写入速度', `${io.write.toFixed(1)} MB/s`], ['温度', '44 °C'], ['容量', '953.9 GB'], ['已格式化', '931.5 GB'],
      ['卷', 'C: D:'], ['系统磁盘', '是'], ['页面文件', '是'], ['类型', 'NVMe SSD'], ['警告温度', '80 °C'],
    ];
  }
  function netStats() {
    const io = netIO();
    return [
      ['接收', formatRate(io.recv)], ['发送', formatRate(io.send)], ['适配器', 'Intel Wi-Fi 6E AX211'],
      ['连接类型', 'Wi-Fi 6E (802.11ax)'], ['链路速度', '2.4 Gbps'], ['IPv4', '192.168.1.42'],
      ['IPv6', 'fe80::a1b2:c3d4:e5f6:7a8b'], ['物理地址', '00-1A-2B-3C-4D-5E'], ['DNS 名称', 'DESKTOP-DEMO01'], ['MTU', '1500'],
    ];
  }
  function gpuStats() {
    return [
      ['利用率', `${totals.gpu.toFixed(1)}%`], ['GPU 温度', '52 °C'], ['专用 GPU 内存', '6.2 GB'], ['共享 GPU 内存', '1.4 GB'],
      ['GPU 内存总计', '7.6 GB'], ['核心频率', '1,207 MHz'], ['显存频率', '9,001 MHz'], ['驱动程序版本', '560.94'],
      ['驱动程序日期', '2024-08-20'], ['DirectX 版本', '12 (FL 12.1)'], ['物理位置', 'PCI 总线 1、设备 0、功能 0'],
      ['引擎数量', '4'], ['最高温度', '89 °C'], ['硬件保留', '128 MB'],
    ];
  }
  function gpu1Stats() {
    return [
      ['利用率', `${perfState.gpu1.toFixed(1)}%`], ['GPU 温度', '46 °C'], ['共享 GPU 内存', '1.6 GB'], ['GPU 内存总计', '1.6 GB'],
      ['核心频率', '800 MHz'], ['显存频率', '1,200 MHz'], ['驱动程序版本', '31.0.12027.9001'], ['驱动程序日期', '2024-06-18'],
      ['DirectX 版本', '12 (FL 12.1)'], ['物理位置', 'PCI 总线 5、设备 0、功能 0'], ['引擎数量', '3'], ['硬件保留', '128 MB'],
    ];
  }
  function batteryStats() {
    return [
      ['电量', `${perfState.batteryPct.toFixed(0)}%`], ['状态', '使用中（放电）'], ['放电功率', `${perfState.batteryPower.toFixed(1)} W`],
      ['电压', '15.6 V'], ['健康度', '93.7%'], ['循环次数', '142'], ['剩余时间', '4 小时 12 分'],
      ['当前容量', '48.9 Wh'], ['完全充电容量', '56.2 Wh'], ['设计容量', '60.0 Wh'], ['化学成分', '锂聚合物'],
      ['制造商', 'LGC'], ['型号', 'L23M4PG1'], ['电源计划', '平衡'],
    ];
  }
  function perfStatsRows(res) {
    return { cpu: cpuStats, mem: memStats, disk: diskStats, net: netStats, gpu: gpuStats, gpu1: gpu1Stats, battery: batteryStats }[res]();
  }
  function perfSourceText(res) {
    return {
      cpu: '数据来源：PDH · Processor Information', mem: '数据来源：PDH · Memory', disk: '数据来源：PDH · PhysicalDisk / NVMe 健康日志',
      net: '数据来源：ETW · Microsoft-Windows-Kernel-Network', gpu: '数据来源：PDH · GPU Engine / D3DKMT',
      gpu1: '数据来源：PDH · GPU Engine / D3DKMT', battery: '数据来源：Battery Class API · IOCTL_BATTERY_QUERY_INFORMATION',
    }[res];
  }
  function statRowsHtml(rows) {
    return rows.map(([k, v]) => `<div class="stat-row"><span class="sr-label">${esc(k)}</span><span class="sr-val" title="${escAttr(v)}">${esc(v)}</span></div>`).join('');
  }

  function memExtrasHtml() {
    const used = totals.memMB / 1024, compressed = 0.7, reserved = 0.5;
    const usedPlain = Math.max(0, used - compressed);
    const avail = Math.max(0, 16 - used - reserved);
    const pct = (gb) => Math.max(0, (gb / 16) * 100);
    return `<div class="extra-head"><span>内存组合</span><span class="muted">共 16.0 GB</span></div>
      <div class="comp-bar" role="img" aria-label="内存组合：使用中 ${used.toFixed(1)} GB，可用 ${avail.toFixed(1)} GB">
        <span style="width:${pct(usedPlain)}%;background:var(--chart-mem)"></span>
        <span style="width:${pct(compressed)}%;background:#6d28d9"></span>
        <span style="width:${pct(reserved)}%;background:var(--muted-2);opacity:.45"></span>
        <span style="flex:1;background:var(--panel-3)"></span>
      </div>
      <div class="comp-legend">
        <span class="legend-item"><span class="legend-dot" style="background:var(--chart-mem)"></span>使用中 <b>${usedPlain.toFixed(1)} GB</b></span>
        <span class="legend-item"><span class="legend-dot" style="background:#6d28d9"></span>已压缩 <b>${compressed.toFixed(1)} GB</b></span>
        <span class="legend-item"><span class="legend-dot" style="background:var(--muted-2);opacity:.5"></span>硬件保留 <b>${reserved.toFixed(1)} GB</b></span>
        <span class="legend-item"><span class="legend-dot" style="background:var(--panel-3);border:1px solid var(--border)"></span>可用 <b>${avail.toFixed(1)} GB</b></span>
      </div>`;
  }
  function diskExtrasHtml() {
    const io = diskIO();
    return `<div class="extra-head"><span>磁盘传输速率</span><span class="legend">
        <span class="legend-item"><span class="legend-dot" style="background:${CHART.disk}"></span>读取 <b>${io.read.toFixed(1)} MB/s</b></span>
        <span class="legend-item"><span class="legend-dot" style="background:${CHART.netTx}"></span>写入 <b>${io.write.toFixed(1)} MB/s</b></span>
      </span></div>
      <div class="subchart-host" id="subChart"></div>`;
  }
  function gpuExtrasHtml() {
    const ded = 6.2, dedTotal = 8.0, shared = 1.4, sharedTotal = 7.9;
    const engines = [['3D', 71.2], ['Compute', 69.8], ['Copy', 2.4], ['Video Decode', 0.6]];
    return `<div class="extra-head"><span>GPU 引擎与内存</span><span class="muted">温度 52 °C</span></div>
      <div class="engine-chips">${engines.map(([n, v]) => `<span class="engine-chip"><i></i>${n} <b>${v.toFixed(1)}%</b></span>`).join('')}</div>
      <div class="mem-bar-row"><div class="mem-bar-top"><span>专用 GPU 内存</span><b>${ded.toFixed(1)} / ${dedTotal.toFixed(1)} GB</b></div><div class="mem-bar"><span style="width:${(ded / dedTotal) * 100}%"></span></div></div>
      <div class="mem-bar-row"><div class="mem-bar-top"><span>共享 GPU 内存</span><b>${shared.toFixed(1)} / ${sharedTotal.toFixed(1)} GB</b></div><div class="mem-bar shared"><span style="width:${(shared / sharedTotal) * 100}%"></span></div></div>`;
  }
  function gpu1ExtrasHtml() {
    const shared = 1.6, sharedTotal = 7.9;
    const engines = [['3D', 0.8], ['Video Decode', 0.2], ['Copy', 0.1]];
    return `<div class="extra-head"><span>GPU 引擎与共享内存</span><span class="muted">温度 46 °C</span></div>
      <div class="engine-chips">${engines.map(([n, v]) => `<span class="engine-chip"><i></i>${n} <b>${v.toFixed(1)}%</b></span>`).join('')}</div>
      <div class="mem-bar-row"><div class="mem-bar-top"><span>共享系统内存（UMA）</span><b>${shared.toFixed(1)} / ${sharedTotal.toFixed(1)} GB</b></div><div class="mem-bar shared"><span style="width:${(shared / sharedTotal) * 100}%"></span></div></div>
      <div class="mem-bar-row"><div class="mem-bar-top"><span>专用 GPU 内存</span><b>无（集成显卡）</b></div></div>`;
  }
  function batteryExtrasHtml() {
    const p = perfState.batteryPower;
    return `<div class="extra-head"><span>放电功率</span><span class="legend"><span class="legend-item"><span class="legend-dot" style="background:${CHART.netTx}"></span>当前 <b>${p.toFixed(1)} W</b></span></span></div>
      <div class="subchart-host" id="subChart"></div>`;
  }
  function chartHeadHtml(label, bigInner, right = '') {
    return `<div class="chart-card-head"><div><div class="metric-label">${label}</div><div class="metric-big" data-live="big">${bigInner}</div></div>${right}</div>`;
  }
  function cpuModeSegHtml() {
    const opts = [['overall', '总体'], ['logic', '逻辑处理器'], ['numa', 'NUMA']];
    return `<div class="seg small" role="group" aria-label="CPU 图形模式">${opts.map(([k, l]) => `<button class="${perfState.cpuMode === k ? 'active' : ''}" data-cpumode="${k}">${l}</button>`).join('')}</div>`;
  }
  function currentBigText(res) {
    return { cpu: `${totals.cpu.toFixed(1)}%`, mem: `${fmtMemGB(totals.memMB)} GB`, disk: `${perfState.diskActivity.toFixed(1)}%`, net: formatRate(totals.net), gpu: `${totals.gpu.toFixed(1)}%`, gpu1: `${perfState.gpu1.toFixed(1)}%`, battery: `${perfState.batteryPct.toFixed(0)}%` }[res] || '';
  }
  function bigInnerFor(res) {
    if (res === 'cpu') return `${totals.cpu.toFixed(1)}%`;
    if (res === 'mem') return `${fmtMemGB(totals.memMB)}<small>GB</small>`;
    if (res === 'disk') return `${perfState.diskActivity.toFixed(1)}%`;
    if (res === 'net') return `${totals.net.toFixed(1)}<small>Mbps</small>`;
    if (res === 'gpu') return `${totals.gpu.toFixed(1)}%`;
    if (res === 'gpu1') return `${perfState.gpu1.toFixed(1)}%`;
    return `${perfState.batteryPct.toFixed(0)}%`;
  }
  function extrasHtmlFor(res) {
    if (res === 'mem') return memExtrasHtml();
    if (res === 'disk') return diskExtrasHtml();
    if (res === 'gpu') return gpuExtrasHtml();
    if (res === 'gpu1') return gpu1ExtrasHtml();
    if (res === 'battery') return batteryExtrasHtml();
    return '';
  }

  // ---- 性能页「详情」视图（统一 WinTask 视觉的二级信息层） ----
  function detailKv(k, v, opts = {}) {
    const val = opts.mono ? `<span class="mono">${esc(v)}</span>` : esc(v);
    return `<div class="kv"><span class="kv-k">${esc(k)}</span><div class="kv-v">${val}${opts.copy ? copyBtn(v) : ''}</div></div>`;
  }
  function detailCard(title, sub, body, actions = '') {
    return `<section class="card detail-card"><div class="detail-card-head"><div><div class="detail-card-title">${title}</div>${sub ? `<div class="detail-card-sub">${sub}</div>` : ''}</div>${actions ? `<div class="detail-card-actions">${actions}</div>` : ''}</div>${body}</section>`;
  }
  function cpuDetailHtml() {
    const inst = ['SSE', 'SSE2', 'SSE3', 'SSSE3', 'SSE4.1', 'SSE4.2', 'AVX', 'AVX2', 'FMA3', 'AES', 'F16C', 'BMI1', 'BMI2', 'MOVBE', 'POPCNT', 'SHA', 'AVX-512F', 'AVX-512DQ', 'AVX-512CD', 'AVX-512BW', 'AVX-512VL', 'AVX-512VNNI', 'AVX-512BF16', 'VAES', 'VPCLMULQDQ'];
    const card1 = detailCard('处理器信息', 'CPUID / 系统固件 · 模拟数据', `<div class="detail-kv">
      ${detailKv('厂商', 'AuthenticAMD')}${detailKv('家族 / 型号 / 步进', '0x19 / 0x74 / 1')}
      ${detailKv('架构', 'Zen 4 (Phoenix)')}${detailKv('核心 / 逻辑处理器', '8 / 16')}
      ${detailKv('基准 / 当前速度', '3.80 GHz / 3.84 GHz')}${detailKv('插槽', '1')}
      ${detailKv('虚拟化', '已启用')}${detailKv('NUMA 节点', '2')}
      ${detailKv('L1 / L2 / L3 缓存', '512 KB / 8 MB / 16 MB')}${detailKv('温度来源', '不可用（不启用内核传感器）')}
      </div><div class="inst-chips"><span class="inst-label">指令集</span>${inst.map((x) => `<span class="inst-chip">${x}</span>`).join('')}</div>`);
    const card2 = detailCard('空闲状态', 'Windows 处理器空闲状态 · C1 2.1% · C2 88.4% · C3 0.0%', `<div class="detail-grid cols-3">${[['C1', '2.1%', '浅度空闲'], ['C2', '88.4%', '核心停钟'], ['C3', '0.0%', '深度睡眠']].map(([n, v, d]) => `<div class="detail-stat"><span class="ds-label">${n}</span><span class="ds-val">${v}</span><span class="ds-sub">${d}</span></div>`).join('')}</div><div class="detail-note" style="margin-top:10px">${icon('info', 13)}<span>CPU 温度与封装功耗需要内核传感器（可选内核驱动方案 / 驱动）。WinTask 0.1.0–0.3.0 明确不启用内核传感器，因此温度显示为“不可用”，不伪造读数。</span></div>`);
    return card1 + card2;
  }
  function memDetailHtml() {
    const used = totals.memMB / 1024;
    const avail = Math.max(0, 16 - used - 0.5);
    const slots = [['容量', '8.0 GB', '8.0 GB'], ['已配置速率', '5600 MT/s', '5600 MT/s'], ['最高支持速率', '5600 MT/s', '5600 MT/s'], ['Rank 数', '1', '1'], ['数据 / 总位宽', '64 / 64 bit', '64 / 64 bit'], ['配置电压', '1.1 V', '1.1 V'], ['型号', 'Samsung M425R1GB4BB0-CQKOL', 'Samsung M425R1GB4BB0-CQKOL'], ['序列号', '••••••••', '••••••••']];
    const slotTable = `<div class="info-table"><div class="it-row head"><span>名称</span><span>插槽 1</span><span>插槽 2</span></div>${slots.map(([k, a, b]) => `<div class="it-row"><span class="it-k">${k}</span><span class="it-v">${a}</span><span class="it-v">${b}</span></div>`).join('')}</div>`;
    const note = `<div class="detail-note">${icon('info', 13)}<span>内存时序与温度需要内核传感器；WinTask 0.1.0–0.3.0 不启用内核传感器，相关字段显示为 —，其余容量 / 速率来自 SMBIOS（原型为模拟值）。</span></div>`;
    const stats = `<div class="detail-grid cols-3">${[['使用中', `${used.toFixed(1)} GB`, '含已压缩 0.7 GB'], ['可用', `${avail.toFixed(1)} GB`, '含备用与空闲'], ['已提交', '9.8 / 24.0 GB', '提交限制 24.0 GB'], ['已缓存', '2.1 GB', '备用内存'], ['分页缓冲池', '412 MB', '系统缓冲池'], ['非分页缓冲池', '286 MB', '常驻内核内存']].map(([l, v, s]) => `<div class="detail-stat"><span class="ds-label">${l}</span><span class="ds-val">${v}</span><span class="ds-sub">${s}</span></div>`).join('')}</div>`;
    const platform = `<div class="detail-kv" style="grid-template-columns:1fr">${detailKv('类型', 'DDR5 SODIMM')}${detailKv('已配置速度', '5600 MT/s')}${detailKv('已用插槽', '2 / 2')}${detailKv('外形规格', 'SODIMM')}${detailKv('为硬件保留', '512 MB')}</div>${note}`;
    return detailCard('内存插槽', 'SMBIOS · 2 / 2 已使用', slotTable) + `<div class="detail-grid-2">${detailCard('当前使用', 'PDH · Memory', stats)}${detailCard('平台信息', 'SMBIOS', platform)}</div>`;
  }
  function fmtSmart(n, hex, unit = '') {
    if (typeof n !== 'number') return esc(String(n));
    if (hex) return `0x${n.toString(16).toUpperCase()}`;
    return `${n.toLocaleString('en-US')}${unit}`;
  }
  function diskDetailHtml() {
    const hex = !!perfState.smartHex;
    const healthRows = [
      { label: '严重警告', value: '无', raw: 0 }, { label: '可用备用空间', value: 100, unit: '%', raw: 100 },
      { label: '可用备用空间阈值', value: 10, unit: '%', raw: 10 }, { label: '已用寿命', value: 5, unit: '%', raw: 5 },
      { label: '介质与数据完整性错误', value: 0, raw: 0 },
    ];
    const tempRows = [
      { label: '综合温度', value: 44, unit: ' °C', raw: 317 }, { label: '温度传感器 1', value: 44, unit: ' °C', raw: 317 },
      { label: '温度传感器 2', value: 53, unit: ' °C', raw: 330 }, { label: '警告温度时间', value: 0, unit: ' 分钟', raw: 0 },
      { label: '严重温度时间', value: 0, unit: ' 分钟', raw: 0 }, { label: '热管理温度 1 转换次数', value: 32, raw: 32 },
      { label: '热管理温度 2 转换次数', value: 15, raw: 15 },
    ];
    const usageRows = [
      { label: '读取数据单位', value: '38.8 TB', raw: 83252622 }, { label: '写入数据单位', value: '56.4 TB', raw: 121175415 },
      { label: '主机读取命令', value: 1877013510, raw: 1877013510 }, { label: '主机写入命令', value: 2136050840, raw: 2136050840 },
      { label: '控制器忙碌时间', value: 58392, unit: ' 分钟', raw: 58392 }, { label: '通电次数', value: 4158, raw: 4158 },
      { label: '通电时间', value: 7286, unit: ' 小时', raw: 7286 }, { label: '不安全关机次数', value: 85, raw: 85 },
      { label: '错误日志条目', value: 0, raw: 0 },
    ];
    const smartTable = (title, rows) => `<div class="smart-group"><div class="smart-group-title">${title}</div><div class="smart-row head"><span>项目</span><span>数值</span><span>原始值</span></div>${rows.map((r) => `<div class="smart-row"><span>${esc(r.label)}</span><span class="sv">${fmtSmart(r.value, hex, r.unit)}</span><span class="sr">${fmtSmart(r.raw, hex)}</span></div>`).join('')}</div>`;
    const card1 = detailCard('健康状态', '读取于 19:33:27 · NVMe 健康日志（模拟）', `<div class="health-grid">
        <div class="health-item"><div class="health-head"><span>状态</span><span>良好</span></div><div class="health-val"><span class="dot-green"></span>良好</div><div class="meter-track"><div class="meter-fill" style="width:95%"></div></div><div class="health-sub"><span>剩余寿命</span><span>95%</span></div></div>
        <div class="health-item"><div class="health-head"><span>温度</span><span>正常</span></div><div class="health-val">44 °C</div><div class="meter-track"><div class="meter-fill warm" style="width:44%"></div></div><div class="health-sub"><span>警告 80 °C · 严重 83 °C</span><span>—</span></div></div>
        <div class="health-item"><div class="health-head"><span>可用备用空间</span><span>充足</span></div><div class="health-val">100 %</div><div class="meter-track"><div class="meter-fill" style="width:100%"></div></div><div class="health-sub"><span>阈值 10%</span><span>—</span></div></div>
      </div><div class="mini-stats">${[['读取总量', '38.8 TB'], ['写入总量', '56.4 TB'], ['通电时间', '7,286 小时'], ['通电次数', '4,158'], ['不安全关机', '85'], ['介质错误', '0']].map(([k, v]) => `<div class="mini-stat"><span>${k}</span><b>${v}</b></div>`).join('')}</div>`, `<button class="icon-btn sm" data-disk-refresh title="刷新健康数据" aria-label="刷新健康数据">${icon('refresh', 14)}</button>`);
    const card2 = detailCard('设备信息', 'Storage IOCTL / NVMe Identify', `<div class="detail-kv">${detailKv('型号', 'SK hynix PC801 NVMe 1 TB')}${detailKv('固件版本', '41010C20')}${detailKv('容量', '953.9 GB (1,024,209,543,168 字节)')}${detailKv('卷', 'C: D:')}${detailKv('接口 / 传输模式', 'NVMe · PCIe 4.0 x4')}${detailKv('标准', 'NVMe 1.4')}${detailKv('扇区大小', '逻辑 512 B · 物理 4 KB')}${detailKv('序列号', '••••••••（隐私脱敏）')}</div><div class="inst-chips"><span class="inst-label">支持的功能</span><span class="inst-chip">SMART</span><span class="inst-chip">TRIM</span><span class="inst-chip">易失性写入缓存</span></div>`);
    const card3 = detailCard('SMART 属性', 'NVMe 健康日志 · 十进制 / 十六进制', `<div class="smart-grid"><div>${smartTable('健康', healthRows)}${smartTable('使用情况', usageRows)}</div><div>${smartTable('温度', tempRows)}</div></div>`, `<div class="seg small" role="group" aria-label="数值进制"><button class="${!hex ? 'active' : ''}" data-smart-base="dec">十进制</button><button class="${hex ? 'active' : ''}" data-smart-base="hex">十六进制</button></div>`);
    return card1 + card2 + card3;
  }
  function netDetailHtml() {
    const io = netIO();
    const info = `<div class="detail-kv">${detailKv('名称', 'Intel Wi-Fi 6E AX211')}${detailKv('连接类型', 'Wi-Fi 6E (802.11ax)')}${detailKv('链路速度', '2.4 Gbps (2,400 Mbps)')}${detailKv('IPv4 地址', '192.168.1.42', { copy: true, mono: true })}${detailKv('IPv6 地址', 'fe80::a1b2:c3d4:e5f6:7a8b', { copy: true, mono: true })}${detailKv('物理地址', '00-1A-2B-3C-4D-5E', { mono: true })}${detailKv('DNS 名称', 'DESKTOP-DEMO01')}${detailKv('MTU', '1500')}${detailKv('驱动版本', '22.250.1.2')}${detailKv('驱动日期', '2024-07-16')}</div>`;
    const stats = `<div class="detail-grid cols-3">${[['当前接收', formatRate(io.recv), '↓ 实时'], ['当前发送', formatRate(io.send), '↑ 实时'], ['链路利用率', `${(totals.net / 2400 * 100).toFixed(2)}%`, '相对 2.4 Gbps'], ['接收峰值', '5.7 Mbps', '最近 24 小时'], ['发送峰值', '2.4 Mbps', '最近 24 小时'], ['本次会话', '收 1.84 GB · 发 412 MB', '累计流量']].map(([l, v, s]) => `<div class="detail-stat"><span class="ds-label">${l}</span><span class="ds-val">${v}</span><span class="ds-sub">${s}</span></div>`).join('')}</div><div class="detail-note" style="margin-top:10px">${icon('info', 13)}<span>每进程网络来自 ETW 按 PID 归属；无法归属或权限不足时显示 —，不伪造 0。</span></div>`;
    return detailCard('适配器信息', 'GetAdaptersAddresses / IP Helper · 模拟数据', info) + detailCard('流量统计', '当前值来自 60 秒实时采样，累计值为本次会话（模拟）', stats);
  }
  function gpuDetailHtml(r) {
    const is1 = r === 'gpu1';
    const model = is1 ? 'AMD Radeon 780M Graphics' : 'NVIDIA GeForce RTX 4060 Laptop GPU';
    const vendor = is1 ? 'AMD' : 'NVIDIA';
    const arch = is1 ? 'RDNA 3 (Phoenix)' : 'Ada Lovelace';
    const vram = is1 ? '共享系统内存（UMA）' : '8 GB GDDR6';
    const engines = is1 ? [['3D', 0.8, '图形渲染'], ['Video Decode', 0.2, '硬件解码'], ['Copy', 0.1, '显存拷贝']] : [['3D', 71.2, '图形渲染'], ['Compute', 69.8, '计算 / CUDA'], ['Copy', 2.4, '显存拷贝'], ['Video Decode', 0.6, '硬件解码']];
    const info = `<div class="detail-kv" style="grid-template-columns:1fr">
      ${detailKv('型号', model)}${detailKv('厂商', vendor)}${detailKv('架构', arch)}${detailKv('显存', vram)}
      ${detailKv('驱动版本', is1 ? '31.0.12027.9001' : '560.94')}${detailKv('驱动日期', is1 ? '2024-06-18' : '2024-08-20')}
      ${detailKv('DirectX 版本', '12 (FL 12.1)')}${detailKv('物理位置', is1 ? 'PCI 总线 5、设备 0、功能 0' : 'PCI 总线 1、设备 0、功能 0')}
      ${detailKv('核心 / 显存频率', is1 ? '800 MHz / 1,200 MHz' : '1,207 MHz / 9,001 MHz')}${detailKv('功耗来源', '不集成厂商 SDK · 不读取实测瓦数')}
      ${detailKv('功耗上限', is1 ? '—（共享）' : '94 W')}${detailKv('最高温度 / 峰值频率', is1 ? '— / 2,200 MHz' : '89 °C / 2,460 MHz')}${detailKv('硬件保留', '128 MB')}
      </div>`;
    const engineTable = `<div class="info-table"><div class="it-row head"><span>引擎</span><span>利用率</span><span>说明</span></div>${engines.map(([n, v, d]) => `<div class="it-row"><span class="it-k">${n}</span><span class="it-v">${v.toFixed(1)}%</span><span class="it-v">${d}</span></div>`).join('')}</div><div class="detail-note" style="margin-top:10px">${icon('info', 13)}<span>GPU 温度来自标准图形 API；实测功耗需要厂商 SDK（NVML / ADLX），不在 WinTask 0.1.0–0.3.0 依赖白名单内，因此显示为不可用，不伪造瓦数。</span></div>`;
    return `<div class="detail-grid-2">${detailCard('GPU 信息', 'D3DKMT / PDH · 模拟数据', info)}${detailCard('引擎利用率', '当前采样 · 1 秒刷新', engineTable)}</div>`;
  }
  function batteryDetailHtml() {
    const info = `<div class="detail-kv">
      ${detailKv('制造商', 'LGC')}${detailKv('型号', 'L23M4PG1')}${detailKv('序列号', '1380')}${detailKv('化学成分', '锂聚合物')}
      ${detailKv('状态', '使用中（放电）')}${detailKv('当前电量', `${perfState.batteryPct.toFixed(0)}%`)}${detailKv('放电功率', `${perfState.batteryPower.toFixed(1)} W`)}${detailKv('电压', '15.6 V')}
      ${detailKv('设计容量', '60.0 Wh')}${detailKv('完全充电容量', '56.2 Wh')}${detailKv('当前容量', '48.9 Wh')}${detailKv('健康度', '93.7%')}
      ${detailKv('循环次数', '142')}${detailKv('预计剩余时间', '4 小时 12 分')}${detailKv('电源计划', '平衡')}${detailKv('设备路径', 'ACPI\\PNP0C0A\\1')}
      </div><div class="detail-note" style="margin-top:10px">${icon('info', 13)}<span>电池数据来自标准 Battery Class API（放电功率由电压 × 电流计算并标注为估算）；不可用字段显示为 —。不同固件对循环次数与容量上报可能不完整。</span></div>`;
    return detailCard('电池信息', 'Battery Class API · 模拟数据', info);
  }
  function perfDetailHtml(r) {
    if (r === 'cpu') return cpuDetailHtml();
    if (r === 'mem') return memDetailHtml();
    if (r === 'disk') return diskDetailHtml();
    if (r === 'net') return netDetailHtml();
    if (r === 'gpu' || r === 'gpu1') return gpuDetailHtml(r);
    return batteryDetailHtml();
  }

  function perfMainHtml() {
    const r = perfState.resource;
    let title, sub, cardInner, label;
    if (r === 'cpu') {
      title = 'CPU'; sub = 'AMD Ryzen 7 7840HS @ 3.80 GHz · 8 核 16 线程'; label = '% 利用率';
      const seg = cpuModeSegHtml();
      if (perfState.cpuMode === 'overall') {
        cardInner = `${chartHeadHtml(label, bigInnerFor(r), seg)}<div class="chart-host" id="mainChart"></div>
          <div class="cores-block"><div class="cores-head"><span>逻辑处理器</span><span class="muted">16 个 · 60 秒窗口</span></div><div class="cores-grid" id="coresGrid">${coresHtml()}</div></div>`;
      } else if (perfState.cpuMode === 'logic') {
        cardInner = `${chartHeadHtml(label, bigInnerFor(r), seg)}<div class="cores-block expanded"><div class="cores-head"><span>逻辑处理器</span><span class="muted">16 个 · 60 秒窗口</span></div><div class="cores-grid" id="coresGrid">${coresHtml()}</div></div>`;
      } else {
        cardInner = `${chartHeadHtml(label, bigInnerFor(r), seg)}<div class="numa-grid" id="numaGrid">${numaHtml()}</div>`;
      }
    } else if (r === 'mem') {
      title = '内存'; sub = '16.0 GB DDR5-5600 · 2 / 2 插槽'; label = '使用中 / 16.0 GB';
      cardInner = `${chartHeadHtml(label, bigInnerFor(r))}<div class="chart-host" id="mainChart"></div><div class="extra-block" id="chartExtras">${memExtrasHtml()}</div>`;
    } else if (r === 'disk') {
      title = '磁盘 0 (C: D:)'; sub = 'SK hynix PC801 NVMe 1 TB · 系统磁盘 · 44 °C'; label = '活动时间';
      cardInner = `${chartHeadHtml(label, bigInnerFor(r))}<div class="chart-host" id="mainChart"></div><div class="extra-block" id="chartExtras">${diskExtrasHtml()}</div>`;
    } else if (r === 'net') {
      title = '网络'; sub = 'Wi-Fi · Intel Wi-Fi 6E AX211 · 2.4 Gbps'; label = '吞吐量 · 接收 + 发送';
      const legend = `<div class="legend"><span class="legend-item"><span class="legend-dot" style="background:${CHART.netRx}"></span>接收</span><span class="legend-item"><span class="legend-dot" style="background:${CHART.netTx}"></span>发送</span></div>`;
      cardInner = `${chartHeadHtml(label, bigInnerFor(r), legend)}<div class="chart-host" id="mainChart"></div>`;
    } else if (r === 'gpu') {
      title = 'GPU 0'; sub = 'NVIDIA GeForce RTX 4060 Laptop GPU · 8 GB'; label = '利用率';
      cardInner = `${chartHeadHtml(label, bigInnerFor(r))}<div class="chart-host" id="mainChart"></div><div class="extra-block" id="chartExtras">${gpuExtrasHtml()}</div>`;
    } else if (r === 'gpu1') {
      title = 'GPU 1'; sub = 'AMD Radeon 780M Graphics · 共享系统内存'; label = '利用率';
      cardInner = `${chartHeadHtml(label, bigInnerFor(r))}<div class="chart-host" id="mainChart"></div><div class="extra-block" id="chartExtras">${gpu1ExtrasHtml()}</div>`;
    } else {
      title = '电池'; sub = 'SMP L23M4PG1 · 4 芯锂聚合物电池 · 60 Wh 设计容量'; label = '剩余电量 · 使用中（放电）';
      cardInner = `${chartHeadHtml(label, bigInnerFor(r))}<div class="chart-host" id="mainChart"></div><div class="extra-block" id="chartExtras">${batteryExtrasHtml()}</div>`;
    }
    const tabSeg = `<div class="seg small perf-tab-seg" role="group" aria-label="性能视图"><button class="${perfState.tab === 'overview' ? 'active' : ''}" data-perftab="overview">概览</button><button class="${perfState.tab === 'detail' ? 'active' : ''}" data-perftab="detail">详情</button></div>`;
    const body = perfState.tab === 'detail'
      ? `<div class="perf-detail" id="perfDetail">${perfDetailHtml(r)}</div>`
      : `<div class="perf-grid">
          <section class="card chart-card">${cardInner}</section>
          <aside class="card stats-card">
            <div class="stats-title">统计信息</div>
            <div class="stat-rows" id="statRows">${statRowsHtml(perfStatsRows(r))}</div>
            <div class="stat-foot">${icon('info', 11)}<span>${perfSourceText(r)}</span></div>
          </aside>
        </div>`;
    return `<div class="perf-head">
        <div><div class="perf-title-line"><h2>${title}</h2>${tabSeg}</div><p>${sub}</p></div>
        <div class="perf-head-actions"><button class="btn" id="hardwareBtn2">${icon('cpu', 14)}硬件详情</button></div>
      </div>${body}`;
  }

  // 图表辅助（保持在独立函数中，避免嵌套过深）
  function niceMaxValue(v) {
    if (!(v > 0)) return 1;
    const pow = Math.pow(10, Math.floor(Math.log10(v)));
    const n = v / pow;
    const steps = [1, 1.5, 2, 3, 4, 5, 6, 8, 10];
    const step = steps.find((s) => n <= s) || 10;
    return step * pow;
  }
  function formatAxis(v, cfg) {
    if (cfg.unit === '%') return `${Math.round(v)}%`;
    if (cfg.unit === ' Mbps') return v >= 10 ? v.toFixed(0) : v.toFixed(1);
    if (cfg.unit === ' MB/s') return v.toFixed(v >= 10 ? 0 : 1);
    if (cfg.unit === ' GB') return v.toFixed(v >= 10 ? 0 : 1);
    if (cfg.unit === ' W') return v.toFixed(v >= 10 ? 0 : 1);
    return v.toFixed(1);
  }
  function formatChartValue(v, cfg) {
    if (cfg.unit === '%') return `${Number(v).toFixed(1)}%`;
    if (cfg.unit === ' Mbps') return v >= 1 ? `${Number(v).toFixed(2)} Mbps` : `${Math.round(v * 1000)} Kbps`;
    if (cfg.unit === ' MB/s') return `${Number(v).toFixed(1)} MB/s`;
    if (cfg.unit === ' GB') return `${Number(v).toFixed(2)} GB`;
    if (cfg.unit === ' W') return `${Number(v).toFixed(1)} W`;
    return Number(v).toFixed(1);
  }
  function hideChartHover(host) {
    const hover = host.querySelector('.chart-hover');
    if (hover) hover.style.display = 'none';
    const tip = host.querySelector('.chart-tip');
    if (tip) tip.style.display = 'none';
  }
  function drawLineChart(host, cfg) {
    const w = host.clientWidth, h = host.clientHeight;
    if (!w || !h || w < 24 || h < 24) return;
    const hasAxis = cfg.axis !== false;
    const pad = hasAxis ? { l: 38, r: 10, t: 8, b: 20 } : { l: 3, r: 3, t: 4, b: 4 };
    const iw = Math.max(1, w - pad.l - pad.r), ih = Math.max(1, h - pad.t - pad.b);
    const series = cfg.series;
    const n = series[0].values.length;
    let max = cfg.max;
    if (max === 'auto') {
      let mv = 0;
      for (const s of series) for (const v of s.values) if (v > mv) mv = v;
      max = niceMaxValue(mv * 1.2);
    }
    if (!(max > 0)) max = 1;
    const min = cfg.min || 0;
    const xOf = (i) => pad.l + (n <= 1 ? 0 : (i / (n - 1)) * iw);
    const yOf = (v) => pad.t + ih - ((clamp(v, min, max) - min) / (max - min)) * ih;
    const parts = [];
    const defs = [];
    const ticks = 4;
    for (let t = 0; t <= ticks; t++) {
      const val = min + (max - min) * (t / ticks);
      const y = yOf(val);
      parts.push(`<line x1="${pad.l}" y1="${y.toFixed(1)}" x2="${w - pad.r}" y2="${y.toFixed(1)}" stroke="var(--chart-grid)" stroke-width="1"${t === 0 ? '' : ' stroke-dasharray="3 3"'}/>`);
      if (hasAxis) {
        parts.push(`<text x="${pad.l - 7}" y="${(y + 3.5).toFixed(1)}" text-anchor="end" font-size="10" fill="var(--muted-2)" font-family="var(--font)">${formatAxis(val, cfg)}</text>`);
      }
    }
    if (hasAxis) {
      const yb = h - 5;
      const xl = cfg.xLabels || ['60 秒前', '30 秒前', '现在'];
      parts.push(`<text x="${pad.l}" y="${yb}" font-size="10" fill="var(--muted-2)" font-family="var(--font)">${esc(xl[0])}</text>`);
      parts.push(`<text x="${(pad.l + iw / 2).toFixed(1)}" y="${yb}" text-anchor="middle" font-size="10" fill="var(--muted-2)" font-family="var(--font)">${esc(xl[1])}</text>`);
      parts.push(`<text x="${w - pad.r}" y="${yb}" text-anchor="end" font-size="10" fill="var(--muted-2)" font-family="var(--font)">${esc(xl[2])}</text>`);
    }
    const pointsBySeries = series.map((s) => s.values.map((v, i) => [xOf(i), yOf(v)]));
    series.forEach((s, si) => {
      if (!s.fill) return;
      const gid = `cg${++chartSeq}`;
      defs.push(`<linearGradient id="${gid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stop-color="${s.color}" stop-opacity=".24"/><stop offset="100%" stop-color="${s.color}" stop-opacity="0"/></linearGradient>`);
      const pts = pointsBySeries[si].map((p) => `${p[0].toFixed(1)},${p[1].toFixed(1)}`).join(' ');
      parts.push(`<polygon points="${pad.l},${(pad.t + ih).toFixed(1)} ${pts} ${(w - pad.r).toFixed(1)},${(pad.t + ih).toFixed(1)}" fill="url(#${gid})"/>`);
    });
    series.forEach((s, si) => {
      const pts = pointsBySeries[si].map((p) => `${p[0].toFixed(1)},${p[1].toFixed(1)}`).join(' ');
      parts.push(`<polyline points="${pts}" fill="none" stroke="${s.color}" stroke-width="${series.length > 1 ? 1.8 : 2}" stroke-linejoin="round" stroke-linecap="round"/>`);
    });
    pointsBySeries.forEach((pts, si) => {
      const p = pts[pts.length - 1];
      parts.push(`<circle cx="${p[0].toFixed(1)}" cy="${p[1].toFixed(1)}" r="3" fill="${series[si].color}" stroke="var(--panel)" stroke-width="2"/>`);
    });
    parts.push(`<g class="chart-hover" style="display:none"><line y1="${pad.t}" y2="${(pad.t + ih).toFixed(1)}" stroke="var(--border-strong)" stroke-width="1" stroke-dasharray="3 3"/>${series.map((s) => `<circle r="3.5" fill="${s.color}" stroke="var(--panel)" stroke-width="2"/>`).join('')}</g>`);

    host.innerHTML = `<svg class="chart-svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}" role="img" aria-label="${escAttr(cfg.ariaLabel || '资源使用图表')}"><defs>${defs.join('')}</defs>${parts.join('')}</svg>`;
    let tip = host.querySelector('.chart-tip');
    if (!tip) { tip = document.createElement('div'); tip.className = 'chart-tip'; tip.style.display = 'none'; host.appendChild(tip); }
    else tip.style.display = 'none';

    host._meta = { series, pointsBySeries, pad, iw, ih, w, h, n, max, min, cfg, xOf };
    if (!host._bound) {
      host._bound = true;
      host.addEventListener('mousemove', (e) => {
        const m = host._meta;
        if (!m) return;
        const rect = host.getBoundingClientRect();
        const mx = e.clientX - rect.left;
        if (mx < m.pad.l || mx > m.w - m.pad.r) { hideChartHover(host); return; }
        const ratio = (mx - m.pad.l) / m.iw;
        const idx = clamp(Math.round(ratio * (m.n - 1)), 0, m.n - 1);
        const x = m.xOf(idx);
        const hover = host.querySelector('.chart-hover');
        if (!hover) return;
        hover.style.display = '';
        const line = hover.querySelector('line');
        if (line) { line.setAttribute('x1', x); line.setAttribute('x2', x); }
        const circles = hover.querySelectorAll('circle');
        m.series.forEach((s, si) => {
          const p = m.pointsBySeries[si][idx];
          if (circles[si]) { circles[si].setAttribute('cx', p[0]); circles[si].setAttribute('cy', p[1]); }
        });
        const tipEl = host.querySelector('.chart-tip');
        if (!tipEl) return;
        const rows = m.series.map((s) => {
          const valText = m.cfg.tooltipValue ? m.cfg.tooltipValue(s.values[idx]) : formatChartValue(s.values[idx], m.cfg);
          return `<div class="tip-row"><span class="tip-dot" style="background:${s.color}"></span>${m.series.length > 1 ? `<span class="tip-name">${esc(s.name)}</span>` : ''}<b>${valText}</b></div>`;
        }).join('');
        const tLabel = m.cfg.timeLabel ? m.cfg.timeLabel(idx, m.n) : (idx === m.n - 1 ? '现在' : `${m.n - 1 - idx} 秒前`);
        tipEl.innerHTML = `<div class="tip-time">${esc(tLabel)}</div>${rows}`;
        tipEl.style.display = 'block';
        const tw = tipEl.offsetWidth;
        let tx = x + 12;
        if (tx + tw > m.w - 4) tx = x - tw - 12;
        tipEl.style.left = `${Math.max(4, tx)}px`;
        tipEl.style.top = '8px';
      });
      host.addEventListener('mouseleave', () => hideChartHover(host));
    }
  }

  function chartCfgFor(res) {
    if (res === 'cpu') return { series: [{ name: 'CPU', values: HIST.cpu, color: CHART.cpu, fill: true }], max: 100, unit: '%', ariaLabel: 'CPU 总体利用率，最近 60 秒' };
    if (res === 'mem') return { series: [{ name: '内存', values: HIST.mem, color: CHART.mem, fill: true }], max: 100, unit: '%', ariaLabel: '内存使用量，最近 60 秒' };
    if (res === 'disk') return { series: [{ name: '活动时间', values: HIST.diskActivity, color: CHART.disk, fill: true }], max: 100, unit: '%', ariaLabel: '磁盘活动时间，最近 60 秒' };
    if (res === 'net') return {
      series: [{ name: '接收', values: HIST.netRecv, color: CHART.netRx, fill: true }, { name: '发送', values: HIST.netSend, color: CHART.netTx, fill: false }],
      max: 'auto', unit: ' Mbps', ariaLabel: '网络吞吐量，最近 60 秒',
      tooltipValue: (v) => v >= 1 ? `${v.toFixed(2)} Mbps (${Math.round(v * 125)} KB/s)` : `${Math.round(v * 1000)} Kbps (${Math.round(v * 125)} KB/s)`,
    };
    if (res === 'gpu') return { series: [{ name: 'GPU 0', values: HIST.gpu, color: CHART.gpu, fill: true }], max: 100, unit: '%', ariaLabel: 'GPU 0 利用率，最近 60 秒' };
    if (res === 'gpu1') return { series: [{ name: 'GPU 1', values: HIST.gpu1, color: CHART.gpu2, fill: true }], max: 100, unit: '%', ariaLabel: 'GPU 1 利用率，最近 60 秒' };
    if (res === 'battery') return { series: [{ name: '电量', values: HIST.battery, color: CHART.battery, fill: true }], max: 100, unit: '%', ariaLabel: '电池电量，最近 60 秒' };
    return null;
  }

  function drawPerfCharts() {
    if (state.page !== 'performance') return;
    if (perfState.tab !== 'overview') return;
    const r = perfState.resource;
    if (r === 'cpu') {
      if (perfState.cpuMode === 'overall') {
        const h = $('#mainChart');
        if (h) drawLineChart(h, chartCfgFor('cpu'));
      } else if (perfState.cpuMode === 'numa') {
        const h0 = $('#numa0Chart'), h1 = $('#numa1Chart');
        if (h0) drawLineChart(h0, { series: [{ name: 'NUMA 0', values: HIST.numa0, color: CHART.cpu, fill: true }], max: 100, unit: '%', axis: false, ariaLabel: 'NUMA 节点 0 利用率' });
        if (h1) drawLineChart(h1, { series: [{ name: 'NUMA 1', values: HIST.numa1, color: CHART.cpu, fill: true }], max: 100, unit: '%', axis: false, ariaLabel: 'NUMA 节点 1 利用率' });
      }
      return;
    }
    const h = $('#mainChart');
    if (h) drawLineChart(h, chartCfgFor(r));
    if (r === 'disk') {
      const sub = $('#subChart');
      if (sub) drawLineChart(sub, { series: [{ name: '读取', values: HIST.diskRead, color: CHART.disk, fill: true }, { name: '写入', values: HIST.diskWrite, color: CHART.netTx, fill: false }], max: 'auto', unit: ' MB/s', axis: false, ariaLabel: '磁盘传输速率，最近 60 秒' });
    }
    if (r === 'battery') {
      const sub = $('#subChart');
      if (sub) drawLineChart(sub, { series: [{ name: '放电功率', values: HIST.batteryPower, color: CHART.netTx, fill: true }], max: 'auto', unit: ' W', axis: false, ariaLabel: '电池放电功率，最近 60 秒' });
    }
  }

  function renderPerf() {
    renderResList();
    $('#perfMain').innerHTML = perfMainHtml();
    drawPerfCharts();
  }

  function updatePerfLive() {
    if (state.page !== 'performance') return;
    if (perfState.tab !== 'overview') return;
    const r = perfState.resource;
    const big = $('#perfMain [data-live="big"]');
    if (big) big.innerHTML = bigInnerFor(r);
    const sr = $('#statRows');
    if (sr) sr.innerHTML = statRowsHtml(perfStatsRows(r));
    const ex = $('#chartExtras');
    if (ex) ex.innerHTML = extrasHtmlFor(r);
    if (r === 'cpu') {
      if (perfState.cpuMode === 'numa') { const ng = $('#numaGrid'); if (ng) ng.innerHTML = numaHtml(); }
      else { const cg = $('#coresGrid'); if (cg) cg.innerHTML = coresHtml(); }
    }
    drawPerfCharts();
  }

  // ------------------------------------------------------------------------
  // 10b. 服务 / 启动 / 连接 / 历史（0.2.0 / 0.3.0 规划预览）
  // ------------------------------------------------------------------------
  const SVC_COLS = 'minmax(250px, 1.35fr) 84px 108px 136px minmax(220px, 1fr) 120px';
  const SVC_MINW = 918;
  const START_COLS = 'minmax(220px, 1.1fr) 140px 132px 120px 190px minmax(220px, 1fr)';
  const START_MINW = 1022;
  const CONN_COLS = 'minmax(200px, 1fr) 74px 108px 170px 84px 190px 84px 104px';
  const CONN_MINW = 1014;

  function setTableCols(scrollerId, cols, minw) {
    const el = $(`#${scrollerId}`);
    if (!el) return;
    el.style.setProperty('--cols', cols);
    el.style.setProperty('--minw', `${minw}px`);
  }

  // ---- 服务 ----
  function svcFiltered() {
    const q = state.svcSearch.trim().toLowerCase();
    return SERVICES.filter((s) => {
      if (state.svcFilter !== 'all' && s.status !== state.svcFilter) return false;
      if (!q) return true;
      return [s.name, s.key, s.desc, s.group, s.pid].some((x) => x != null && String(x).toLowerCase().includes(q));
    });
  }
  function renderServices() {
    setTableCols('svcScroll', SVC_COLS, SVC_MINW);
    $('#svcHead').innerHTML = `<div class="hcell" role="columnheader"><span class="h-label">名称</span></div><div class="hcell num" role="columnheader"><span class="h-label">PID</span></div><div class="hcell" role="columnheader"><span class="h-label">状态</span></div><div class="hcell" role="columnheader"><span class="h-label">启动类型</span></div><div class="hcell" role="columnheader"><span class="h-label">描述</span></div><div class="hcell" role="columnheader"><span class="h-label">组</span></div>`;
    const rows = svcFiltered();
    state.svcVisibleIds = rows.map((s) => s.id);
    const body = $('#svcBody');
    if (!rows.length) {
      body.innerHTML = `<div class="empty-state"><div class="empty-ico">${icon('server', 20)}</div><div class="empty-title">没有匹配的服务</div><div class="empty-sub">调整搜索关键词或状态筛选。</div><button class="btn" data-svc-clear>${icon('x', 13)}清除筛选</button></div>`;
    } else {
      body.innerHTML = rows.map((s) => {
        const sel = state.svcSel.has(s.id);
        return `<div class="data-row ${sel ? 'selected' : ''}" data-svc-id="${s.id}" role="row" aria-selected="${sel}" tabindex="0">
          <div class="data-cell name" role="gridcell">${appIcon(s.icon || 'service', 20)}<span class="dname" title="${escAttr(s.name)}">${esc(s.name)}</span><span class="dsub">${esc(s.key)}</span></div>
          <div class="data-cell num" role="gridcell">${s.pid ?? '—'}</div>
          <div class="data-cell" role="gridcell">${serviceStatusHtml(s.status)}</div>
          <div class="data-cell" role="gridcell">${esc(s.startup)}</div>
          <div class="data-cell muted" role="gridcell" title="${escAttr(s.desc)}">${esc(s.desc)}</div>
          <div class="data-cell muted" role="gridcell">${esc(s.group)}</div>
        </div>`;
      }).join('');
    }
    updateSvcToolbar();
  }
  function updateSvcToolbar() {
    const sel = [...state.svcSel].map(svcById).filter(Boolean);
    const allRun = sel.length > 0 && sel.every((s) => s.status === '运行中');
    const allStopped = sel.length > 0 && sel.every((s) => s.status === '已停止');
    const allPaused = sel.length > 0 && sel.every((s) => s.status === '已暂停');
    const set = (id, dis) => { const b = $(id); if (b) b.disabled = dis; };
    set('#svcStartBtn', !allStopped);
    set('#svcStopBtn', !allRun);
    set('#svcRestartBtn', !allRun);
    set('#svcPauseBtn', !allRun);
    set('#svcResumeBtn', !allPaused);
  }
  function svcApply(ids, status, msg) {
    let n = 0;
    for (const id of ids) {
      const s = svcById(id); if (!s) continue;
      if (status === '运行中' && s.status === '已停止') s.pid = s.pid || (3000 + Math.floor(Math.random() * 400));
      if (status === '已停止') s.pid = null;
      s.status = status; n++;
    }
    renderServices();
    renderStatusRight();
    if (state.sheetKind === 'service' && state.sheet === 'detail') renderActiveSheet();
    if (msg) toast('success', msg.replace('{n}', String(n)));
  }
  function svcAction(action) {
    const ids = [...state.svcSel];
    const sel = ids.map(svcById).filter(Boolean);
    if (!sel.length) { toast('info', '请先选择服务'); return; }
    const names = sel.map((s) => s.name);
    const protectedOnes = sel.filter((s) => s.protected).map((s) => s.name);
    if (action === 'start') { svcApply(ids, '运行中', '已启动 {n} 个服务（原型）'); return; }
    if (action === 'pause') { svcApply(ids, '已暂停', '已暂停 {n} 个服务（原型）'); return; }
    if (action === 'resume') { svcApply(ids, '运行中', '已恢复 {n} 个服务（原型）'); return; }
    if (action === 'stop' || action === 'restart') {
      const isStop = action === 'stop';
      openConfirm({
        title: isStop ? '停止服务' : '重启服务', icon: 'alert', danger: isStop, confirmText: isStop ? '停止服务' : '重启服务',
        bodyHtml: `<div class="confirm-row ${isStop ? 'danger' : ''}">${icon('alert', 17)}<div>将${isStop ? '停止' : '重启'} <b>${sel.length}</b> 个服务：${esc(names.slice(0, 3).join('、'))}${names.length > 3 ? ` 等 ${names.length} 项` : ''}。</div></div>${protectedOnes.length ? `<div class="note-box">${icon('shield', 14)}<span>其中包含受保护服务：${esc(protectedOnes.join('、'))}。停止后可能影响系统网络、音频或安全功能，实际版本会校验依赖并给出风险说明。</span></div>` : ''}`,
        onConfirm: () => {
          if (isStop) svcApply(ids, '已停止', '已停止 {n} 个服务（原型）');
          else svcApply(ids, '运行中', '已重启 {n} 个服务（原型）');
        },
      });
    }
  }
  function serviceMenuItems(id) {
    const s = svcById(id); if (!s) return [];
    const run = s.status === '运行中', stopped = s.status === '已停止', paused = s.status === '已暂停';
    return [
      { icon: 'info', label: '详情', action: () => openServiceSheet(id) },
      { icon: 'apps', label: '转到进程', disabled: !s.pid, title: s.pid ? '' : '服务未运行，没有对应进程', action: () => goToProcess(s.pid) },
      { sep: true },
      { icon: 'play', label: '启动', disabled: !stopped, title: stopped ? '' : '服务已处于运行或暂停状态', action: () => svcAction('start') },
      { icon: 'square', label: '停止', danger: true, disabled: !run, title: run ? '' : '仅运行中的服务可停止', action: () => svcAction('stop') },
      { icon: 'refresh', label: '重启', disabled: !run, title: run ? '' : '仅运行中的服务可重启', action: () => svcAction('restart') },
      { icon: 'pause', label: '暂停', disabled: !run, title: run ? '' : '仅运行中的服务可暂停', action: () => svcAction('pause') },
      { icon: 'play', label: '恢复', disabled: !paused, title: paused ? '' : '仅已暂停的服务可恢复', action: () => svcAction('resume') },
      { icon: 'sliders', label: '启动类型', submenu: ['自动', '自动（延迟启动）', '手动', '禁用'].map((t) => ({ label: t, checked: s.startup === t, action: () => { s.startup = t; renderServices(); if (state.sheetKind === 'service') renderActiveSheet(); toast('success', `启动类型已设为“${t}”（原型）`); } })) },
      { sep: true },
      { icon: 'copy', label: '复制服务名称', action: () => copyText(s.name, '已复制服务名称') },
      { icon: 'external', label: '打开服务', action: () => toast('info', '原型中不启动 services.msc') },
    ];
  }

  // ---- 启动 ----
  function startFiltered() {
    const q = state.startSearch.trim().toLowerCase();
    return STARTUP.filter((s) => {
      if (state.startFilter !== 'all' && s.status !== state.startFilter) return false;
      if (!q) return true;
      return [s.name, s.publisher, s.cmd, s.location, s.type].some((x) => x != null && String(x).toLowerCase().includes(q));
    });
  }
  function renderStartup() {
    setTableCols('startScroll', START_COLS, START_MINW);
    $('#startHead').innerHTML = `<div class="hcell" role="columnheader"><span class="h-label">名称</span></div><div class="hcell" role="columnheader"><span class="h-label">发布者</span></div><div class="hcell" role="columnheader"><span class="h-label">状态</span></div><div class="hcell" role="columnheader"><span class="h-label">启动影响</span></div><div class="hcell" role="columnheader"><span class="h-label">位置</span></div><div class="hcell" role="columnheader"><span class="h-label">命令</span></div>`;
    const rows = startFiltered();
    state.startVisibleIds = rows.map((s) => s.id);
    const body = $('#startBody');
    if (!rows.length) {
      body.innerHTML = `<div class="empty-state"><div class="empty-ico">${icon('rocket', 20)}</div><div class="empty-title">没有匹配的启动项</div><div class="empty-sub">调整搜索关键词或状态筛选。</div><button class="btn" data-start-clear>${icon('x', 13)}清除筛选</button></div>`;
    } else {
      body.innerHTML = rows.map((s) => {
        const sel = state.startSel.has(s.id);
        const enabled = s.status === '已启用';
        const scope = startupScope(s);
        return `<div class="data-row ${sel ? 'selected' : ''}" data-start-id="${s.id}" role="row" aria-selected="${sel}" tabindex="0">
          <div class="data-cell name" role="gridcell">${appIcon(s.icon || 'generic', 20)}<span class="dname" title="${escAttr(s.name)}">${esc(s.name)}</span></div>
          <div class="data-cell muted" role="gridcell" title="${escAttr(s.publisher)}">${esc(s.publisher)}</div>
          <div class="data-cell" role="gridcell"><button class="switch" role="switch" aria-checked="${enabled}" data-startup-toggle="${s.id}" aria-label="${enabled ? '禁用' : '启用'} ${escAttr(s.name)}" title="${enabled ? '点击禁用' : '点击启用'}"></button><span class="start-state">${enabled ? '已启用' : '已禁用'}</span></div>
          <div class="data-cell" role="gridcell">${impactHtml(s.level, s.impact)}</div>
          <div class="data-cell muted" role="gridcell" title="${escAttr(scope + ' · ' + s.location)}">${esc(scope)}</div>
          <div class="data-cell mono muted" role="gridcell" title="${escAttr(s.cmd)}">${esc(s.cmd)}</div>
        </div>`;
      }).join('');
    }
    updateStartupToolbar();
  }
  function updateStartupToolbar() {
    const sel = [...state.startSel].map(startupById).filter(Boolean);
    const allEn = sel.length > 0 && sel.every((s) => s.status === '已启用');
    const allDis = sel.length > 0 && sel.every((s) => s.status === '已禁用');
    const d = $('#startDisableBtn'), e = $('#startEnableBtn');
    if (d) d.disabled = !allEn;
    if (e) e.disabled = !allDis;
  }
  function startupAction(action) {
    const ids = [...state.startSel];
    const sel = ids.map(startupById).filter(Boolean);
    if (!sel.length) { toast('info', '请先选择启动项'); return; }
    if (action === 'enable') {
      sel.forEach((s) => { s.status = '已启用'; });
      renderStartup(); renderStatusRight();
      if (state.sheetKind === 'startup' && state.sheet === 'detail') renderActiveSheet();
      toast('success', `已启用 ${sel.length} 个启动项（原型）`);
      return;
    }
    if (action === 'disable') {
      openConfirm({
        title: '禁用启动项', icon: 'alert', danger: true, confirmText: `禁用 ${sel.length} 项`,
        bodyHtml: `<div class="confirm-row">${icon('alert', 17)}<div>将禁用 <b>${sel.length}</b> 个启动项：${esc(sel.slice(0, 3).map((s) => s.name).join('、'))}${sel.length > 3 ? ' 等' : ''}。禁用后下次启动不再自动运行，可随时重新启用。</div></div>`,
        onConfirm: () => {
          sel.forEach((s) => { s.status = '已禁用'; });
          renderStartup(); renderStatusRight();
          if (state.sheetKind === 'startup' && state.sheet === 'detail') renderActiveSheet();
          toast('success', `已禁用 ${sel.length} 个启动项（原型）`);
        },
      });
    }
  }
  function startupMenuItems(id) {
    const s = startupById(id); if (!s) return [];
    const enabled = s.status === '已启用';
    return [
      { icon: 'info', label: '详情', action: () => openStartupSheet(id) },
      { icon: enabled ? 'square' : 'play', label: enabled ? '禁用' : '启用', danger: enabled, action: () => startupAction(enabled ? 'disable' : 'enable') },
      { sep: true },
      { icon: 'folder', label: '打开文件位置', action: () => toast('info', '已在资源管理器中定位文件位置（原型模拟）') },
      { icon: 'copy', label: '复制命令', action: () => copyText(s.cmd, '已复制启动命令') },
    ];
  }

  // ---- 连接 ----
  function connFiltered() {
    const q = state.connSearch.trim().toLowerCase();
    return CONNECTIONS.filter((c) => {
      if (state.connFilter === 'TCP' && c.proto !== 'TCP') return false;
      if (state.connFilter === 'UDP' && c.proto !== 'UDP') return false;
      if (state.connFilter === '监听' && c.state !== '监听') return false;
      if (state.connFilter === '已建立' && c.state !== '已建立') return false;
      if (!q) return true;
      return [c.process, c.pid, c.local, c.remote, c.proto, c.state].some((x) => x != null && String(x).toLowerCase().includes(q));
    });
  }
  function renderConnections() {
    setTableCols('connScroll', CONN_COLS, CONN_MINW);
    $('#connHead').innerHTML = `<div class="hcell" role="columnheader"><span class="h-label">进程</span></div><div class="hcell num" role="columnheader"><span class="h-label">PID</span></div><div class="hcell" role="columnheader"><span class="h-label">协议</span></div><div class="hcell" role="columnheader"><span class="h-label">本地地址</span></div><div class="hcell num" role="columnheader"><span class="h-label">本地端口</span></div><div class="hcell" role="columnheader"><span class="h-label">远端地址</span></div><div class="hcell num" role="columnheader"><span class="h-label">远端端口</span></div><div class="hcell" role="columnheader"><span class="h-label">状态</span></div>`;
    const rows = connFiltered();
    state.connVisibleIds = rows.map((c) => c.id);
    const body = $('#connBody');
    if (!rows.length) {
      body.innerHTML = `<div class="empty-state"><div class="empty-ico">${icon('plug', 20)}</div><div class="empty-title">没有匹配的连接</div><div class="empty-sub">调整搜索关键词或协议 / 状态筛选。</div><button class="btn" data-conn-clear>${icon('x', 13)}清除筛选</button></div>`;
    } else {
      body.innerHTML = rows.map((c) => {
        const sel = state.connSel.has(c.id);
        const l = splitAddr(c.local), r = splitAddr(c.remote);
        const remoteAny = c.remote === '*:*';
        return `<div class="data-row ${sel ? 'selected' : ''}" data-conn-id="${c.id}" role="row" aria-selected="${sel}" tabindex="0">
          <div class="data-cell name" role="gridcell">${appIcon(c.icon || 'generic', 20)}<span class="dname" title="${escAttr(c.process)}">${esc(c.process)}</span></div>
          <div class="data-cell num" role="gridcell">${c.pid}</div>
          <div class="data-cell" role="gridcell"><span class="pill ${c.proto.toLowerCase()}">${c.proto}</span><span class="pill v ${c.ver === 'IPv6' ? 'v6' : ''}">${c.ver === 'IPv6' ? 'v6' : esc(c.ver)}</span></div>
          <div class="data-cell mono" role="gridcell" title="${escAttr(c.local)}">${esc(l.host)}</div>
          <div class="data-cell num" role="gridcell">${esc(l.port)}</div>
          <div class="data-cell mono ${remoteAny ? 'muted' : ''}" role="gridcell" title="${escAttr(c.remote)}">${esc(r.host)}</div>
          <div class="data-cell num ${remoteAny ? 'muted' : ''}" role="gridcell">${esc(r.port)}</div>
          <div class="data-cell" role="gridcell">${connStateHtml(c.state)}</div>
        </div>`;
      }).join('');
    }
    updateConnToolbar();
  }
  function updateConnToolbar() {
    const n = state.connSel.size;
    const sel = [...state.connSel].map(connById).filter(Boolean);
    const g = $('#connGotoBtn'), c = $('#connCloseBtn');
    if (g) g.disabled = n !== 1;
    if (c) {
      const canClose = n > 0 && sel.length === n && sel.every(connCanDisconnect);
      c.disabled = !canClose;
      c.title = !n ? '请先选择连接' : (canClose ? '断开选中连接' : '仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开');
    }
  }
  function findProcessByPid(pid) {
    for (const g of GROUPS) {
      for (const ch of g.children) if (ch.pid === pid) return { id: ch.id, group: g };
      if (g.pid === pid) return { id: g.id, group: g };
    }
    return null;
  }
  function goToProcess(pid) {
    const hit = findProcessByPid(pid);
    if (!hit) { toast('info', `进程 PID ${pid} 不在当前快照中`); return; }
    switchPage('processes');
    state.search = '';
    const si = $('#searchInput'); if (si) si.value = '';
    if (hit.group.children.length) state.expanded.add(hit.group.id);
    selectOnly(hit.id);
    renderTable();
    const el = $(`#procBody .proc-row[data-id="${hit.id}"]`);
    if (el) { el.scrollIntoView({ block: 'center' }); el.focus({ preventScroll: true }); }
    toast('success', `已定位到进程：${hit.group.name}`);
  }
  function connCanDisconnect(c) { return !!c && c.proto === 'TCP' && c.ver === 'IPv4' && c.remote !== '*:*'; }
  function connAction(action) {
    const ids = [...state.connSel];
    const sel = ids.map(connById).filter(Boolean);
    if (!sel.length) { toast('info', '请先选择连接'); return; }
    if (action === 'goto') {
      if (sel.length !== 1) { toast('info', '请选择单条连接以转到进程'); return; }
      goToProcess(sel[0].pid); return;
    }
    if (action === 'end') {
      if (sel.length !== 1) { toast('info', '请选择单条连接以结束对应进程'); return; }
      const hit = findProcessByPid(sel[0].pid);
      if (!hit) { toast('error', `未找到 PID ${sel[0].pid} 对应的进程`); return; }
      switchPage('processes');
      state.search = '';
      const si = $('#searchInput'); if (si) si.value = '';
      if (hit.group.children.length) state.expanded.add(hit.group.id);
      selectOnly(hit.id);
      renderTable();
      requestEndTask();
      return;
    }
    if (action === 'close') {
      if (!sel.every(connCanDisconnect)) {
        toast('error', '仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开');
        return;
      }
      openConfirm({
        title: '断开连接', icon: 'alert', danger: true, confirmText: `断开 ${sel.length} 个连接`,
        bodyHtml: `<div class="confirm-row danger">${icon('alert', 17)}<div>将断开 <b>${sel.length}</b> 个连接，相关应用可能会自动重连。</div></div><div class="kill-list">${sel.slice(0, 4).map((c) => `<span class="chip">${esc(c.process)} · ${esc(c.remote)}</span>`).join('')}${sel.length > 4 ? `<span class="chip more">+${sel.length - 4} 项</span>` : ''}</div>`,
        onConfirm: () => {
          for (const id of ids) { const i = CONNECTIONS.findIndex((c) => c.id === id); if (i >= 0) CONNECTIONS.splice(i, 1); }
          state.connSel.clear();
          if (state.sheetKind === 'connection' && ids.includes(state.detailId)) closeSheet();
          renderConnections(); renderStatusRight();
          toast('success', `已断开 ${ids.length} 个连接（原型）`);
        },
      });
    }
  }
  function connMenuItems(id) {
    const c = connById(id); if (!c) return [];
    const canDisconnect = connCanDisconnect(c);
    const hit = findProcessByPid(c.pid);
    return [
      { icon: 'info', label: '详情', action: () => openConnectionSheet(id) },
      { icon: 'apps', label: '转到进程', disabled: !hit, title: hit ? '' : `PID ${c.pid} 不在当前快照中`, action: () => goToProcess(c.pid) },
      { icon: 'square', label: '结束进程', danger: true, disabled: !hit, title: hit ? '' : `PID ${c.pid} 不在当前快照中`, action: () => connAction('end') },
      { icon: 'x', label: '断开连接', danger: true, disabled: !canDisconnect, title: canDisconnect ? '' : '仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开', action: () => connAction('close') },
      { sep: true },
      { icon: 'copy', label: '复制本地地址', action: () => copyText(c.local, '已复制本地地址') },
      { icon: 'copy', label: '复制远端地址', disabled: c.remote === '*:*', title: c.remote === '*:*' ? '该连接没有远端地址' : '', action: () => copyText(c.remote, '已复制远端地址') },
    ];
  }

  // ---- 历史（0.3.0 规划预览） ----
  const HISTORY_CACHE = {};
  const HIST_METRICS = {
    cpu: { label: 'CPU 利用率', short: 'CPU', icon: 'cpu', color: CHART.cpu, unit: '%', max: 100, fmt: (v) => `${v.toFixed(1)}%`, kpi: (st) => ({ val: `${st.avg.toFixed(1)}%`, sub: `峰值 ${st.max.toFixed(1)}% · 最低 ${st.min.toFixed(1)}%` }) },
    mem: { label: '内存使用量', short: '内存', icon: 'memory', color: CHART.mem, unit: 'GB', max: 16, fmt: (v) => `${v.toFixed(1)} GB`, kpi: (st) => ({ val: `${st.avg.toFixed(1)} GB`, sub: `峰值 ${st.max.toFixed(1)} GB · 共 16.0 GB` }) },
    disk: { label: '磁盘活动时间', short: '磁盘', icon: 'disk', color: CHART.disk, unit: '%', max: 100, fmt: (v) => `${v.toFixed(1)}%`, kpi: (st) => ({ val: `${st.avg.toFixed(1)}%`, sub: `峰值 ${st.max.toFixed(1)}% · 平均活动` }) },
    net: { label: '网络吞吐量', short: '网络', icon: 'network', color: CHART.netTx, unit: 'Mbps', max: 'auto', fmt: (v) => formatRate(v), kpi: (st) => ({ val: `${st.avg.toFixed(1)} Mbps`, sub: `峰值 ${st.max.toFixed(1)} Mbps` }) },
    gpu: { label: 'GPU 利用率', short: 'GPU', icon: 'gpu', color: CHART.gpu, unit: '%', max: 100, fmt: (v) => `${v.toFixed(1)}%`, kpi: (st) => ({ val: `${st.avg.toFixed(1)}%`, sub: `峰值 ${st.max.toFixed(1)}% · 最低 ${st.min.toFixed(1)}%` }) },
  };
  function histSeries(points, base, amp, seed, opts = {}) {
    const r = mulberry32(seed);
    const arr = [];
    let v = base + (opts.start || 0);
    const period = opts.period || 9;
    for (let i = 0; i < points; i++) {
      const wave = Math.sin((i / points) * Math.PI * (opts.waves || 3)) * amp * 0.35;
      v += (r() - 0.5) * amp * 0.55 + (base + wave - v) * 0.1;
      if (opts.spikes && opts.spikes[i]) v += opts.spikes[i];
      v = clamp(v, opts.min ?? 0, opts.max ?? 100);
      arr.push(round2(v));
    }
    if (opts.end != null) arr[points - 1] = round2(opts.end);
    return arr;
  }
  function histTrend(points, start, end, amp, seed, opts = {}) {
    const r = mulberry32(seed);
    const arr = [];
    for (let i = 0; i < points; i++) {
      const f = i / (points - 1);
      const base = start + (end - start) * f + Math.sin(f * Math.PI * (opts.waves || 2)) * (opts.wave ?? 0.25);
      arr.push(round2(clamp(base + (r() - 0.5) * amp, opts.min ?? 0, opts.max ?? 100)));
    }
    arr[points - 1] = round2(end);
    return arr;
  }
  function histStats(arr) { return { avg: avg(arr), max: Math.max(...arr), min: Math.min(...arr) }; }
  function fmtCpuTime(minutes) {
    const totalSec = Math.round(minutes * 60);
    if (totalSec >= 3600) {
      const h = Math.floor(totalSec / 3600);
      const m = Math.floor((totalSec % 3600) / 60);
      return `${h} 小时 ${m} 分`;
    }
    return `${Math.floor(totalSec / 60)} 分 ${totalSec % 60} 秒`;
  }
  function getHistoryRange(id) {
    if (HISTORY_CACHE[id]) return HISTORY_CACHE[id];
    const P = 72;
    const defs = {
      '1h': {
        label: '最近 1 小时', xLabels: ['1 小时前', '30 分钟前', '现在'], factor: 1,
        cpu: histSeries(P, 46, 8, 1101, { spikes: { 12: 16, 33: 22, 52: 14 }, min: 4, max: 97 }),
        mem: histTrend(P, 6.4, 8.3, 0.16, 1102, { wave: 0.12, min: 1, max: 16 }),
        disk: histSeries(P, 7, 4, 1103, { spikes: { 14: 26, 34: 38, 53: 18 }, min: 0.5, max: 96 }),
        net: histSeries(P, 3.2, 1.4, 1104, { spikes: { 16: 3, 35: 5, 54: 2.2 }, min: 0.2, max: 40 }),
        gpu: histSeries(P, 52, 10, 1105, { spikes: { 12: 18, 33: 24, 52: 12 }, min: 2, max: 98 }),
      },
      '24h': {
        label: '最近 24 小时', xLabels: ['24 小时前', '12 小时前', '现在'], factor: 8.5,
        cpu: histSeries(P, 27, 7, 2101, { spikes: { 10: 20, 24: 44, 40: 26, 55: 18 }, min: 3, max: 97 }),
        mem: histTrend(P, 6.1, 8.3, 0.22, 2102, { wave: 0.45, min: 1, max: 16 }),
        disk: histSeries(P, 5, 3, 2103, { spikes: { 24: 42, 40: 28 }, min: 0.4, max: 96 }),
        net: histSeries(P, 2.4, 1.2, 2104, { spikes: { 24: 3.4, 40: 2.2, 57: 1.6 }, min: 0.1, max: 40 }),
        gpu: histSeries(P, 22, 7, 2105, { spikes: { 24: 58, 40: 38, 56: 24 }, min: 1, max: 98 }),
      },
      '7d': {
        label: '最近 7 天', xLabels: ['7 天前', '3.5 天前', '现在'], factor: 42,
        cpu: histSeries(P, 25, 6, 3101, { spikes: { 8: 36, 22: 52, 44: 34, 60: 24 }, min: 3, max: 97 }),
        mem: histTrend(P, 5.6, 8.3, 0.24, 3102, { wave: 0.5, min: 1, max: 16 }),
        disk: histSeries(P, 5, 3, 3103, { spikes: { 22: 44, 44: 30 }, min: 0.4, max: 96 }),
        net: histSeries(P, 2.2, 1.1, 3104, { spikes: { 22: 3.2, 44: 2.4 }, min: 0.1, max: 40 }),
        gpu: histSeries(P, 20, 6, 3105, { spikes: { 22: 62, 44: 40, 60: 26 }, min: 1, max: 98 }),
      },
    };
    const d = defs[id];
    const series = { cpu: d.cpu, mem: d.mem, disk: d.disk, net: d.net, gpu: d.gpu };
    const stats = {};
    for (const k of Object.keys(series)) stats[k] = histStats(series[k]);
    const topBase = [
      { name: 'blender.exe (Cycles 渲染)', icon: 'blender', procId: 'c-blender-render', min: 42.3, avg: 46.2, peak: 88.4, mem: '1.2 GB', delta: 12.4, net: '—', trend: histSeries(24, 48, 18, 7101, { spikes: { 7: 18, 15: 12 }, min: 4, max: 96 }) },
      { name: 'ZCode', icon: 'zcode', procId: 'g-zcode', min: 18.6, avg: 12.4, peak: 38.6, mem: '1.3 GB', delta: -3.2, net: '0.8 Mbps', trend: histSeries(24, 24, 10, 7102, { spikes: { 10: 12 }, min: 2, max: 80 }) },
      { name: 'Blender', icon: 'blender', procId: 'g-blender', min: 6.4, avg: 4.1, peak: 22.8, mem: '286 MB', delta: 1.8, net: '—', trend: histSeries(24, 10, 5, 7103, { spikes: { 12: 8 }, min: 1, max: 60 }) },
      { name: 'Antimalware Service Executable', icon: 'shield', procId: 'c-defender', min: 5.8, avg: 6.3, peak: 18.2, mem: '312 MB', delta: -8.6, net: '—', trend: histSeries(24, 12, 6, 7104, { spikes: { 5: 6 }, min: 1, max: 50 }) },
      { name: 'Docker Desktop', icon: 'docker', procId: 'g-docker', min: 4.2, avg: 3.2, peak: 12.4, mem: '717 MB', delta: 0.6, net: '0.2 Mbps', trend: histSeries(24, 8, 4, 7105, { spikes: { 16: 5 }, min: 0.5, max: 40 }) },
      { name: 'Microsoft Edge', icon: 'edge', procId: 'g-edge', min: 3.8, avg: 3.6, peak: 14.8, mem: '1.3 GB', delta: -1.2, net: '1.3 Mbps', trend: histSeries(24, 9, 4, 7106, { spikes: { 9: 5, 18: 4 }, min: 0.5, max: 40 }) },
    ];
    const top = topBase.map((t, i) => ({ ...t, time: fmtCpuTime(t.min * d.factor), avg: round1(t.avg * (id === '1h' ? 1 : id === '24h' ? 0.8 : 0.75)), trend: t.trend.map((v) => round2(clamp(v * (i === 0 ? (id === '1h' ? 1 : 0.85) : 1), 0, 100))) }));
    const timelines = {
      '1h': [
        { time: '14:32', title: 'Blender Cycles 渲染开始', desc: 'GPU 利用率升至 86%，并持续约 38 分钟。', tone: 'warn' },
        { time: '13:05', title: 'Figma 启动', desc: '冷启动耗时 2.4 秒。', tone: '' },
        { time: '12:58', title: 'Defender 快速扫描完成', desc: 'CPU 峰值 42%，随后恢复正常。', tone: 'ok' },
        { time: '11:20', title: 'Spotify 启动', desc: '应用自动进入效率模式。', tone: '' },
      ],
      '24h': [
        { time: '17:58', title: 'setup.exe 无响应', desc: '旧版安装程序进入无响应状态，等待用户处理。', tone: 'danger' },
        { time: '14:32', title: 'Blender Cycles 渲染开始', desc: 'GPU 利用率升至 86%，持续 38 分钟。', tone: 'warn' },
        { time: '11:20', title: 'Spotify 启动', desc: '应用自动进入效率模式。', tone: '' },
        { time: '10:02', title: 'ZCode 打开项目', desc: '语言服务器与扩展宿主启动，内存增加约 1.1 GB。', tone: '' },
        { time: '09:14', title: 'Microsoft Edge 启动', desc: '加载 8 个进程，网络接收 1.2 Mbps。', tone: '' },
        { time: '08:55', title: '系统启动完成', desc: '上次 BIOS 所用时间 4.8 秒；启动项 9 个已启用。', tone: 'ok' },
      ],
      '7d': [
        { time: '12-20 14:32', title: 'Blender Cycles 渲染开始', desc: 'GPU 利用率峰值 88%，持续约 38 分钟。', tone: 'warn' },
        { time: '12-19 22:10', title: '内存使用峰值 9.6 GB', desc: '多应用并行，未触发页面文件压力。', tone: '' },
        { time: '12-18 09:30', title: 'Windows 更新安装完成', desc: '更新期间磁盘活动峰值 46%，耗时 4 分 12 秒。', tone: 'ok' },
        { time: '12-16 16:05', title: '系统启动耗时 4.6 秒', desc: '较前一次启动缩短 0.4 秒。', tone: 'ok' },
        { time: '12-14 21:40', title: 'GPU 利用率峰值 94%', desc: '来自 Blender 渲染任务。', tone: 'warn' },
      ],
    };
    const diags = {
      '1h': [
        { tone: 'warn', icon: 'gpu', title: 'GPU 持续高负载', desc: '过去 1 小时 GPU 平均 52.4%，峰值 88%；主要来自 blender.exe（Cycles 渲染）。', action: 'gpu', link: '查看 GPU' },
        { tone: 'info', icon: 'rocket', title: '启动项影响', desc: 'Docker Desktop 与 Steam 为高影响启动项，禁用后可缩短开机时间约 1.8 秒。', action: 'startup', link: '查看启动项' },
        { tone: 'ok', icon: 'memory', title: '内存压力正常', desc: '内存峰值 8.5 GB / 16.0 GB，可用内存充足。', action: 'mem', link: '查看内存' },
      ],
      '24h': [
        { tone: 'warn', icon: 'gpu', title: 'GPU 持续高负载', desc: '24 小时内 GPU 峰值 90%，集中在 14:30–15:10 的 Blender Cycles 渲染。', action: 'gpu', link: '查看 GPU' },
        { tone: 'info', icon: 'rocket', title: '启动项影响', desc: '9 个启动项已启用，其中 2 个为高影响；建议检查 Steam 与 Docker Desktop。', action: 'startup', link: '查看启动项' },
        { tone: 'ok', icon: 'memory', title: '内存压力正常', desc: '24 小时内存峰值 9.6 GB / 16.0 GB，未触发页面文件压力。', action: 'mem', link: '查看内存' },
      ],
      '7d': [
        { tone: 'warn', icon: 'gpu', title: 'GPU 峰值 94%', desc: '7 天内 GPU 多次高于 80%，均由 Blender 渲染任务触发。', action: 'gpu', link: '查看 GPU' },
        { tone: 'info', icon: 'rocket', title: '启动项影响', desc: 'Docker Desktop 与 Steam 每次开机自动启动，可禁用后观察启动时间变化。', action: 'startup', link: '查看启动项' },
        { tone: 'ok', icon: 'memory', title: '内存压力正常', desc: '7 天内存峰值 9.6 GB / 16.0 GB，未出现持续高压。', action: 'mem', link: '查看内存' },
      ],
    };
    const res = { id, label: d.label, xLabels: d.xLabels, series, stats, top, timeline: timelines[id], diags: diags[id] };
    HISTORY_CACHE[id] = res;
    return res;
  }
  function histTimeLabel(range, idx, n) {
    if (idx >= n - 1) return '现在';
    const frac = (n - 1 - idx) / (n - 1);
    if (range.id === '1h') return `${Math.max(1, Math.round(frac * 60))} 分钟前`;
    if (range.id === '24h') return `${(frac * 24).toFixed(1)} 小时前`;
    return `${(frac * 7).toFixed(1)} 天前`;
  }
  function drawHistoryChart() {
    const host = $('#histChart');
    if (!host) return;
    const R = getHistoryRange(state.historyRange);
    const metric = HIST_METRICS[state.historyMetric];
    const values = R.series[state.historyMetric];
    drawLineChart(host, {
      series: [{ name: metric.label, values, color: metric.color, fill: true }],
      max: metric.max, unit: metric.unit === 'GB' ? ' GB' : metric.unit === 'Mbps' ? ' Mbps' : '%',
      xLabels: R.xLabels, timeLabel: (idx, n) => histTimeLabel(R, idx, n),
      ariaLabel: `${metric.label}历史趋势，${R.label}`,
    });
  }
  function renderHistory() {
    const R = getHistoryRange(state.historyRange);
    const metric = HIST_METRICS[state.historyMetric];
    const series = R.series[state.historyMetric];
    const st = R.stats[state.historyMetric];
    const metricSeg = Object.entries(HIST_METRICS).map(([k, m]) => `<button class="${state.historyMetric === k ? 'active' : ''}" data-hist-metric="${k}">${m.short}</button>`).join('');
    const kpiCards = Object.entries(HIST_METRICS).map(([k, m]) => {
      const s = R.stats[k]; const kv = m.kpi(s);
      return `<button class="kpi-card ${state.historyMetric === k ? 'active' : ''}" data-hist-kpi="${k}" title="点击切换趋势图">
        <span class="kpi-head">${icon(m.icon, 13)}${m.short}</span>
        <span class="kpi-val">${esc(kv.val)}</span>
        <span class="kpi-sub">${esc(kv.sub)}</span>
        <span class="kpi-spark">${sparkSvg(R.series[k], m.color, { viewW: 140, viewH: 26 })}</span>
      </button>`;
    }).join('');
    const timeline = R.timeline.map((e) => `<div class="tl-item ${e.tone || ''}"><span class="tl-dot"></span><div class="tl-body"><div class="tl-top"><span class="tl-title">${esc(e.title)}</span><span class="tl-time">${esc(e.time)}</span></div><div class="tl-desc">${esc(e.desc)}</div></div></div>`).join('');
    const topRows = R.top.map((t) => {
      const up = t.delta >= 0;
      const delta = `<span class="delta ${up ? 'up' : 'down'}" title="较上一时段 ${up ? '上升' : '下降'} ${Math.abs(t.delta).toFixed(1)}%">${icon(up ? 'arrow-up' : 'arrow-down', 10)}${Math.abs(t.delta).toFixed(1)}%</span>`;
      const trend = sparkSvg(t.trend, CHART.cpu, { viewW: 74, viewH: 20 });
      return `<div class="top-row"><span class="top-name">${appIcon(t.icon || 'generic', 16)}<span title="${escAttr(t.name)}" style="overflow:hidden;text-overflow:ellipsis">${esc(t.name)}</span></span><span class="top-trend" title="CPU 趋势">${trend}</span><span class="top-num">${esc(t.time)}</span><span class="top-num">${t.avg.toFixed(1)}% ${delta}</span><span class="top-num">${t.peak.toFixed(1)}%</span><span class="top-num">${esc(t.mem)}</span><span class="top-num ${t.net === '—' ? 'muted' : ''}" title="${t.net === '—' ? '逐进程网络无法归属，显示 —' : 'ETW 按 PID 归属'}">${esc(t.net)}</span></div>`;
    }).join('');
    const diags = R.diags.map((d) => `<div class="diag-card ${d.tone}"><span class="diag-ico">${icon(d.icon, 14)}</span><div class="diag-body"><div class="diag-head"><span class="diag-title-sm">${esc(d.title)}</span><button class="diag-link" data-hist-action="${d.action}">${esc(d.link)}</button></div><div class="diag-desc">${esc(d.desc)}</div></div></div>`).join('');
    const rangeSeg = [['1h', '1 小时'], ['24h', '24 小时'], ['7d', '7 天']].map(([k, l]) => `<button class="${state.historyRange === k ? 'active' : ''}" data-hist-range="${k}">${l}</button>`).join('');
    $('#historyContent').innerHTML = `
      <div class="perf-head">
        <div><h2>历史</h2><p>本机历史记录 · 保留 7 天 · 通常每 5 秒记录一次 · 本地 SQLite（WAL）· 0.3.0 规划预览</p></div>
        <div class="perf-head-actions">
          <div class="seg small" role="group" aria-label="时间范围">${rangeSeg}</div>
          <button class="btn" id="histExportBtn" data-hist-export>${icon('download', 14)}导出 .wtrace</button>
        </div>
      </div>
      <div class="kpi-grid">${kpiCards}</div>
      <div class="history-grid">
        <section class="card chart-card hist-chart-card">
          <div class="chart-card-head">
            <div><div class="metric-label">${esc(metric.label)} · 平均</div><div class="metric-big">${st.avg.toFixed(1)}<small>${metric.unit}</small></div></div>
            <div style="display:flex;flex-direction:column;align-items:flex-end;gap:6px">
              <div class="seg small" role="group" aria-label="指标">${metricSeg}</div>
              <div class="legend"><span class="legend-item">峰值 <b>${metric.fmt(st.max)}</b></span><span class="legend-item">最低 <b>${metric.fmt(st.min)}</b></span></div>
            </div>
          </div>
          <div class="chart-host" id="histChart"></div>
        </section>
        <aside class="card timeline-card">
          <div class="stats-title">事件时间线</div>
          <div class="timeline">${timeline}</div>
          <div class="stat-foot">${icon('info', 11)}<span>事件来自本地历史与诊断规则</span></div>
        </aside>
      </div>
      <div class="history-bottom">
        <section class="card top-card">
          <div class="stats-title">Top 进程 · 按 CPU 时间</div>
          <div class="top-table">
            <div class="top-row head"><span>进程</span><span>趋势</span><span class="top-num">CPU 时间</span><span class="top-num">平均 CPU</span><span class="top-num">峰值 CPU</span><span class="top-num">内存峰值</span><span class="top-num">网络</span></div>
            ${topRows}
          </div>
          <div class="detail-note" style="margin-top:8px">${icon('info', 13)}<span>逐进程网络来自 ETW 按 PID 归属；标准权限下部分系统进程无法归属时显示 —，不伪造 0。历史通常每 5 秒记录一次，保留 7 天。</span></div>
        </section>
        <div class="diag-stack">
          <div class="diag-title"><span>诊断建议</span><span class="muted">${esc(R.label)}</span></div>
          ${diags}
        </div>
      </div>`;
    drawHistoryChart();
  }

  // ------------------------------------------------------------------------
  // 11. Toast / 复制
  // ------------------------------------------------------------------------
  function toast(kind, message, ms = 3600) {
    const region = $('#toastRegion');
    if (!region) return;
    const el = document.createElement('div');
    el.className = `toast ${kind}`;
    const ic = kind === 'success' ? 'check' : kind === 'error' ? 'alert' : 'info';
    el.innerHTML = `<span class="toast-ico">${icon(ic, 11)}</span><span class="toast-text">${esc(message)}</span><button class="toast-close" aria-label="关闭通知">${icon('x', 12)}</button>`;
    const remove = () => { el.classList.add('leaving'); setTimeout(() => el.remove(), 200); };
    el.querySelector('.toast-close').addEventListener('click', remove);
    region.appendChild(el);
    while (region.children.length > 4) region.firstElementChild.remove();
    setTimeout(remove, ms);
  }

  function legacyCopy(text) {
    try {
      const ta = document.createElement('textarea');
      ta.value = text; ta.style.position = 'fixed'; ta.style.opacity = '0';
      document.body.appendChild(ta); ta.select();
      const ok = document.execCommand('copy');
      ta.remove();
      return ok;
    } catch { return false; }
  }
  function copyText(text, okMsg = '已复制到剪贴板') {
    const done = () => toast('success', okMsg);
    const fallback = () => { if (legacyCopy(text)) done(); else toast('error', '复制失败，请检查剪贴板权限'); };
    if (navigator.clipboard && window.isSecureContext) navigator.clipboard.writeText(text).then(done).catch(fallback);
    else fallback();
  }

  // ------------------------------------------------------------------------
  // 12. 进程操作（选择、排序、展开、结束、效率模式、优先级）
  // ------------------------------------------------------------------------
  function selectOnly(id) { state.selected = new Set([id]); state.anchorId = id; }
  function toggleSelect(id) {
    if (state.selected.has(id)) state.selected.delete(id); else state.selected.add(id);
    state.anchorId = id;
  }
  function selectRange(id) {
    const ids = state.visibleIds;
    const a = ids.indexOf(state.anchorId ?? id), b = ids.indexOf(id);
    if (a < 0 || b < 0) { selectOnly(id); return; }
    const lo = Math.min(a, b), hi = Math.max(a, b);
    const next = new Set(state.selected);
    for (let i = lo; i <= hi; i++) next.add(ids[i]);
    state.selected = next;
  }

  function buildKillPlan(refs) {
    const plan = { groups: new Set(), children: new Map(), count: 0, names: [] };
    for (const ref of refs) {
      if (ref.row === ref.group) {
        const g = ref.group;
        if (plan.groups.has(g.id)) continue;
        plan.groups.add(g.id);
        plan.count += g.children.length ? g.count : 1;
        plan.names.push(g.name);
        for (const ch of g.children) plan.children.set(ch.id, g.id);
      } else {
        const g = ref.group;
        if (plan.groups.has(g.id) || plan.children.has(ref.row.id)) continue;
        plan.children.set(ref.row.id, g.id);
        plan.count += 1;
        plan.names.push(ref.row.name);
      }
    }
    return plan;
  }

  function refreshAfterMutation() {
    recalc();
    if (state.page === 'processes') renderTable();
    if (state.sheet === 'detail') {
      if (state.sheetKind === 'process') { if (findRefById(state.detailId)) renderDetailSheet(); else closeSheet(); }
      else renderActiveSheet();
    }
    renderStatusRight();
  }

  function requestEndTask() {
    const refs = selectedRefs();
    if (!refs.length) { toast('info', '请先选择要结束的进程'); return; }
    const crit = refs.filter(isRowCritical);
    if (crit.length) {
      const names = [...new Set(crit.map((r) => r.row.name))];
      toast('error', `无法结束关键进程：${names.join('、')} 受系统保护`);
      return;
    }
    const plan = buildKillPlan(refs);
    if (!plan.count) return;
    if (plan.count === 1) { doEnd(plan); return; }
    const names = [...new Set(plan.names)];
    openConfirm({
      title: '结束任务', icon: 'alert', danger: true, confirmText: `结束 ${plan.count} 个进程`,
      bodyHtml: `<div class="confirm-row danger">${icon('alert', 17)}<div>将结束 <b>${plan.count}</b> 个进程，未保存的数据可能丢失。</div></div>
        <div class="kill-list">${names.slice(0, 6).map((n) => `<span class="chip">${esc(n)}</span>`).join('')}${names.length > 6 ? `<span class="chip more">+${names.length - 6} 项</span>` : ''}</div>`,
      onConfirm: () => doEnd(plan),
    });
  }

  function doEnd(plan) {
    const removed = new Set(plan.groups);
    for (const [cid] of plan.children) removed.add(cid);
    for (let i = GROUPS.length - 1; i >= 0; i--) {
      if (plan.groups.has(GROUPS[i].id)) { GROUPS.splice(i, 1); continue; }
      const g = GROUPS[i];
      if (g.children.length) {
        const drop = new Set();
        for (const [cid, gid] of plan.children) if (gid === g.id) drop.add(cid);
        if (drop.size) g.children = g.children.filter((c) => !drop.has(c.id));
      }
    }
    state.selected.clear();
    state.anchorId = null;
    if (state.detailId && removed.has(state.detailId)) { state.detailId = null; setSheet(null); }
    recalc();
    if (state.page === 'processes') renderTable();
    if (state.sheet === 'detail') {
      if (state.sheetKind === 'process') { if (findRefById(state.detailId)) renderDetailSheet(); else closeSheet(); }
      else renderActiveSheet();
    }
    renderStatusRight();
    toast('success', plan.count === 1 ? `已结束 ${plan.names[0]}` : `已结束 ${plan.count} 个进程`);
  }

  function togglePauseSelected() {
    const refs = selectedRefs();
    if (!refs.length) { toast('info', '请先选择进程'); return; }
    const crit = refs.filter(isRowCritical);
    if (crit.length) { toast('error', `无法暂停关键进程：${[...new Set(crit.map((r) => r.row.name))].join('、')}`); return; }
    const targets = [];
    refs.forEach((r) => {
      if (r.kind === 'group') r.row.children.forEach((c) => targets.push(c)); else targets.push(r.row);
    });
    if (!targets.length) { toast('info', '选中的应用没有可暂停的子进程'); return; }
    const allPaused = targets.every((t) => t.status === '已挂起');
    const next = allPaused ? '' : '已挂起';
    targets.forEach((t) => { if (t.status === '' || t.status === '已挂起') t.status = next; });
    refreshAfterMutation();
    toast('success', allPaused ? '已恢复选中进程' : '已暂停选中进程');
  }

  function toggleEfficiencySelected() {
    const refs = selectedRefs();
    if (!refs.length) { toast('info', '请先选择进程'); return; }
    const crit = refs.filter(isRowCritical);
    if (crit.length) { toast('error', `关键进程不支持效率模式：${[...new Set(crit.map((r) => r.row.name))].join('、')}`); return; }
    const targets = [];
    refs.forEach((r) => {
      if (r.kind === 'group') r.row.children.forEach((c) => targets.push(c)); else targets.push(r.row);
    });
    const eligible = targets.filter((t) => t.status === '' || t.status === '效率模式');
    if (!eligible.length) { toast('info', '选中的进程当前无法切换效率模式'); return; }
    const enable = !eligible.every((t) => t.status === '效率模式');
    eligible.forEach((t) => { t.status = enable ? '效率模式' : ''; });
    refreshAfterMutation();
    toast('success', enable ? '已启用效率模式（原型）' : '已退出效率模式');
  }

  function applyPriority(ids, prio) {
    for (const id of ids) {
      const ref = findRefById(id);
      if (!ref) continue;
      ref.row.priority = prio;
      if (ref.kind === 'group') ref.row.children.forEach((c) => { c.priority = prio; });
    }
    refreshAfterMutation();
  }
  function setPrioritySelected(prio) {
    const refs = selectedRefs();
    if (!refs.length) { toast('info', '请先选择进程'); return; }
    const names = [...new Set(refs.map((r) => r.row.name))];
    if (prio === '实时') {
      openConfirm({
        title: '设置实时优先级', icon: 'alert', danger: true, confirmText: '设为实时',
        bodyHtml: `<div class="confirm-row danger">${icon('alert', 17)}<div>将 <b>${esc(names.join('、'))}</b> 设为“实时”优先级。实时进程可能抢占系统输入、音频与网络线程，导致界面卡顿；仅在明确需要时使用。</div></div>`,
        onConfirm: () => { applyPriority([...state.selected], '实时'); toast('success', '已设置优先级为“实时”（原型）'); },
      });
      return;
    }
    applyPriority([...state.selected], prio);
    toast('success', `已设置优先级为“${prio}”（原型）`);
  }

  function copySelection() {
    const refs = selectedRefs();
    if (!refs.length) { toast('info', '没有选中的进程'); return; }
    const header = ['名称', 'PID', '状态', 'CPU', '内存', '磁盘', '网络', 'GPU', '电源使用情况（估算）'].join('\t');
    const lines = refs.map((ref) => {
      const r = ref.row;
      return [r.name, r.pid ?? '—', r.status || '运行中', fmtCpu(r.cpu), fmtMem(r.mem), fmtDisk(r.disk), fmtNet(r.net), fmtGpu(r.gpu), r.power || '—'].map((x) => String(x).replace(/\t/g, ' ')).join('\t');
    });
    copyText([header, ...lines].join('\n'), `已复制 ${refs.length} 行`);
  }

  function toggleSort(key) {
    if (state.sort.key === key) {
      if (state.sort.dir === 'desc') state.sort.dir = 'asc';
      else if (state.sort.dir === 'asc') state.sort = { key: null, dir: 'desc' };
      else state.sort = { key, dir: key === 'name' ? 'asc' : 'desc' };
    } else {
      state.sort = { key, dir: key === 'name' ? 'asc' : 'desc' };
    }
    renderTable();
  }

  function setView(view) {
    if (!['apps', 'tree', 'list'].includes(view)) return;
    state.view = view;
    updateViewSeg();
    if (state.page === 'processes') renderTable();
  }
  function updateViewSeg() {
    $$('#viewSeg button').forEach((b) => b.classList.toggle('active', b.dataset.view === state.view));
  }
  function clearSearch() {
    state.search = '';
    const input = $('#searchInput');
    if (input) { input.value = ''; input.focus(); }
    renderTable();
  }

  function moveSelection(key, e) {
    const ids = state.visibleIds;
    if (!ids.length) return;
    let idx = ids.indexOf(state.anchorId);
    if (idx < 0) idx = ids.length ? 0 : -1;
    let next = idx;
    if (key === 'ArrowDown') next = idx < 0 ? 0 : Math.min(ids.length - 1, idx + 1);
    else if (key === 'ArrowUp') next = idx <= 0 ? 0 : idx - 1;
    else if (key === 'Home') next = 0;
    else if (key === 'End') next = ids.length - 1;
    else if (key === 'PageDown') next = Math.min(ids.length - 1, (idx < 0 ? 0 : idx) + 10);
    else if (key === 'PageUp') next = Math.max(0, (idx < 0 ? 0 : idx) - 10);
    if (next < 0) next = 0;
    const id = ids[next];
    if (e && e.shiftKey && state.anchorId) state.selected.add(id);
    else { state.selected = new Set([id]); state.anchorId = id; }
    renderTable();
    if (state.sheet === 'detail' && state.sheetKind === 'process') { state.detailId = id; renderDetailSheet(); }
    const el = $(`#procBody .proc-row[data-id="${id}"]`);
    if (el) { el.focus({ preventScroll: true }); el.scrollIntoView({ block: 'nearest' }); }
  }

  // ------------------------------------------------------------------------
  // 13. 页面切换 / 主题 / 设置
  // ------------------------------------------------------------------------
  const ACCENTS = {
    blue: { name: '蓝色', light: '#2563eb', lightHover: '#1d4ed8', dark: '#60a5fa', darkHover: '#93c5fd' },
    indigo: { name: '靛蓝', light: '#4f46e5', lightHover: '#4338ca', dark: '#818cf8', darkHover: '#a5b4fc' },
    teal: { name: '青色', light: '#0d9488', lightHover: '#0f766e', dark: '#2dd4bf', darkHover: '#5eead4' },
    rose: { name: '玫红', light: '#e11d48', lightHover: '#be123c', dark: '#fb7185', darkHover: '#fda4af' },
  };
  function currentIsDark() { return document.documentElement.dataset.theme === 'dark'; }
  function applyAccent() {
    const a = ACCENTS[state.accent] || ACCENTS.blue;
    const dark = currentIsDark();
    const hex = dark ? a.dark : a.light;
    const hover = dark ? a.darkHover : a.lightHover;
    const rgb = hexRgb(hex);
    const root = document.documentElement.style;
    root.setProperty('--primary', hex);
    root.setProperty('--primary-hover', hover);
    root.setProperty('--primary-soft', `rgba(${rgb}, ${dark ? 0.14 : 0.09})`);
    root.setProperty('--primary-soft-2', `rgba(${rgb}, ${dark ? 0.22 : 0.16})`);
    root.setProperty('--ring', `rgba(${rgb}, ${dark ? 0.62 : 0.55})`);
  }
  function applyTheme(pref) {
    state.themePref = ['light', 'dark', 'system'].includes(pref) ? pref : 'light';
    const prefersDark = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
    const dark = state.themePref === 'dark' || (state.themePref === 'system' && prefersDark);
    document.documentElement.dataset.theme = dark ? 'dark' : 'light';
    const ic = $('#themeIcon');
    if (ic) ic.innerHTML = `<use href="#i-${dark ? 'sun' : 'moon'}"></use>`;
    applyAccent();
    if (state.page === 'performance') drawPerfCharts();
    if (state.page === 'history') drawHistoryChart();
    if (state.sheet === 'detail') renderActiveSheet();
    if (state.sheet === 'hardware') renderHardwareSheet();
  }
  function applyDensity() { document.documentElement.classList.toggle('compact', state.compact); }
  function setDensity(compact) {
    state.compact = !!compact;
    applyDensity();
    if (state.page === 'processes') renderTable();
  }
  function applyMotion() { document.documentElement.classList.toggle('reduce-motion', state.reduceMotion); }
  function applyStatusbar() { const sb = $('#statusbar'); if (sb) sb.hidden = !state.showStatusbar; }
  function applyShell() { const mb = $('#menubar'); if (mb) mb.hidden = !state.classicMenu; }

  function switchPage(page) {
    if (!PAGES.includes(page)) return;
    state.page = page;
    $$('.tab').forEach((t) => {
      const on = t.dataset.page === page;
      t.classList.toggle('active', on);
      t.setAttribute('aria-selected', on ? 'true' : 'false');
      t.tabIndex = on ? 0 : -1;
    });
    $$('.page').forEach((p) => p.classList.toggle('active', p.dataset.page === page));
    closeSheet();
    state.selected.clear();
    state.anchorId = null;
    state.svcSel.clear();
    state.startSel.clear();
    state.connSel.clear();
    if (page === 'processes') { applyProcCols(); renderProcHead(); renderTable(); }
    else if (page === 'performance') { renderPerf(); }
    else if (page === 'services') { renderServices(); }
    else if (page === 'startup') { renderStartup(); }
    else if (page === 'connections') { renderConnections(); }
    else if (page === 'history') { renderHistory(); }
    renderStatusRight();
  }

  function setPaused(v) {
    state.paused = !!v;
    restartTimer();
    updateSamplingUI();
  }
  function setIntervalMs(ms) {
    if (![1000, 2000, 5000].includes(ms)) return;
    state.interval = ms;
    restartTimer();
    updateSamplingUI();
  }
  function updateSamplingUI() {
    const pb = $('#pauseIcon');
    if (pb) pb.innerHTML = `<use href="#i-${state.paused ? 'play' : 'pause'}"></use>`;
    const pbtn = $('#pauseBtn');
    if (pbtn) pbtn.title = state.paused ? '继续刷新 (Space)' : '暂停刷新 (Space)';
    const ss = $('#samplingState'), st = $('#samplingText');
    if (ss) ss.classList.toggle('paused', state.paused);
    if (st) st.textContent = state.paused ? '已暂停刷新' : `实时采样 · ${state.interval / 1000} 秒`;
    const live = $('#liveInd'), lt = $('#liveText'), lu = $('#lastUpdated');
    if (live) live.classList.toggle('paused', state.paused);
    if (lt) lt.textContent = state.paused ? '已暂停' : '实时';
    if (lu) lu.textContent = timeStr(state.lastUpdated);
    const ib = $('#intervalBtn');
    if (ib) ib.innerHTML = `${state.interval / 1000} 秒${icon('chevron-down', 12)}`;
  }
  function restartTimer() {
    if (timer) { clearInterval(timer); timer = null; }
    if (!state.paused) timer = setInterval(() => tick(), state.interval);
  }
  function togglePauseUser() {
    setPaused(!state.paused);
    toast('info', state.paused ? '已暂停刷新' : `已恢复刷新（${state.interval / 1000} 秒）`);
  }

  // ------------------------------------------------------------------------
  // 14. 菜单栏 / 右键菜单
  // ------------------------------------------------------------------------
  function getMenu(menu) {
    if (menu === 'file') {
      return [
        { icon: 'plus', label: '运行新任务…', action: () => openDialog('newtask') },
        { sep: true },
        { icon: 'power', label: '退出', action: () => toast('info', '原型不会退出应用；正式版按“关窗退出”设置执行') },
      ];
    }
    if (menu === 'options') {
      return [
        { label: '始终置顶', checked: state.alwaysOnTop, action: () => { state.alwaysOnTop = !state.alwaysOnTop; toast('info', state.alwaysOnTop ? '已开启始终置顶（原型）' : '已关闭始终置顶（原型）'); } },
        { sep: true },
        { labelOnly: true, label: '刷新间隔' },
        { label: '1 秒', radio: state.interval === 1000, action: () => { setIntervalMs(1000); toast('info', '刷新间隔已设为 1 秒'); } },
        { label: '2 秒', radio: state.interval === 2000, action: () => { setIntervalMs(2000); toast('info', '刷新间隔已设为 2 秒'); } },
        { label: '5 秒', radio: state.interval === 5000, action: () => { setIntervalMs(5000); toast('info', '刷新间隔已设为 5 秒'); } },
        { label: '暂停刷新', hint: 'Space', checked: state.paused, action: () => togglePauseUser() },
        { sep: true },
        { icon: 'settings', label: '设置…', hint: 'Ctrl+,', action: () => openDialog('settings') },
      ];
    }
    if (menu === 'view') {
      return [
        { labelOnly: true, label: '视图' },
        { label: '应用', radio: state.view === 'apps', action: () => setView('apps') },
        { label: '树', radio: state.view === 'tree', action: () => setView('tree') },
        { label: '列表', radio: state.view === 'list', action: () => setView('list') },
        { sep: true },
        { labelOnly: true, label: '行密度' },
        { label: '舒适（32 px）', radio: !state.compact, action: () => { state.compact = false; applyDensity(); if (state.page === 'processes') renderTable(); } },
        { label: '紧凑（28 px）', radio: state.compact, action: () => { state.compact = true; applyDensity(); if (state.page === 'processes') renderTable(); } },
        { sep: true },
        { label: '状态栏显示', checked: state.showStatusbar, action: () => { state.showStatusbar = !state.showStatusbar; applyStatusbar(); } },
        { icon: 'refresh', label: '重置列配置', action: () => { if (state.page !== 'processes') switchPage('processes'); resetColumns(true); } },
      ];
    }
    return [
      { icon: 'keyboard', label: '键盘快捷键', hint: 'Ctrl+/', action: () => openDialog('shortcuts') },
      { icon: 'folder', label: '诊断日志', action: () => toast('info', '诊断日志仅保存在本地；原型不写入日志文件') },
      { sep: true },
      { icon: 'info', label: '关于 WinTask', action: () => openDialog('settings', { cat: 'about' }) },
    ];
  }
  function menuHtml(menu) {
    state.menuItems = getMenu(menu);
    return state.menuItems.map((it, idx) => {
      if (it.sep) return '<div class="menu-sep"></div>';
      if (it.labelOnly) return `<div class="menu-label">${esc(it.label)}</div>`;
      const checkable = ('checked' in it) || ('radio' in it);
      const active = checkable ? !!(it.checked ?? it.radio) : false;
      const lead = checkable
        ? `<span class="mi-check ${active ? '' : 'empty'}">${active ? icon('check', 13) : ''}</span>`
        : `<span class="mi-ico">${it.icon ? icon(it.icon, 14) : ''}</span>`;
      return `<button class="menu-item" role="menuitem" data-mi="${idx}">${lead}<span>${esc(it.label)}</span>${it.hint ? `<span class="mi-hint">${esc(it.hint)}</span>` : ''}</button>`;
    }).join('');
  }
  function closeMenu() {
    const pop = $('#menuPop');
    if (pop) { pop.hidden = true; pop.innerHTML = ''; }
    const app = $('#appMenu');
    if (app) { app.hidden = true; app.innerHTML = ''; }
    $$('.menu-trigger').forEach((b) => { b.classList.remove('open'); b.setAttribute('aria-expanded', 'false'); });
    state.openMenu = null;
  }
  function toggleMenu(menu, trigger) {
    if (state.openMenu === menu) { closeMenu(); return; }
    closeMenu();
    hideCtx();
    state.openMenu = menu;
    trigger.classList.add('open');
    trigger.setAttribute('aria-expanded', 'true');
    const pop = $('#menuPop');
    pop.innerHTML = menuHtml(menu);
    pop.hidden = false;
    pop.style.left = `${Math.max(8, trigger.offsetLeft)}px`;
  }
  function getAppMenuItems() {
    return [
      { icon: 'search', label: '命令面板…', hint: 'Ctrl K', action: () => openPalette() },
      { icon: 'plus', label: '运行新任务…', action: () => openDialog('newtask') },
      { sep: true },
      { labelOnly: true, label: '视图' },
      { label: '应用（分组）', radio: state.view === 'apps', action: () => { setView('apps'); if (state.page !== 'processes') switchPage('processes'); } },
      { label: '树（父子关系）', radio: state.view === 'tree', action: () => { setView('tree'); if (state.page !== 'processes') switchPage('processes'); } },
      { label: '列表（扁平）', radio: state.view === 'list', action: () => { setView('list'); if (state.page !== 'processes') switchPage('processes'); } },
      { icon: 'columns', label: '列显示…', action: () => { if (state.page !== 'processes') switchPage('processes'); setTimeout(openColPop, 40); } },
      { icon: 'refresh', label: '重置列配置', action: () => { if (state.page !== 'processes') switchPage('processes'); resetColumns(true); } },
      { label: '始终置顶', checked: state.alwaysOnTop, action: () => { state.alwaysOnTop = !state.alwaysOnTop; toast('info', state.alwaysOnTop ? '已开启始终置顶（原型）' : '已关闭始终置顶（原型）'); } },
      { label: '舒适行密度（32 px）', radio: !state.compact, action: () => setDensity(false) },
      { label: '紧凑行密度（28 px）', radio: state.compact, action: () => setDensity(true) },
      { sep: true },
      { labelOnly: true, label: '刷新' },
      { label: '1 秒', radio: state.interval === 1000, action: () => { setIntervalMs(1000); toast('info', '刷新间隔已设为 1 秒'); } },
      { label: '2 秒', radio: state.interval === 2000, action: () => { setIntervalMs(2000); toast('info', '刷新间隔已设为 2 秒'); } },
      { label: '5 秒', radio: state.interval === 5000, action: () => { setIntervalMs(5000); toast('info', '刷新间隔已设为 5 秒'); } },
      { label: '暂停刷新', hint: 'Space', checked: state.paused, action: () => togglePauseUser() },
      { sep: true },
      { labelOnly: true, label: '外观与界面' },
      { label: '浅色主题', radio: state.themePref === 'light', action: () => applyTheme('light') },
      { label: '深色主题', radio: state.themePref === 'dark', action: () => applyTheme('dark') },
      { label: '跟随系统', radio: state.themePref === 'system', action: () => applyTheme('system') },
      { label: '状态栏显示', checked: state.showStatusbar, action: () => { state.showStatusbar = !state.showStatusbar; applyStatusbar(); } },
      { label: '经典菜单栏', checked: state.classicMenu, action: () => { state.classicMenu = !state.classicMenu; applyShell(); toast('info', state.classicMenu ? '已显示经典菜单栏' : '已隐藏经典菜单栏'); } },
      { label: '减少动效', checked: state.reduceMotion, action: () => { state.reduceMotion = !state.reduceMotion; applyMotion(); } },
      { icon: 'settings', label: '设置…', hint: 'Ctrl+,', action: () => openDialog('settings') },
      { sep: true },
      { icon: 'keyboard', label: '键盘快捷键', hint: 'Ctrl+/', action: () => openDialog('shortcuts') },
      { icon: 'folder', label: '诊断日志', action: () => toast('info', '诊断日志仅保存在本地；原型不写入日志文件') },
      { icon: 'info', label: '关于 WinTask', action: () => openDialog('settings', { cat: 'about' }) },
      { sep: true },
      { icon: 'power', label: '退出', action: () => toast('info', '原型不会退出应用；正式版按“关窗退出”设置执行') },
    ];
  }
  function appMenuHtml(items) {
    state.appMenuItems = items;
    return items.map((it, idx) => {
      if (it.sep) return '<div class="menu-sep"></div>';
      if (it.labelOnly) return `<div class="menu-label">${esc(it.label)}</div>`;
      const checkable = ('checked' in it) || ('radio' in it);
      const active = checkable ? !!(it.checked ?? it.radio) : false;
      const lead = checkable
        ? `<span class="mi-check ${active ? '' : 'empty'}">${active ? icon('check', 13) : ''}</span>`
        : `<span class="mi-ico">${it.icon ? icon(it.icon, 14) : ''}</span>`;
      return `<button class="menu-item" role="menuitem" data-ai="${idx}">${lead}<span>${esc(it.label)}</span>${it.hint ? `<span class="mi-hint">${esc(it.hint)}</span>` : ''}</button>`;
    }).join('');
  }
  function toggleAppMenu() {
    if (state.openMenu === 'app') { closeMenu(); return; }
    closeMenu();
    hideCtx();
    state.openMenu = 'app';
    const app = $('#appMenu');
    app.innerHTML = appMenuHtml(getAppMenuItems());
    app.hidden = false;
  }

  // ---- 通用上下文菜单（所有数据对象共用） ----
  function buildCtxHtml(items) {
    const out = [];
    for (const it of items) {
      if (it.sep) { out.push('<div class="ctx-sep"></div>'); continue; }
      if (it.labelOnly) { out.push(`<div class="ctx-label">${esc(it.label)}</div>`); continue; }
      if (it.submenu) {
        out.push(`<div class="ctx-item has-sub" role="menuitem" aria-haspopup="menu"><span class="ctx-ico">${it.icon ? icon(it.icon, 14) : ''}</span><span>${esc(it.label)}</span><span class="ctx-chev">${icon('chevron-right', 12)}</span><div class="ctx-submenu" role="menu">${buildCtxHtml(it.submenu)}</div></div>`);
        continue;
      }
      const id = `c${++state.ctxSeq}`;
      if (typeof it.action === 'function') state.ctxActions.set(id, it.action);
      const checkable = it.checked !== undefined;
      const lead = checkable
        ? '<span class="ctx-ico"></span>'
        : `<span class="ctx-ico">${it.icon ? icon(it.icon, 14) : ''}</span>`;
      const tail = it.hint
        ? `<span class="ctx-short">${esc(it.hint)}</span>`
        : (checkable ? `<span class="ctx-check">${it.checked ? icon('check', 13) : ''}</span>` : '');
      const attrs = `${it.disabled ? 'disabled' : ''}${it.title ? ` title="${escAttr(it.title)}"` : ''}`;
      out.push(`<button class="ctx-item ${it.danger ? 'danger' : ''}" data-ci="${id}" role="menuitem" ${attrs}>${lead}<span>${esc(it.label)}</span>${tail}</button>`);
    }
    return out.join('');
  }
  function openMenuAt(x, y, items) {
    const menu = $('#ctxMenu');
    state.ctxActions = new Map();
    state.ctxSeq = 0;
    menu.innerHTML = buildCtxHtml(items);
    menu.hidden = false;
    const rect = menu.getBoundingClientRect();
    const hasSub = items.some((it) => it.submenu);
    const maxX = window.innerWidth - rect.width - (hasSub ? 190 : 0) - 8;
    menu.style.left = `${Math.max(8, Math.min(x, Math.max(8, maxX)))}px`;
    menu.style.top = `${Math.max(8, Math.min(y, window.innerHeight - rect.height - 8))}px`;
  }
  function openMenuAtRect(el, items) {
    if (!el) return;
    const r = el.getBoundingClientRect();
    openMenuAt(r.left, r.bottom + 4, items);
  }
  function hideCtx() {
    const menu = $('#ctxMenu');
    if (menu) { menu.hidden = true; menu.innerHTML = ''; }
    state.ctxRefId = null;
    state.ctxActions = new Map();
  }

  const WINDOW_NAMES = new Set(['Blender', 'Microsoft Edge', 'ZCode', 'Code', 'Docker Desktop', 'Windows 资源管理器', 'Windows 终端', 'Spotify', 'Steam', 'Figma', 'setup.exe']);
  function hasWindow(ref) {
    const r = ref.row;
    if (r.windowTitle) return true;
    if (r.children && r.children.some((c) => c.windowTitle)) return true;
    return WINDOW_NAMES.has(r.name);
  }
  function isExplorerRef(ref) {
    return ref.row.id === 'g-explorer' || ref.row.name === 'Windows 资源管理器';
  }
  function restartExplorer() {
    openConfirm({
      title: '重新启动 Windows 资源管理器', icon: 'refresh', confirmText: '重新启动',
      bodyHtml: `<div class="confirm-row">${icon('refresh', 17)}<div>将重新启动 <b>Windows 资源管理器</b>（explorer.exe）。桌面与任务栏会短暂消失后恢复，已打开的文件窗口可能关闭。</div></div>`,
      onConfirm: () => toast('success', '已重新启动 Windows 资源管理器（原型模拟）'),
    });
  }
  function processMenuItems(id) {
    const ref = findRefById(id);
    if (!ref) return [];
    const r = ref.row;
    const isGroup = ref.kind === 'group';
    const critical = isRowCritical(ref);
    const eff = isRowEfficient(ref);
    const allPaused = r.status === '已挂起' || (isGroup && r.children.length > 0 && r.children.every((c) => c.status === '已挂起'));
    const prio = r.priority || '正常';
    const canSwitch = hasWindow(ref);
    const rowPath = r.path || (ref.group && ref.group.path) || '—';
    const hasPath = !!rowPath && rowPath !== '—';
    const items = [
      { icon: 'info', label: '详情', hint: 'Enter', action: () => openDetail(id) },
      { icon: 'monitor', label: '切换到窗口', disabled: !canSwitch, title: canSwitch ? '' : '该进程没有可见窗口', action: () => toast('success', `已切换到窗口：${r.name}（原型模拟）`) },
      { icon: 'square', label: '结束任务', hint: 'Delete', danger: true, disabled: critical, title: critical ? '受系统保护的关键进程' : '', action: () => requestEndTask() },
    ];
    if (isGroup) items.push({ icon: 'tree', label: '结束进程树', disabled: critical, title: critical ? '包含受保护的关键进程' : '', action: () => requestEndTask() });
    if (isExplorerRef(ref)) items.push({ icon: 'refresh', label: '重新启动', action: () => restartExplorer() });
    items.push(
      { icon: allPaused ? 'play' : 'pause', label: allPaused ? '恢复' : '暂停', disabled: critical, title: critical ? '受系统保护的关键进程' : '', action: () => togglePauseSelected() },
      { icon: 'zap', label: eff ? '退出效率模式' : '效率模式', disabled: critical, title: critical ? '受系统保护的关键进程' : '', action: () => toggleEfficiencySelected() },
      { icon: 'sliders', label: '设置优先级', submenu: PRIORITIES.map((p) => ({ label: p, checked: p === prio, action: () => setPrioritySelected(p) })) },
      { icon: 'cpu', label: '诊断与高级', submenu: [
        { label: '设置亲和性（0.2.0 规划）', disabled: true, title: '0.2.0 规划：需要管理员权限与 ProcessKey 校验' },
        { label: '资源值显示切换（0.2.0 规划）', disabled: true, title: '0.2.0 规划：列显示资源值百分比/实际值切换' },
        { label: '分析等待链（0.3.0 规划）', disabled: true, title: '0.3.0 规划：WCT 等待链分析' },
        { label: '创建转储文件（0.3.0 规划）', disabled: true, title: '0.3.0 规划：需要确认、保存路径与权限' },
      ] },
      { sep: true },
      { icon: 'copy', label: '复制', hint: 'Ctrl+C', action: () => copySelection() },
      { icon: 'folder', label: '打开文件位置', disabled: !hasPath, title: hasPath ? '' : '该进程没有可定位的可执行文件路径', action: () => toast('info', '已在资源管理器中定位文件位置（原型模拟）') },
    );
    return items;
  }
  function openCtxMenu(e, id) {
    const ref = findRefById(id);
    if (!ref) return;
    state.ctxRefId = id;
    openMenuAt(e.clientX, e.clientY, processMenuItems(id));
  }
  function hasColWidthOverrides() { return Object.keys(state.colWidths).length > 0; }
  function resetColumns(showToast = true) {
    state.selectedCols = new Set(PROC_COLS.map((c) => c.key));
    state.sort = { key: null, dir: 'desc' };
    state.colOrder = PROC_COLS.map((c) => c.key);
    state.colWidths = {};
    applyProcCols();
    if (state.page === 'processes') renderTable();
    if (showToast) toast('info', '已恢复默认列与列宽');
  }
  function moveColumnRel(key, targetKey, before) {
    if (key === 'name' || targetKey === 'name' || key === targetKey) return false;
    const movable = allOrderedProcCols().map((c) => c.key).filter((k) => k !== 'name' && k !== key);
    const idx = movable.indexOf(targetKey);
    if (idx < 0) return false;
    movable.splice(before ? idx : idx + 1, 0, key);
    state.colOrder = ['name', ...movable];
    return true;
  }
  function moveColumnByVisible(key, delta) {
    const visible = orderedProcCols().filter((c) => !c.locked).map((c) => c.key);
    const i = visible.indexOf(key);
    const j = i + delta;
    if (i < 0 || j < 0 || j >= visible.length) return false;
    const target = visible[j];
    if (!moveColumnRel(key, target, delta < 0)) return false;
    applyProcCols();
    renderTable();
    const focusBtn = $(`#procHead .hcell[data-col="${key}"] .h-sort`);
    if (focusBtn) focusBtn.focus({ preventScroll: true });
    return true;
  }
  function openColPop(anchor) {
    const pop = $('#colPop');
    if (!pop) return;
    pop.innerHTML = `<div class="col-pop-title"><span>显示列</span><span>名称列固定</span></div>
      ${allOrderedProcCols().map((c) => `<button class="col-opt ${c.locked ? 'locked' : ''}" role="menuitemcheckbox" aria-checked="${state.selectedCols.has(c.key)}" ${c.locked ? 'data-locked="1"' : `data-col-toggle="${c.key}"`}><span>${esc(c.label)}</span><span class="col-check">${icon('check', 11)}</span></button>`).join('')}
      <div class="col-foot"><span class="col-note">拖动列头换位 · 拖动边界调宽</span><button class="btn ghost sm" data-col-reset>恢复默认</button></div>`;
    pop.hidden = false;
    const btn = anchor || $('#colsBtn');
    const r = btn.getBoundingClientRect();
    const rect = pop.getBoundingClientRect();
    pop.style.left = `${Math.max(8, Math.min(r.right - rect.width, window.innerWidth - rect.width - 8))}px`;
    pop.style.top = `${r.bottom + 6}px`;
  }
  function closeColPop() { const pop = $('#colPop'); if (pop) pop.hidden = true; }
  function toggleCol(key) {
    if (!key || key === 'name') return;
    if (state.selectedCols.has(key)) {
      if (state.selectedCols.size <= 1) return;
      state.selectedCols.delete(key);
      if (state.sort.key === key) state.sort = { key: null, dir: 'desc' };
    } else state.selectedCols.add(key);
    applyProcCols();
    if (state.page === 'processes') renderTable();
    openColPop($('#colsBtn'));
  }

  // ------------------------------------------------------------------------
  // 15. 对话框（确认 / 新任务 / 设置 / 快捷键）
  // ------------------------------------------------------------------------
  function openConfirm(opts) {
    openDialog('confirm', {
      title: opts.title || '确认', icon: opts.icon || 'alert', danger: !!opts.danger,
      bodyHtml: opts.bodyHtml || '', confirmText: opts.confirmText || '确定', onConfirm: opts.onConfirm,
    });
  }
  function openInfo(title, bodyHtml, iconName = 'info') {
    openDialog('info', { title, bodyHtml, icon: iconName });
  }
  function diagnosticText() {
    return [
      'WinTask 0.1.0（全功能交互原型，非发布构建）',
      `页面：${PAGE_TITLES[state.page] || state.page}`,
      `主题：${state.themePref} · 行密度：${state.compact ? '紧凑 28 px' : '舒适 32 px'}`,
      `采样：${state.interval / 1000} 秒 · ${state.paused ? '已暂停' : '实时'} · 标准权限`,
      '显示：1600×1000 @ 100%（原型窗口）',
      '系统：Windows 11 23H2 (22631.4460) x64（模拟）',
      '已脱敏：不含用户名、路径、命令行、网络地址或令牌。',
    ].join('\n');
  }
  function openDialog(type, opts = {}) {
    closeMenu(); hideCtx(); closeColPop();
    state.lastFocus = document.activeElement;
    state.dialog = { type, cat: opts.cat || 'appearance', ...opts };
    renderDialog();
    const ov = $('#overlay');
    ov.hidden = false;
    ['#content', '#statusbar', '#menubar', '.tabbar', '.titlebar', '#appMenu'].forEach((sel) => { const el = $(sel); if (el) el.inert = true; });
    setTimeout(() => {
      const el = ov.querySelector('[data-autofocus]') || ov.querySelector('button, input');
      if (el) el.focus({ preventScroll: true });
    }, 0);
  }
  function closeDialog() {
    state.dialog = null;
    const ov = $('#overlay');
    if (ov) { ov.hidden = true; ov.innerHTML = ''; ov.classList.remove('palette-overlay'); }
    ['#content', '#statusbar', '#menubar', '.tabbar', '.titlebar', '#appMenu'].forEach((sel) => { const el = $(sel); if (el) el.inert = false; });
    if (state.lastFocus && state.lastFocus.isConnected) { try { state.lastFocus.focus({ preventScroll: true }); } catch { /* ignore */ } }
    state.lastFocus = null;
  }

  function renderDialog() {
    const ov = $('#overlay');
    const d = state.dialog;
    if (!d) return;
    ov.classList.toggle('palette-overlay', d.type === 'palette');
    if (d.type === 'palette') {
      state.palette = { query: '', index: 0, items: [] };
      ov.innerHTML = `<div class="palette" role="dialog" aria-modal="true" aria-label="命令面板">
        <div class="palette-box">
          <div class="palette-input-row">${icon('search', 17)}<input id="paletteInput" data-autofocus type="text" placeholder="搜索页面、操作、设置或进程…" autocomplete="off" spellcheck="false" aria-label="搜索命令"><span class="kbd">Esc</span></div>
          <div class="palette-list" id="paletteList" role="listbox" aria-label="命令列表"></div>
          <div class="palette-foot"><span><span class="kbd">↑</span><span class="kbd">↓</span> 选择</span><span><span class="kbd">Enter</span> 执行</span><span><span class="kbd">Esc</span> 关闭</span></div>
        </div>
      </div>`;
      renderPalette();
      return;
    }
    if (d.type === 'info') {
      ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" aria-labelledby="dlgTitle">
        <div class="dialog-head"><h3 id="dlgTitle">${icon(d.icon || 'info', 17)}${esc(d.title)}</h3><button class="icon-btn" data-dialog-close aria-label="关闭">${icon('x')}</button></div>
        <div class="dialog-body">${d.bodyHtml}</div>
        <div class="dialog-foot"><button class="btn primary" data-dialog-close data-autofocus>知道了</button></div>
      </div>`;
      return;
    }
    if (d.type === 'confirm') {
      ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" aria-labelledby="dlgTitle">
        <div class="dialog-head"><h3 id="dlgTitle">${icon(d.icon || 'alert', 17, d.danger ? 'color:var(--danger)' : '')}${esc(d.title)}</h3><button class="icon-btn" data-dialog-close aria-label="关闭">${icon('x')}</button></div>
        <div class="dialog-body">${d.bodyHtml}</div>
        <div class="dialog-foot"><button class="btn" data-dialog-close data-autofocus>取消</button><button class="btn ${d.danger ? 'danger' : 'primary'}" data-dialog-action="confirm">${esc(d.confirmText || '确定')}</button></div>
      </div>`;
      return;
    }
    if (d.type === 'newtask') {
      ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" aria-labelledby="dlgTitle">
        <div class="dialog-head"><h3 id="dlgTitle">${icon('plus', 17)}运行新任务</h3><button class="icon-btn" data-dialog-close aria-label="关闭">${icon('x')}</button></div>
        <form id="newTaskForm" style="display:contents">
          <div class="dialog-body">
            <p class="form-hint">以标准权限创建新进程。原型不会真正启动程序，只会在进程列表中添加一条模拟记录。</p>
            <div>
              <input class="input" id="newTaskInput" data-autofocus placeholder="例如：notepad.exe 或 C:\\Windows\\System32\\cmd.exe" autocomplete="off" spellcheck="false" aria-label="程序或命令">
              <div class="field-error" id="newTaskError">请输入要运行的程序或命令。</div>
            </div>
          </div>
          <div class="dialog-foot"><button type="button" class="btn" data-dialog-close>取消</button><button type="submit" class="btn primary">确定</button></div>
        </form>
      </div>`;
      return;
    }
    if (d.type === 'shortcuts') {
      const rows = [
        ['Ctrl+K', '打开命令面板'], ['Ctrl+1 … 6', '切换标签页'], ['Ctrl+Tab / Ctrl+Shift+Tab', '下一 / 上一标签页'],
        ['Ctrl+F', '聚焦进程搜索'], ['F5', '立即刷新快照'], ['Space', '暂停 / 继续刷新'],
        ['Ctrl+A', '全选当前视图进程行'], ['Ctrl+C', '复制选中行（TSV）'], ['Delete / Alt+E', '结束任务（按确认策略）'],
        ['Enter', '打开详情 Sheet'], ['↑ / ↓ / Home / End', '移动选中行'], ['Ctrl / Shift + 单击', '多选 / 范围选择'],
        ['Esc', '关闭 Sheet / 对话框 / 取消选择'], ['Ctrl+,', '打开设置'], ['Ctrl+/', '打开快捷键面板'],
        ['Alt+F / O / V / H', '打开应用菜单 / 经典菜单'],
        ['← / → / Home', '调整列宽 / 复位（分隔条聚焦）'], ['Alt+Shift+← / →', '移动当前列（列头聚焦，0.2.0）'],
        ['↑ / ↓ / Home', '调整底部 Sheet 高度 / 复位（拖拽条聚焦）'],
      ];
      ov.innerHTML = `<div class="dialog shortcuts-dialog" role="dialog" aria-modal="true" aria-labelledby="dlgTitle">
        <div class="dialog-head"><h3 id="dlgTitle">${icon('keyboard', 17)}键盘快捷键</h3><button class="icon-btn" data-dialog-close aria-label="关闭">${icon('x')}</button></div>
        <div class="dialog-body">
          <div class="sc-grid">${rows.map(([k, v]) => `<div class="sc-row"><span>${esc(v)}</span><span class="sc-keys">${k.split(' / ').map((part) => `<span class="kbd">${esc(part)}</span>`).join('')}</span></div>`).join('')}</div>
          <p class="form-hint">原型已实现核心键盘操作；全局热键 Ctrl+Alt+Esc 与输入法优先级在正式版处理。</p>
        </div>
        <div class="dialog-foot"><button class="btn primary" data-dialog-close data-autofocus>知道了</button></div>
      </div>`;
      return;
    }
    // settings
    const cats = [['appearance', 'sun', '外观'], ['startup', 'power', '启动与后台'], ['components', 'apps', '组件'], ['refresh', 'refresh', '刷新'], ['permission', 'shield', '权限'], ['language', 'info', '语言'], ['about', 'info', '关于']];
    const cat = d.cat || 'appearance';
    ov.innerHTML = `<div class="dialog settings-dialog" role="dialog" aria-modal="true" aria-labelledby="dlgTitle">
      <div class="dialog-head"><h3 id="dlgTitle">设置</h3><button class="icon-btn" data-dialog-close aria-label="关闭">${icon('x')}</button></div>
      <div class="settings-body">
        <nav class="settings-nav" aria-label="设置分类">${cats.map(([k, ic, l]) => `<button class="snav ${cat === k ? 'active' : ''}" data-settings-cat="${k}">${icon(ic, 14)}${l}</button>`).join('')}</nav>
        <div class="settings-panel" id="settingsPanel">${settingsPanelHtml(cat)}</div>
      </div>
      <div class="dialog-foot"><span class="foot-note">更改即时生效 · 原型设置不会持久化</span><button class="btn primary" data-dialog-close data-autofocus>完成</button></div>
    </div>`;
  }

  function settingsPanelHtml(cat) {
    if (cat === 'appearance') {
      const themeOpts = [['light', '浅色'], ['dark', '深色'], ['system', '跟随系统']];
      const densOpts = [['comfortable', '舒适 32 px'], ['compact', '紧凑 28 px']];
      return `<h4 class="sp-title">外观</h4><p class="sp-desc">主题、密度与强调色即时生效；正式版将持久化并支持系统高对比度主题。</p>
        <div class="set-row"><div class="set-info"><div class="set-label">主题</div><div class="set-sub">浅色、深色或跟随 Windows 系统设置。</div></div><div class="set-ctl"><div class="seg small">${themeOpts.map(([k, l]) => `<button class="${state.themePref === k ? 'active' : ''}" data-theme-opt="${k}">${l}</button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">行密度</div><div class="set-sub">进程表行高：舒适 32 px，紧凑 28 px。</div></div><div class="set-ctl"><div class="seg small">${densOpts.map(([k, l]) => `<button class="${(state.compact ? 'compact' : 'comfortable') === k ? 'active' : ''}" data-density-opt="${k}">${l}</button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">强调色</div><div class="set-sub">仅用于焦点、选中与主按钮；不用于热图语义色。</div></div><div class="set-ctl"><div class="swatches">${Object.entries(ACCENTS).map(([k, a]) => `<button class="swatch ${state.accent === k ? 'sel' : ''}" data-accent-opt="${k}" title="${a.name}" aria-label="${a.name}" style="background:${a.light}"></button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">状态栏显示</div><div class="set-sub">显示底部采样状态、权限徽标与主操作按钮。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.showStatusbar}" data-switch="statusbar" aria-label="状态栏显示"></button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">经典菜单栏</div><div class="set-sub">显示传统“文件 / 选项 / 查看 / 帮助”菜单栏，保留旧版肌肉记忆；默认隐藏，由命令面板与 ⋯ 应用菜单承载。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.classicMenu}" data-switch="classicmenu" aria-label="经典菜单栏"></button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">减少动效</div><div class="set-sub">关闭过渡与动画；正式版同时遵守系统 prefers-reduced-motion。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.reduceMotion}" data-switch="motion" aria-label="减少动效"></button></div></div>
        <div class="note-box">${icon('info', 14)}<span>原型为展示效果包含少量演示颜色与模拟数据；正式实现全部使用 Shadcn 语义 token 与 AwAUI 组件。</span></div>`;
    }
    if (cat === 'startup') {
      const pages = [['processes', '进程'], ['performance', '性能']];
      return `<h4 class="sp-title">启动与后台</h4><p class="sp-desc">控制 WinTask 的启动方式、默认页面与后台行为。默认关窗即退出；托盘与全局热键为 0.1.0 可选组件。</p>
        <div class="set-row"><div class="set-info"><div class="set-label">登录 Windows 时启动</div><div class="set-sub">在托盘中静默启动，不自动打开主窗口；需要先在“组件”中启用托盘图标。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.startupWithWindows}" data-switch="launchLogin" aria-label="登录 Windows 时启动"></button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">默认页面</div><div class="set-sub">启动后默认显示的页面；可从进程或性能开始。</div></div><div class="set-ctl"><div class="seg small" role="group" aria-label="默认页面">${pages.map(([k, l]) => `<button class="${state.defaultPage === k ? 'active' : ''}" data-default-page="${k}">${l}</button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">关闭窗口行为</div><div class="set-sub">默认关闭窗口即退出；选择“保留在托盘”后，隐藏窗口时采样与历史按后台节拍继续。</div></div><div class="set-ctl"><div class="seg small" role="group" aria-label="关闭窗口行为"><button class="${!state.closeToTray ? 'active' : ''}" data-close-behavior="exit">退出应用</button><button class="${state.closeToTray ? 'active' : ''}" data-close-behavior="tray">保留在托盘</button></div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">后台刷新间隔</div><div class="set-sub">窗口隐藏或失焦时自动降为 5 秒；前台间隔在“刷新”中设置。</div></div><div class="set-ctl"><span class="badge">5 秒 · 自动</span></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">全局热键</div><div class="set-sub">显示或隐藏 WinTask：<span class="kbd">Ctrl</span> <span class="kbd">Alt</span> <span class="kbd">Esc</span>；与系统/输入法冲突时以系统优先。</div></div><div class="set-ctl"><button class="btn sm" data-open-shortcuts>查看快捷键</button><button class="switch" role="switch" aria-checked="${state.globalHotkey}" data-switch="globalHotkey" aria-label="全局热键"></button></div></div>
        <div class="note-box">${icon('info', 14)}<span>默认关窗即退出；托盘、全局热键与登录启动均为可选（0.1.0 范围）。WinTask 不安装常驻服务或驱动，也不会在未授权时开机启动。</span></div>`;
    }
    if (cat === 'components') {
      const trayModes = [['panel', '快捷面板'], ['menu', '菜单']];
      const openModes = [['last', '保留当前页面'], ['processes', '总是进程页']];
      const warns = [60, 70, 80];
      const crits = [80, 90, 95];
      return `<h4 class="sp-title">组件</h4><p class="sp-desc">托盘、桌面与任务栏监控。WinTask 不安装常驻服务或驱动；托盘与热键为 0.1.0 可选组件，桌面/任务栏监控为规划预览。</p>
        <div class="set-group-title">托盘</div>
        <div class="set-row"><div class="set-info"><div class="set-label">显示托盘图标</div><div class="set-sub">关闭后 WinTask 仍在后台运行，采样与历史不受影响。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.trayIcon}" data-switch="trayIcon" aria-label="显示托盘图标"></button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">托盘图标样式</div><div class="set-sub">实时 CPU 占用；按阈值变色：偏高琥珀色、严重红色（奔跑除外）。</div></div><div class="set-ctl"><span class="badge primary">实时 CPU 占用</span></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">悬停卡片</div><div class="set-sub">指针停留在托盘图标时显示 CPU、内存、GPU 与网络实时读数；关闭后显示系统提示。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.trayHoverCard}" data-switch="trayHoverCard" aria-label="悬停卡片"></button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">右键单击托盘图标</div><div class="set-sub">快捷面板显示实时读数、占用最高的进程与常用操作；菜单仅列出常用操作。</div></div><div class="set-ctl"><div class="seg small" role="group" aria-label="右键单击托盘图标">${trayModes.map(([k, l]) => `<button class="${state.trayRightClick === k ? 'active' : ''}" data-tray-menu="${k}">${l}</button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">关闭窗口时保留在托盘</div><div class="set-sub">隐藏期间历史记录与采样按后台 5 秒节拍继续。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.closeToTray}" data-switch="closeToTray" aria-label="关闭窗口时保留在托盘"></button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">从托盘打开</div><div class="set-sub">通过托盘或快捷键重新打开窗口时生效。</div></div><div class="set-ctl"><div class="seg small" role="group" aria-label="从托盘打开">${openModes.map(([k, l]) => `<button class="${state.trayOpenBehavior === k ? 'active' : ''}" data-tray-open="${k}">${l}</button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">后台常驻时的刷新间隔</div><div class="set-sub">间隔越长后台开销越低，但新进程规则与历史采样相应延后。</div></div><div class="set-ctl"><span class="badge">每 5 秒 · 自动</span></div></div>
        <div class="set-group-title">桌面监控 <span class="badge primary" style="margin-left:6px">规划预览 0.2.0+</span></div>
        <div class="set-row"><div class="set-info"><div class="set-label">桌面监控</div><div class="set-sub">在桌面上以小窗口显示所选读数；双击打开 WinTask，右键单击打开菜单。不在 0.1.0 范围。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.desktopWidget}" data-switch="desktopWidget" aria-label="桌面监控"></button></div></div>
        <div class="set-group-title">任务栏监控 <span class="badge primary" style="margin-left:6px">规划预览 0.2.0+</span></div>
        <div class="set-row"><div class="set-info"><div class="set-label">任务栏监控</div><div class="set-sub">在任务栏上显示所选读数；单击显示或隐藏窗口，右键单击打开面板。不在 0.1.0 范围。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.taskbarWidget}" data-switch="taskbarWidget" aria-label="任务栏监控"></button></div></div>
        <div class="set-group-title">阈值</div>
        <div class="set-row"><div class="set-info"><div class="set-label">偏高阈值</div><div class="set-sub">托盘图标与桌面/任务栏监控变为琥珀色的 CPU 占用阈值。</div></div><div class="set-ctl"><div class="seg small" role="group" aria-label="偏高阈值">${warns.map((v) => `<button class="${state.alertWarn === v ? 'active' : ''}" data-threshold="warn" data-value="${v}">${v}%</button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">严重阈值</div><div class="set-sub">托盘图标与桌面/任务栏监控变为红色的 CPU 占用阈值。</div></div><div class="set-ctl"><div class="seg small" role="group" aria-label="严重阈值">${crits.map((v) => `<button class="${state.alertCrit === v ? 'active' : ''}" data-threshold="crit" data-value="${v}">${v}%</button>`).join('')}</div></div></div>
        <div class="note-box">${icon('shield', 14)}<span>阈值仅用于托盘图标与桌面/任务栏监控着色，不改变进程表热图档位。WinTask 不安装常驻特权服务或驱动；需要管理员的操作按次通过 UAC Helper 执行。</span></div>`;
    }
    if (cat === 'refresh') {
      const ints = [[1000, '1 秒'], [2000, '2 秒'], [5000, '5 秒']];
      return `<h4 class="sp-title">刷新</h4><p class="sp-desc">采样节拍与图表窗口。UI 只拉取最新不可变快照，不阻塞渲染。</p>
        <div class="set-row"><div class="set-info"><div class="set-label">前台刷新间隔</div><div class="set-sub">窗口可见且聚焦时的快照节拍，默认 1 秒。</div></div><div class="set-ctl"><div class="seg small">${ints.map(([ms, l]) => `<button class="${state.interval === ms ? 'active' : ''}" data-interval-opt="${ms}">${l}</button>`).join('')}</div></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">后台刷新间隔</div><div class="set-sub">窗口失焦或最小化时自动降为 5 秒；原型仅演示前台节拍。</div></div><div class="set-ctl"><span class="badge">5 秒 · 自动</span></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">暂停刷新</div><div class="set-sub">暂停采样更新，保留最后一帧快照；可按 Space 或 F5 立即刷新。</div></div><div class="set-ctl"><button class="switch" role="switch" aria-checked="${state.paused}" data-switch="paused" aria-label="暂停刷新"></button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">图表时间窗口</div><div class="set-sub">性能页所有图表默认显示最近 60 秒。</div></div><div class="set-ctl"><span class="badge">60 秒</span></div></div>
        <div class="note-box">${icon('info', 14)}<span>正式版中不可见或最小化时停止图表动画与高频绘制；数值与图表走 paint-only 路径，不触发组件重建。</span></div>`;
    }
    if (cat === 'permission') {
      return `<h4 class="sp-title">权限</h4><p class="sp-desc">默认以标准权限运行；需要管理员的操作按次请求 UAC，不安装常驻服务或驱动。</p>
        <div class="perm-card"><span class="perm-ico">${icon('shield', 16)}</span><div><b>当前权限：标准权限</b><p>可查看全部进程与性能数据；结束关键系统进程、修改受保护服务等操作会被禁止或置灰。</p></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">以管理员身份重启</div><div class="set-sub">正式版会通过系统 UAC 提权并保持当前页面与列配置。</div></div><div class="set-ctl"><button class="btn" data-admin-restart>${icon('shield', 14)}以管理员身份重启</button></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">替换 Windows 任务管理器</div><div class="set-sub">写入 IFEO Debugger 前需 UAC、自检与备份；默认关闭，可一键恢复。原型不修改注册表。</div></div><div class="set-ctl"><span class="badge" style="margin-right:6px">默认关闭</span><button class="switch" role="switch" aria-checked="false" disabled aria-label="替换 Windows 任务管理器"></button></div></div>
        <div class="note-box">${icon('shield', 14)}<span>UAC Helper 通过命名管道 <span class="mono">\\.\pipe\WinTask.Helper.&lt;sessionId&gt;.&lt;nonce&gt;</span> 通信：显式 ACL、PIPE_REJECT_REMOTE_CLIENTS、校验调用者映像与签名、单命令白名单、执行后退出。破坏性操作不自动重试。</span></div>`;
    }
    if (cat === 'language') {
      return `<h4 class="sp-title">语言</h4><p class="sp-desc">界面文案走资源系统；进程名、路径与命令行保持原文，不翻译。</p>
        <div class="set-row"><div class="set-info"><div class="set-label">界面语言</div><div class="set-sub">zh-CN 默认跟随系统，en-US 作为兜底；正式版提供切换。</div></div><div class="set-ctl"><span class="badge">简体中文</span></div></div>
        <div class="set-row"><div class="set-info"><div class="set-label">数字与单位</div><div class="set-sub">容量按 1024 进制；百分比 1 位小数；温度整数 °C。原型使用 zh-CN 格式。</div></div><div class="set-ctl"><span class="badge">zh-CN</span></div></div>
        <div class="note-box">${icon('info', 14)}<span>原型仅演示简体中文界面；0.1.0 正式版提供 zh-CN 与 en-US 资源与切换。</span></div>`;
    }
    return `<div class="about-hero">
        <img class="brand-logo" src="../assets/branding/wintask-icon.svg" alt="" aria-hidden="true">
        <div><b>WinTask</b><span>0.1.0 · 全功能交互原型（非发布构建）</span></div>
      </div>
      <div class="about-badges"><span class="badge">MIT License</span><span class="badge">C# 15 / .NET 11</span><span class="badge">NativeAOT</span><span class="badge">AwAUI + Shadcn</span><span class="badge success">${icon('check', 11)}零遥测 · 默认离线</span></div>
      <div class="set-row"><div class="set-info"><div class="set-label">版本与更新</div><div class="set-sub">0.1.0 · 原型构建 2026-12-20；开发期统一名称 WinTask，发布版将使用 EV 签名与手动更新验签。</div></div><div class="set-ctl"><button class="btn sm" data-check-update>${icon('refresh', 13)}检查更新</button></div></div>
      <div class="set-row"><div class="set-info"><div class="set-label">诊断信息</div><div class="set-sub">复制版本、运行状态、显示与当前页面，便于粘贴到问题报告；不包含用户名、路径、命令行或网络地址。</div></div><div class="set-ctl"><button class="btn sm" data-copy-diag>${icon('copy', 13)}复制诊断信息</button></div></div>
      <div class="set-row"><div class="set-info"><div class="set-label">开源地址</div><div class="set-sub">github.com/wintask/wintask（占位，未配置远程仓库）</div></div><div class="set-ctl"><button class="btn sm" data-link="github">${icon('external', 13)}打开仓库</button></div></div>
      <div class="set-row"><div class="set-info"><div class="set-label">许可证</div><div class="set-sub">MIT License © 2026 WinTask contributors</div></div><div class="set-ctl"><button class="btn sm" data-show-license>查看许可证</button></div></div>
      <div class="set-row"><div class="set-info"><div class="set-label">第三方组件</div><div class="set-sub">AwAUI、Shadcn UI、Tailwind CSS、Lucide、Microsoft.Data.Sqlite（0.3.0）。</div></div><div class="set-ctl"><button class="btn sm" data-show-thirdparty>查看声明</button></div></div>
      <div class="set-row"><div class="set-info"><div class="set-label">日志</div><div class="set-sub">仅保存在本机，不记录命令行、凭据、用户名、URL 参数或文件内容；公开前请检查路径中的用户名。</div></div><div class="set-ctl"><button class="btn sm" data-open-logs>${icon('folder', 13)}打开日志文件夹</button></div></div>
      <div class="set-row"><div class="set-info"><div class="set-label">首次启动引导</div><div class="set-sub">重新查看常用设置与使用提示。</div></div><div class="set-ctl"><button class="btn sm" data-show-guide>打开引导</button></div></div>
      <div class="note-box">${icon('info', 14)}<span>产品原则：性能优先、功能分层延迟；UI 永不等待；不可用不显示 0；默认安全；单文件；完全免费开源。详见 docs/wintask-ui-ux-spec.md 等文档。</span></div>`;
  }

  function submitNewTask() {
    const input = $('#newTaskInput');
    if (!input) return;
    const val = input.value.trim();
    const err = $('#newTaskError');
    if (!val) {
      input.classList.add('invalid');
      if (err) err.classList.add('show');
      input.focus();
      return;
    }
    const cleaned = val.replace(/^"|"$/g, '');
    const name = cleaned.split(/[\\/]/).pop() || cleaned;
    const id = `g-task-${Date.now()}`;
    const now = new Date();
    GROUPS.push({
      id, name, icon: 'generic', extraCount: 1, status: '',
      desc: '通过“运行新任务”创建（原型模拟）', path: cleaned, cmd: val, pid: 12000 + Math.floor(Math.random() * 3000),
      publisher: '—', parent: 'explorer.exe', user: PROJECT_DEFAULT_USER, start: dateTimeStr(now),
      threads: 8, handles: 120, priority: '正常', integrity: '中', session: 1, cpuSet: '0–15', arch: 'x64',
      overhead: { cpu: 1.2, mem: 56.4, disk: 0.1, net: 0, gpu: 0.2 }, children: [],
    });
    recalc();
    closeDialog();
    state.search = '';
    const si = $('#searchInput'); if (si) si.value = '';
    state.sort = { key: null, dir: 'desc' };
    if (state.page !== 'processes') switchPage('processes');
    selectOnly(id);
    renderTable();
    toast('success', `已启动新任务：${name}（原型模拟）`);
    requestAnimationFrame(() => { const el = $(`#procBody .proc-row[data-id="${id}"]`); if (el) el.scrollIntoView({ block: 'nearest' }); });
  }

  // ------------------------------------------------------------------------
  // 15b. 命令面板（Ctrl+K）
  // ------------------------------------------------------------------------
  const PAGE_ICONS = { processes: 'apps', performance: 'cpu', services: 'server', startup: 'rocket', connections: 'plug', history: 'history' };

  function openPalette() { openDialog('palette'); }
  function openHistoryProcess(t) {
    const ref = t && t.procId ? findRefById(t.procId) : null;
    if (!ref) { toast('info', '该进程已不在当前快照中'); return; }
    switchPage('processes');
    state.search = '';
    const si = $('#searchInput'); if (si) si.value = '';
    state.expanded.add(ref.group.id);
    selectOnly(ref.id);
    renderTable();
    openDetail(ref.id);
  }
  function gotoProcessRow(groupId, rowId) {
    switchPage('processes');
    const ref = findRefById(rowId);
    if (!ref) { toast('info', '该进程已不在当前快照中'); return; }
    state.search = '';
    const si = $('#searchInput'); if (si) si.value = '';
    if (ref.kind === 'group') state.expanded.add(groupId); else state.expanded.add(ref.group.id);
    selectOnly(rowId);
    renderTable();
    const el = $(`#procBody .proc-row[data-id="${rowId}"]`);
    if (el) { el.scrollIntoView({ block: 'center' }); el.focus({ preventScroll: true }); }
  }
  function paletteCommands() {
    const q = state.palette.query.trim().toLowerCase();
    const base = [];
    PAGES.forEach((p, i) => base.push({ group: '页面', icon: PAGE_ICONS[p], label: PAGE_TITLES[p], sub: `Ctrl+${i + 1}`, keywords: p, run: () => switchPage(p) }));
    base.push({ group: '操作', icon: 'plus', label: '运行新任务…', run: () => openDialog('newtask') });
    base.push({ group: '操作', icon: state.paused ? 'play' : 'pause', label: state.paused ? '继续刷新' : '暂停刷新', hint: 'Space', run: () => togglePauseUser() });
    base.push({ group: '操作', icon: 'refresh', label: '立即刷新快照', hint: 'F5', run: () => { tick(true); toast('info', '已刷新快照'); } });
    base.push({ group: '操作', icon: currentIsDark() ? 'sun' : 'moon', label: currentIsDark() ? '切换到浅色主题' : '切换到深色主题', run: () => applyTheme(currentIsDark() ? 'light' : 'dark') });
    base.push({ group: '操作', icon: 'columns', label: '列显示…', run: () => { if (state.page !== 'processes') switchPage('processes'); setTimeout(openColPop, 60); } });
    base.push({ group: '操作', icon: 'zap', label: '切换效率模式（选中进程）', run: () => { if (state.page !== 'processes' || state.selected.size === 0) { toast('info', '请先在进程页选择进程'); return; } toggleEfficiencySelected(); } });
    Object.entries(HIST_METRICS).forEach(([k, m]) => base.push({ group: '性能', icon: m.icon, label: `性能 · ${m.short}`, sub: '打开性能页', run: () => { perfState.resource = k; perfState.tab = 'overview'; switchPage('performance'); } }));
    base.push({ group: '性能', icon: 'gpu', label: '性能 · GPU 1（核显）', sub: '打开性能页', run: () => { perfState.resource = 'gpu1'; perfState.tab = 'overview'; switchPage('performance'); } });
    base.push({ group: '性能', icon: 'battery', label: '性能 · 电池', sub: '打开性能页', run: () => { perfState.resource = 'battery'; perfState.tab = 'overview'; switchPage('performance'); } });
    base.push({ group: '设置', icon: 'settings', label: '打开设置', hint: 'Ctrl+,', run: () => openDialog('settings') });
    base.push({ group: '设置', icon: 'keyboard', label: '键盘快捷键', hint: 'Ctrl+/', run: () => openDialog('shortcuts') });
    base.push({ group: '设置', icon: 'columns', label: state.classicMenu ? '隐藏经典菜单栏' : '显示经典菜单栏', run: () => { state.classicMenu = !state.classicMenu; applyShell(); toast('info', state.classicMenu ? '已显示经典菜单栏' : '已隐藏经典菜单栏'); } });
    base.push({ group: '设置', icon: 'sliders', label: state.compact ? '使用舒适行密度（32 px）' : '使用紧凑行密度（28 px）', run: () => setDensity(!state.compact) });
    base.push({ group: '设置', icon: 'columns', label: '打开列显示', run: () => { if (state.page !== 'processes') switchPage('processes'); setTimeout(openColPop, 60); } });
    base.push({ group: '设置', icon: 'info', label: '关于 WinTask', run: () => openDialog('settings', { cat: 'about' }) });
    if (q) {
      let n = 0;
      for (const g of GROUPS) {
        if (n >= 6) break;
        for (const ch of g.children) {
          if (n >= 6) break;
          if ((ch.name || '').toLowerCase().includes(q)) {
            base.push({ group: '进程', appIcon: ch.icon || g.icon || 'generic', label: ch.name, sub: `PID ${ch.pid ?? '—'} · ${g.name}`, keywords: g.name, run: () => gotoProcessRow(g.id, ch.id) });
            n++;
          }
        }
        if (n < 6 && (g.name || '').toLowerCase().includes(q)) {
          base.push({ group: '进程', appIcon: g.icon || 'generic', label: g.name, sub: `PID ${g.pid ?? '—'} · 应用分组`, run: () => gotoProcessRow(g.id, g.id) });
          n++;
        }
      }
    }
    return base.filter((it) => {
      if (!q) return true;
      return [it.label, it.sub, it.hint, it.keywords, it.group].some((x) => x != null && String(x).toLowerCase().includes(q));
    });
  }
  function renderPalette() {
    const list = $('#paletteList');
    if (!list) return;
    const items = paletteCommands();
    state.palette.items = items;
    if (!items.length) {
      list.innerHTML = '<div class="pal-empty">没有匹配的命令或进程<br><span style="color:var(--muted-2)">试试搜索页面、操作、设置或进程名称</span></div>';
      return;
    }
    state.palette.index = clamp(state.palette.index, 0, items.length - 1);
    let html = '';
    let lastGroup = null;
    items.forEach((it, idx) => {
      if (it.group !== lastGroup) { html += `<div class="pal-group">${esc(it.group)}</div>`; lastGroup = it.group; }
      const active = idx === state.palette.index;
      const ico = it.appIcon ? appIcon(it.appIcon, 16) : icon(it.icon || 'search', 13);
      html += `<button class="pal-item ${active ? 'active' : ''}" data-pal-index="${idx}" role="option" aria-selected="${active}"><span class="pal-ico">${ico}</span><span class="pal-label">${esc(it.label)}</span>${it.sub ? `<span class="pal-sub">${esc(it.sub)}</span>` : ''}${it.hint ? `<span class="pal-hint">${esc(it.hint)}</span>` : ''}</button>`;
    });
    list.innerHTML = html;
    const activeEl = list.querySelector('.pal-item.active');
    if (activeEl) activeEl.scrollIntoView({ block: 'nearest' });
  }
  function runPaletteItem(it) {
    closeDialog();
    if (it && typeof it.run === 'function') it.run();
  }

  // ------------------------------------------------------------------------
  // 15b. 拖拽交互（列宽 / 列换位 / Sheet / 性能侧栏）
  // ------------------------------------------------------------------------
  function showDragTip(text, x, y) {
    if (!dragTipEl) {
      dragTipEl = document.createElement('div');
      dragTipEl.className = 'drag-tip';
      dragTipEl.setAttribute('aria-hidden', 'true');
      document.body.appendChild(dragTipEl);
    }
    dragTipEl.textContent = text;
    dragTipEl.classList.add('show');
    updateDragTip(dragTipEl, x, y, text);
    return dragTipEl;
  }
  function updateDragTip(el, x, y, text) {
    if (!el) return;
    if (text != null) el.textContent = text;
    el.style.left = `${Math.min(window.innerWidth - 84, Math.max(8, x + 14))}px`;
    el.style.top = `${Math.min(window.innerHeight - 30, Math.max(8, y + 16))}px`;
  }
  function hideDragTip(el) { const t = el || dragTipEl; if (t) t.classList.remove('show'); }

  function resetColWidth(key) {
    const col = procCol(key);
    if (!col) return;
    delete state.colWidths[key];
    applyProcCols();
    const h = $(`#procHead .col-resize[data-resize="${key}"]`);
    if (h) {
      const defW = col.key === 'name' ? col.min : col.width;
      h.setAttribute('aria-valuenow', String(Math.round(defW)));
    }
  }
  function startColResize(e, handle) {
    const key = handle.dataset.resize;
    const col = procCol(key);
    if (!col || state.dragActive) return;
    e.preventDefault();
    e.stopPropagation();
    const cell = handle.closest('.hcell');
    const startW = cell ? cell.getBoundingClientRect().width : colWidthOf(col);
    const startX = e.clientX;
    const orig = state.colWidths[key];
    const minW = COL_MIN[key] ?? 64;
    const maxW = COL_MAX[key] ?? 240;
    let curW = Math.round(startW);
    state.dragActive = { type: 'col-resize', key };
    handle.classList.add('dragging');
    document.body.classList.add('dragging-col');
    const tip = showDragTip(`${curW} px`, e.clientX, e.clientY);
    const onMove = (ev) => {
      curW = clamp(Math.round(startW + (ev.clientX - startX)), minW, maxW);
      state.colWidths[key] = curW;
      applyProcCols();
      handle.setAttribute('aria-valuenow', String(curW));
      updateDragTip(tip, ev.clientX, ev.clientY, `${curW} px`);
    };
    const cleanup = () => {
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('pointercancel', onCancel);
      window.removeEventListener('keydown', onKey, true);
      handle.classList.remove('dragging');
      document.body.classList.remove('dragging-col');
      hideDragTip(tip);
      state.dragActive = null;
    };
    const finish = (commit) => {
      cleanup();
      if (!commit) {
        if (orig == null) delete state.colWidths[key]; else state.colWidths[key] = orig;
        applyProcCols();
        handle.setAttribute('aria-valuenow', String(Math.round(orig ?? startW)));
      }
    };
    const onUp = () => finish(true);
    const onCancel = () => finish(false);
    const onKey = (ev) => { if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); finish(false); } };
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onCancel);
    window.addEventListener('keydown', onKey, true);
  }

  function startColReorder(e, cell) {
    const key = cell.dataset.col;
    const col = procCol(key);
    if (!col || col.locked || state.dragActive) return;
    const startX = e.clientX, startY = e.clientY;
    let started = false, ghost = null, drop = null;
    const clearMarks = () => $$('#procHead .hcell.drop-before, #procHead .hcell.drop-after').forEach((el) => el.classList.remove('drop-before', 'drop-after'));
    const onMove = (ev) => {
      if (!started) {
        if (Math.hypot(ev.clientX - startX, ev.clientY - startY) < 6) return;
        started = true;
        state.dragActive = { type: 'col-reorder', key };
        cell.classList.add('dragging');
        document.body.classList.add('dragging-grab');
        ghost = document.createElement('div');
        ghost.className = 'col-drag-ghost';
        ghost.setAttribute('aria-hidden', 'true');
        ghost.innerHTML = `${icon('columns', 13)}<span>${esc(col.label)}</span>`;
        document.body.appendChild(ghost);
        try { window.getSelection()?.removeAllRanges(); } catch { /* ignore */ }
      }
      ev.preventDefault();
      ghost.style.left = `${ev.clientX + 12}px`;
      ghost.style.top = `${ev.clientY + 12}px`;
      clearMarks();
      let best = null, bestDist = Infinity;
      for (const h of $$('#procHead .hcell[data-col]')) {
        const k = h.dataset.col;
        if (!k || k === key || k === 'name' || !state.selectedCols.has(k)) continue;
        const r = h.getBoundingClientRect();
        const d = Math.abs(ev.clientX - (r.left + r.width / 2));
        if (d < bestDist) { bestDist = d; best = { key: k, el: h, before: ev.clientX < r.left + r.width / 2 }; }
      }
      if (best) {
        drop = best;
        best.el.classList.add(best.before ? 'drop-before' : 'drop-after');
      } else drop = null;
    };
    const cleanup = () => {
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('pointercancel', onCancel);
      window.removeEventListener('keydown', onKey, true);
      clearMarks();
      cell.classList.remove('dragging');
      document.body.classList.remove('dragging-grab');
      if (ghost) ghost.remove();
      state.dragActive = null;
    };
    const finish = (commit) => {
      const didDrag = started;
      const plan = drop && drop.key !== key ? { targetKey: drop.key, before: drop.before } : null;
      cleanup();
      if (!didDrag) return;
      headClickGuard = true;
      setTimeout(() => { headClickGuard = false; }, 0);
      if (commit && plan && moveColumnRel(key, plan.targetKey, plan.before)) {
        applyProcCols();
        renderTable();
        const btn = $(`#procHead .hcell[data-col="${key}"] .h-sort`);
        if (btn) btn.focus({ preventScroll: true });
      }
    };
    const onUp = () => finish(true);
    const onCancel = () => finish(false);
    const onKey = (ev) => { if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); finish(false); } };
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onCancel);
    window.addEventListener('keydown', onKey, true);
  }

  function startSheetResize(e, handle) {
    const sheet = handle.closest('.sheet');
    if (!sheet || state.dragActive) return;
    e.preventDefault();
    e.stopPropagation();
    const bottom = isBottomSheet();
    const app = $('#app');
    const appW = app ? app.clientWidth : window.innerWidth;
    const appH = sheetAreaH();
    const rect = sheet.getBoundingClientRect();
    const startX = e.clientX, startY = e.clientY;
    const startW = rect.width, startH = rect.height;
    const origW = state.sheetWidth, origH = state.sheetHeight;
    const maxW = Math.max(SHEET_MIN_W, Math.min(SHEET_MAX_W, Math.round(appW - 300)));
    const minH = 240, maxH = Math.max(minH, Math.round(appH * 0.9));
    state.dragActive = { type: 'sheet-resize' };
    handle.classList.add('dragging');
    document.body.classList.add(bottom ? 'dragging-row' : 'dragging-col');
    const tip = showDragTip(bottom ? `高度 ${Math.round(startH)} px` : `宽度 ${Math.round(startW)} px`, e.clientX, e.clientY);
    const onMove = (ev) => {
      if (bottom) {
        const curH = clamp(Math.round(startH + (startY - ev.clientY)), minH, maxH);
        state.sheetHeight = curH;
        applySheetDims();
        handle.setAttribute('aria-valuenow', String(curH));
        updateDragTip(tip, ev.clientX, ev.clientY, `高度 ${curH} px`);
      } else {
        const curW = clamp(Math.round(startW + (startX - ev.clientX)), SHEET_MIN_W, maxW);
        state.sheetWidth = curW;
        applySheetDims();
        handle.setAttribute('aria-valuenow', String(curW));
        updateDragTip(tip, ev.clientX, ev.clientY, `宽度 ${curW} px`);
      }
    };
    const cleanup = () => {
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('pointercancel', onCancel);
      window.removeEventListener('keydown', onKey, true);
      handle.classList.remove('dragging');
      document.body.classList.remove('dragging-col', 'dragging-row');
      hideDragTip(tip);
      state.dragActive = null;
    };
    const finish = (commit) => {
      cleanup();
      if (!commit) {
        state.sheetWidth = origW;
        state.sheetHeight = origH;
        applySheetDims();
      }
      syncSheetResizeAria();
    };
    const onUp = () => finish(true);
    const onCancel = () => finish(false);
    const onKey = (ev) => { if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); finish(false); } };
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onCancel);
    window.addEventListener('keydown', onKey, true);
  }

  function startPerfSideResize(e) {
    if (state.dragActive) return;
    e.preventDefault();
    e.stopPropagation();
    const side = $('#perfSide');
    const startX = e.clientX;
    const startW = side ? side.getBoundingClientRect().width : (state.perfSideW ?? PERF_SIDE_DEFAULT);
    const orig = state.perfSideW;
    const splitter = $('#perfSplitter');
    let cur = Math.round(startW);
    state.dragActive = { type: 'perf-side' };
    if (splitter) splitter.classList.add('dragging');
    document.body.classList.add('dragging-col');
    const tip = showDragTip(`${cur} px`, e.clientX, e.clientY);
    const onMove = (ev) => {
      cur = clamp(Math.round(startW + (ev.clientX - startX)), PERF_SIDE_MIN, PERF_SIDE_MAX);
      state.perfSideW = cur;
      applyPerfSideWidth();
      updateDragTip(tip, ev.clientX, ev.clientY, `${cur} px`);
    };
    const cleanup = () => {
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('pointercancel', onCancel);
      window.removeEventListener('keydown', onKey, true);
      if (splitter) splitter.classList.remove('dragging');
      document.body.classList.remove('dragging-col');
      hideDragTip(tip);
      state.dragActive = null;
    };
    const finish = (commit) => {
      cleanup();
      if (!commit) { state.perfSideW = orig; applyPerfSideWidth(); }
      if (state.page === 'performance') drawPerfCharts();
    };
    const onUp = () => finish(true);
    const onCancel = () => finish(false);
    const onKey = (ev) => { if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); finish(false); } };
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onCancel);
    window.addEventListener('keydown', onKey, true);
  }

  // ------------------------------------------------------------------------
  // 16. 事件绑定
  // ------------------------------------------------------------------------
  function bindEvents() {
    // Tabs
    $$('.tab').forEach((t) => t.addEventListener('click', () => switchPage(t.dataset.page)));
    const tabbar = $('.tabbar');
    if (tabbar) tabbar.addEventListener('keydown', (e) => {
      if (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
      const i = PAGES.indexOf(state.page);
      const next = PAGES[(i + (e.key === 'ArrowRight' ? 1 : -1) + PAGES.length) % PAGES.length];
      switchPage(next);
      const tab = $(`.tab[data-page="${next}"]`); if (tab) tab.focus();
    });

    // Title bar
    $('#themeToggle').addEventListener('click', () => { applyTheme(currentIsDark() ? 'light' : 'dark'); if (state.dialog && state.dialog.type === 'settings') renderDialog(); });
    $('#winMin').addEventListener('click', () => toast('info', '原型窗口控件仅用于展示'));
    $('#winMax').addEventListener('click', () => toast('info', '原型窗口控件仅用于展示'));
    $('#winClose').addEventListener('click', () => toast('info', '原型不会关闭窗口；正式版默认关窗退出'));
    $('#settingsBtn').addEventListener('click', () => openDialog('settings'));
    $('#cmdBtn').addEventListener('click', () => openPalette());
    $('#appMenuBtn').addEventListener('click', (e) => { e.stopPropagation(); toggleAppMenu(); });

    // Classic menubar + app menu
    $$('.menu-trigger').forEach((btn) => btn.addEventListener('click', (e) => { e.stopPropagation(); toggleMenu(btn.dataset.menu, btn); }));
    $('#menuPop').addEventListener('click', (e) => {
      const item = e.target.closest('[data-mi]');
      if (!item) return;
      const it = state.menuItems[Number(item.dataset.mi)];
      closeMenu();
      if (it && typeof it.action === 'function') it.action();
    });
    $('#appMenu').addEventListener('click', (e) => {
      const item = e.target.closest('[data-ai]');
      if (!item) return;
      const it = state.appMenuItems[Number(item.dataset.ai)];
      closeMenu();
      if (it && typeof it.action === 'function') it.action();
    });

    // Process toolbar
    $('#viewSeg').addEventListener('click', (e) => { const b = e.target.closest('[data-view]'); if (b) setView(b.dataset.view); });
    $('#searchInput').addEventListener('input', (e) => { state.search = e.target.value; if (state.page === 'processes') renderTable(); });
    $('#searchInput').addEventListener('keydown', (e) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        if (e.target.value) { e.target.value = ''; state.search = ''; renderTable(); } else e.target.blur();
      }
    });
    $('#pauseBtn').addEventListener('click', togglePauseUser);
    $('#intervalBtn').addEventListener('click', () => {
      const next = state.interval === 1000 ? 2000 : state.interval === 2000 ? 5000 : 1000;
      setIntervalMs(next);
      toast('info', `刷新间隔已设为 ${next / 1000} 秒`);
    });
    $('#newTaskBtn').addEventListener('click', () => openDialog('newtask'));
    $('#colsBtn').addEventListener('click', (e) => {
      e.stopPropagation();
      const pop = $('#colPop');
      if (!pop.hidden) closeColPop(); else openColPop($('#colsBtn'));
    });
    $('#colPop').addEventListener('click', (e) => {
      const t = e.target.closest('[data-col-toggle]');
      if (t) { toggleCol(t.dataset.colToggle); return; }
      if (e.target.closest('[data-col-reset]')) {
        resetColumns(true);
        openColPop($('#colsBtn'));
      }
    });
    $('#procSelectionBar').addEventListener('click', (e) => {
      if (e.target.closest('#selEndBtn')) requestEndTask();
      else if (e.target.closest('#selEffBtn')) toggleEfficiencySelected();
      else if (e.target.closest('#selPauseBtn')) togglePauseSelected();
      else if (e.target.closest('#selCopyBtn')) copySelection();
      else if (e.target.closest('#selMoreBtn')) {
        const first = [...state.selected][0];
        if (first) openMenuAtRect(e.target.closest('#selMoreBtn'), processMenuItems(first));
      } else if (e.target.closest('#selClearBtn')) {
        state.selected.clear(); state.anchorId = null;
        renderTable();
        if (state.sheet === 'detail' && state.sheetKind === 'process') closeSheet();
      }
    });

    // Process table
    const procBody = $('#procBody');
    procBody.addEventListener('click', (e) => {
      const more = e.target.closest('[data-row-menu]');
      if (more) {
        e.stopPropagation();
        const id = more.dataset.rowMenu;
        if (!state.selected.has(id)) { selectOnly(id); renderTable(); }
        const btn = $(`#procBody .proc-row[data-id="${id}"] [data-row-menu]`);
        openMenuAtRect(btn || more, processMenuItems(id));
        return;
      }
      const expander = e.target.closest('[data-expand]');
      if (expander) { e.stopPropagation(); const id = expander.dataset.expand; if (state.expanded.has(id)) state.expanded.delete(id); else state.expanded.add(id); renderTable(); return; }
      if (e.target.closest('[data-empty-clear]')) { clearSearch(); return; }
      const rowEl = e.target.closest('.proc-row');
      if (!rowEl) return;
      const id = rowEl.dataset.id;
      if (e.shiftKey && state.anchorId) selectRange(id);
      else if (e.ctrlKey || e.metaKey) toggleSelect(id);
      else selectOnly(id);
      renderTable();
      if (state.sheet === 'detail' && state.sheetKind === 'process') {
        if (state.selected.size === 1) { state.detailId = id; renderDetailSheet(); }
        else closeSheet();
      }
      const el = $(`#procBody .proc-row[data-id="${id}"]`);
      if (el) el.focus({ preventScroll: true });
    });
    procBody.addEventListener('dblclick', (e) => {
      if (e.target.closest('[data-expand]') || e.target.closest('[data-row-menu]')) return;
      const rowEl = e.target.closest('.proc-row');
      if (rowEl) openDetail(rowEl.dataset.id);
    });
    procBody.addEventListener('contextmenu', (e) => {
      const rowEl = e.target.closest('.proc-row');
      if (!rowEl) return;
      e.preventDefault();
      const id = rowEl.dataset.id;
      if (!state.selected.has(id)) { selectOnly(id); renderTable(); }
      openCtxMenu(e, id);
    });
    const procHead = $('#procHead');
    procHead.addEventListener('pointerdown', (e) => {
      if (e.button !== undefined && e.button !== 0) return;
      const resizeHandle = e.target.closest('[data-resize]');
      if (resizeHandle) { startColResize(e, resizeHandle); return; }
      const cell = e.target.closest('.hcell[data-col]');
      if (!cell || cell.classList.contains('locked')) return;
      startColReorder(e, cell);
    });
    procHead.addEventListener('click', (e) => {
      if (e.target.closest('[data-resize]')) { e.preventDefault(); e.stopPropagation(); return; }
      if (headClickGuard) { e.preventDefault(); e.stopPropagation(); headClickGuard = false; return; }
      const b = e.target.closest('[data-sort]');
      if (b) toggleSort(b.dataset.sort);
    }, true);
    procHead.addEventListener('dblclick', (e) => {
      const h = e.target.closest('[data-resize]');
      if (!h) return;
      e.preventDefault();
      e.stopPropagation();
      resetColWidth(h.dataset.resize);
    });
    procHead.addEventListener('keydown', (e) => {
      const h = e.target.closest('.col-resize');
      if (h) {
        const key = h.dataset.resize;
        const col = procCol(key);
        if (!col) return;
        const minW = COL_MIN[key] ?? 64, maxW = COL_MAX[key] ?? 240;
        const cell = h.closest('.hcell');
        const cur = Math.round(state.colWidths[key] ?? (cell ? cell.getBoundingClientRect().width : colWidthOf(col)));
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
          e.preventDefault();
          e.stopPropagation();
          const step = e.shiftKey ? 48 : 16;
          const w = clamp(cur + (e.key === 'ArrowRight' ? step : -step), minW, maxW);
          state.colWidths[key] = w;
          applyProcCols();
          h.setAttribute('aria-valuenow', String(w));
        } else if (e.key === 'Home' || e.key === 'Enter') {
          e.preventDefault();
          e.stopPropagation();
          resetColWidth(key);
        }
        return;
      }
      const cell = e.target.closest('.hcell[data-col]');
      if (cell && e.altKey && e.shiftKey && (e.key === 'ArrowLeft' || e.key === 'ArrowRight')) {
        e.preventDefault();
        e.stopPropagation();
        moveColumnByVisible(cell.dataset.col, e.key === 'ArrowLeft' ? -1 : 1);
      }
    });
    procHead.addEventListener('contextmenu', (e) => {
      e.preventDefault();
      const hc = e.target.closest('[data-sort]');
      const col = hc ? procCol(hc.dataset.sort) : null;
      const items = [];
      if (col && col.sortable) {
        items.push({ label: '升序排序', checked: state.sort.key === col.key && state.sort.dir === 'asc', action: () => { state.sort = { key: col.key, dir: 'asc' }; renderTable(); } });
        items.push({ label: '降序排序', checked: state.sort.key === col.key && state.sort.dir === 'desc', action: () => { state.sort = { key: col.key, dir: 'desc' }; renderTable(); } });
        items.push({ label: '取消排序', disabled: state.sort.key !== col.key, action: () => { state.sort = { key: null, dir: 'desc' }; renderTable(); } });
        items.push({ sep: true });
      }
      if (col && !col.locked) {
        const visible = orderedProcCols().filter((c) => !c.locked).map((c) => c.key);
        const idx = visible.indexOf(col.key);
        items.push({ label: '向左移动', disabled: idx <= 0, action: () => moveColumnByVisible(col.key, -1) });
        items.push({ label: '向右移动', disabled: idx < 0 || idx >= visible.length - 1, action: () => moveColumnByVisible(col.key, 1) });
        items.push({ sep: true });
      }
      items.push({ icon: 'columns', label: '列显示…', action: () => openColPop($('#colsBtn')) });
      items.push({ label: '重置列宽', disabled: !hasColWidthOverrides(), action: () => { state.colWidths = {}; applyProcCols(); renderTable(); toast('info', '已重置列宽'); } });
      items.push({ icon: 'refresh', label: '恢复默认列', action: () => resetColumns(true) });
      openMenuAt(e.clientX, e.clientY, items);
    });

    // Sheet 拖拽调整（右侧宽度 / 窄窗底部高度）与性能侧栏分隔线
    const contentEl = $('#content');
    contentEl.addEventListener('pointerdown', (e) => {
      const h = e.target.closest('.sheet-resize');
      if (h) startSheetResize(e, h);
    });
    contentEl.addEventListener('dblclick', (e) => {
      const h = e.target.closest('.sheet-resize');
      if (!h) return;
      e.preventDefault();
      e.stopPropagation();
      if (isBottomSheet()) state.sheetHeight = null; else state.sheetWidth = SHEET_DEFAULT_W;
      applySheetDims();
      syncSheetResizeAria();
    });
    contentEl.addEventListener('keydown', (e) => {
      const h = e.target.closest('.sheet-resize');
      if (!h) return;
      const bottom = isBottomSheet();
      const app = $('#app');
      const appW = app ? app.clientWidth : 960;
      const appH = sheetAreaH();
      if (bottom) {
        const minH = 240, maxH = Math.max(minH, Math.round(appH * 0.9));
        if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
          e.preventDefault();
          e.stopPropagation();
          const step = e.shiftKey ? 64 : 24;
          const cur = state.sheetHeight ?? (h.closest('.sheet').getBoundingClientRect().height || appH * 0.72);
          state.sheetHeight = clamp(Math.round(cur + (e.key === 'ArrowUp' ? step : -step)), minH, maxH);
          applySheetDims();
          syncSheetResizeAria();
        } else if (e.key === 'Home' || e.key === 'Enter') {
          e.preventDefault();
          e.stopPropagation();
          state.sheetHeight = null;
          applySheetDims();
          syncSheetResizeAria();
        }
      } else {
        const maxW = Math.max(SHEET_MIN_W, Math.min(SHEET_MAX_W, Math.round(appW - 300)));
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
          e.preventDefault();
          e.stopPropagation();
          const step = e.shiftKey ? 48 : 16;
          state.sheetWidth = clamp(Math.round(state.sheetWidth + (e.key === 'ArrowLeft' ? step : -step)), SHEET_MIN_W, maxW);
          applySheetDims();
          syncSheetResizeAria();
        } else if (e.key === 'Home' || e.key === 'Enter') {
          e.preventDefault();
          e.stopPropagation();
          state.sheetWidth = SHEET_DEFAULT_W;
          applySheetDims();
          syncSheetResizeAria();
        }
      }
    });
    const perfSplitter = $('#perfSplitter');
    if (perfSplitter) {
      perfSplitter.addEventListener('pointerdown', startPerfSideResize);
      perfSplitter.addEventListener('dblclick', (e) => {
        e.preventDefault();
        state.perfSideW = null;
        applyPerfSideWidth();
        if (state.page === 'performance') drawPerfCharts();
      });
      perfSplitter.addEventListener('keydown', (e) => {
        const side = $('#perfSide');
        const cur = state.perfSideW ?? (side ? Math.round(side.getBoundingClientRect().width) : PERF_SIDE_DEFAULT);
        if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
          e.preventDefault();
          e.stopPropagation();
          const step = e.shiftKey ? 48 : 16;
          state.perfSideW = clamp(cur + (e.key === 'ArrowRight' ? step : -step), PERF_SIDE_MIN, PERF_SIDE_MAX);
          applyPerfSideWidth();
          if (state.page === 'performance') drawPerfCharts();
        } else if (e.key === 'Home' || e.key === 'Enter') {
          e.preventDefault();
          e.stopPropagation();
          state.perfSideW = null;
          applyPerfSideWidth();
          if (state.page === 'performance') drawPerfCharts();
        }
      });
    }

    // Status bar right
    $('#statusRight').addEventListener('click', (e) => {
      if (e.target.closest('#resmonBtn')) toast('info', '原型中不启动 resmon.exe；正式版将打开资源监视器');
      if (e.target.closest('#openServicesBtn')) toast('info', '原型中不启动 services.msc；正式版将定位到对应服务');
    });

    // Performance
    $('#resList').addEventListener('click', (e) => {
      const b = e.target.closest('[data-res]');
      if (!b) return;
      perfState.resource = b.dataset.res;
      perfState.tab = 'overview';
      renderResList();
      $('#perfMain').innerHTML = perfMainHtml();
      drawPerfCharts();
    });
    $('#resList').addEventListener('keydown', (e) => {
      if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown' && e.key !== 'Home' && e.key !== 'End') return;
      const items = $$('#resList [data-res]');
      if (!items.length) return;
      e.preventDefault();
      let i = items.findIndex((x) => x.dataset.res === perfState.resource);
      if (i < 0) i = 0;
      if (e.key === 'ArrowDown') i = Math.min(items.length - 1, i + 1);
      else if (e.key === 'ArrowUp') i = Math.max(0, i - 1);
      else if (e.key === 'Home') i = 0;
      else if (e.key === 'End') i = items.length - 1;
      const b = items[i];
      perfState.resource = b.dataset.res;
      perfState.tab = 'overview';
      renderResList();
      $('#perfMain').innerHTML = perfMainHtml();
      drawPerfCharts();
      const next = $(`#resList [data-res="${perfState.resource}"]`);
      if (next) next.focus({ preventScroll: true });
    });
    $('#perfMain').addEventListener('click', (e) => {
      const mode = e.target.closest('[data-cpumode]');
      if (mode) {
        perfState.cpuMode = mode.dataset.cpumode;
        $('#perfMain').innerHTML = perfMainHtml();
        drawPerfCharts();
        return;
      }
      const ptab = e.target.closest('[data-perftab]');
      if (ptab) {
        perfState.tab = ptab.dataset.perftab;
        $('#perfMain').innerHTML = perfMainHtml();
        drawPerfCharts();
        return;
      }
      const smartBase = e.target.closest('[data-smart-base]');
      if (smartBase) {
        perfState.smartHex = smartBase.dataset.smartBase === 'hex';
        $('#perfMain').innerHTML = perfMainHtml();
        return;
      }
      if (e.target.closest('[data-disk-refresh]')) {
        toast('success', '已刷新 NVMe 健康数据（原型模拟）');
        return;
      }
      if (e.target.closest('#hardwareBtn2')) openHardwareSheet();
    });
    $('#perfMain').addEventListener('contextmenu', (e) => {
      const host = e.target.closest('.chart-host, .subchart-host, #coresGrid, #numaGrid');
      if (!host) return;
      e.preventDefault();
      const r = perfState.resource;
      const isSub = host.id === 'subChart';
      const items = [];
      if (r === 'cpu') {
        items.push({ icon: 'cpu', label: '图形更改为', submenu: [['overall', '总体利用率'], ['logic', '逻辑处理器'], ['numa', 'NUMA 节点']].map(([k, l]) => ({ label: l, checked: perfState.cpuMode === k, action: () => { perfState.cpuMode = k; $('#perfMain').innerHTML = perfMainHtml(); drawPerfCharts(); } })) });
        items.push({ icon: 'network', label: '显示内核时间（0.2.0 规划）', disabled: true, title: '需要内核/用户态时间拆分采集' });
        items.push({ sep: true });
      }
      items.push({ icon: 'copy', label: '复制当前值', action: () => {
        if (r === 'battery' && isSub) copyText(`放电功率 ${perfState.batteryPower.toFixed(1)} W（估算）`, '已复制当前值');
        else if (r === 'disk' && isSub) { const io = diskIO(); copyText(`读取 ${io.read.toFixed(1)} MB/s · 写入 ${io.write.toFixed(1)} MB/s`, '已复制当前值'); }
        else copyText(currentBigText(r), '已复制当前值');
      } });
      items.push({ icon: 'copy', label: '复制图表数据（60 秒）', action: () => {
        let series = [];
        if (r === 'disk' && isSub) series = [{ name: '读取', values: HIST.diskRead, unit: ' MB/s' }, { name: '写入', values: HIST.diskWrite, unit: ' MB/s' }];
        else if (r === 'battery' && isSub) series = [{ name: '放电功率', values: HIST.batteryPower, unit: ' W' }];
        else if (r === 'net') series = [{ name: '接收', values: HIST.netRecv, unit: ' Mbps' }, { name: '发送', values: HIST.netSend, unit: ' Mbps' }];
        else {
          const cfg = chartCfgFor(r);
          if (cfg) series = [{ name: cfg.series[0].name, values: cfg.series[0].values, unit: cfg.unit }];
        }
        const lines = series.map((s) => `${s.name}\t${s.values.map((v) => formatChartValue(v, { unit: s.unit })).join(', ')}`).join('\n');
        copyText(`时间窗口\t最近 60 秒\n${lines}`, '已复制 60 秒图表数据');
      } });
      items.push({ sep: true });
      items.push({ icon: 'external', label: '打开资源监视器', action: () => toast('info', '原型中不启动 resmon.exe') });
      openMenuAt(e.clientX, e.clientY, items);
    });

    // Services
    $('#svcSearch').addEventListener('input', (e) => { state.svcSearch = e.target.value; if (state.page === 'services') renderServices(); });
    $('#svcFilterSeg').addEventListener('click', (e) => {
      const b = e.target.closest('[data-filter]'); if (!b) return;
      state.svcFilter = b.dataset.filter;
      $$('#svcFilterSeg button').forEach((x) => x.classList.toggle('active', x === b));
      renderServices();
    });
    $('#svcStartBtn').addEventListener('click', () => svcAction('start'));
    $('#svcStopBtn').addEventListener('click', () => svcAction('stop'));
    $('#svcRestartBtn').addEventListener('click', () => svcAction('restart'));
    $('#svcPauseBtn').addEventListener('click', () => svcAction('pause'));
    $('#svcResumeBtn').addEventListener('click', () => svcAction('resume'));
    bindListPage({
      body: '#svcBody', attr: 'data-svc-id', clearAttr: 'data-svc-clear', visibleKey: 'svcVisibleIds', anchorKey: 'svcAnchor', sel: state.svcSel, kind: 'service',
      render: () => { renderServices(); renderStatusRight(); },
      openSheet: (id) => { state.svcSel = new Set([id]); state.svcAnchor = id; renderServices(); openServiceSheet(id); },
      menuItems: serviceMenuItems,
      clear: () => { state.svcSearch = ''; state.svcFilter = 'all'; $('#svcSearch').value = ''; $$('#svcFilterSeg button').forEach((b) => b.classList.toggle('active', b.dataset.filter === 'all')); renderServices(); },
    });

    // Startup
    $('#startSearch').addEventListener('input', (e) => { state.startSearch = e.target.value; if (state.page === 'startup') renderStartup(); });
    $('#startFilterSeg').addEventListener('click', (e) => {
      const b = e.target.closest('[data-filter]'); if (!b) return;
      state.startFilter = b.dataset.filter;
      $$('#startFilterSeg button').forEach((x) => x.classList.toggle('active', x === b));
      renderStartup();
    });
    $('#startDisableBtn').addEventListener('click', () => startupAction('disable'));
    $('#startEnableBtn').addEventListener('click', () => startupAction('enable'));
    $('#startBody').addEventListener('click', (e) => {
      const t = e.target.closest('[data-startup-toggle]');
      if (!t) return;
      e.preventDefault(); e.stopPropagation();
      const s = startupById(t.dataset.startupToggle);
      if (!s) return;
      state.startSel = new Set([s.id]); state.startAnchor = s.id;
      renderStartup(); renderStatusRight();
      startupAction(s.status === '已启用' ? 'disable' : 'enable');
    }, true);
    bindListPage({
      body: '#startBody', attr: 'data-start-id', clearAttr: 'data-start-clear', visibleKey: 'startVisibleIds', anchorKey: 'startAnchor', sel: state.startSel, kind: 'startup',
      render: () => { renderStartup(); renderStatusRight(); },
      openSheet: (id) => { state.startSel = new Set([id]); state.startAnchor = id; renderStartup(); openStartupSheet(id); },
      menuItems: startupMenuItems,
      clear: () => { state.startSearch = ''; state.startFilter = 'all'; $('#startSearch').value = ''; $$('#startFilterSeg button').forEach((b) => b.classList.toggle('active', b.dataset.filter === 'all')); renderStartup(); },
    });

    // Connections
    $('#connSearch').addEventListener('input', (e) => { state.connSearch = e.target.value; if (state.page === 'connections') renderConnections(); });
    $('#connFilterSeg').addEventListener('click', (e) => {
      const b = e.target.closest('[data-filter]'); if (!b) return;
      state.connFilter = b.dataset.filter;
      $$('#connFilterSeg button').forEach((x) => x.classList.toggle('active', x === b));
      renderConnections();
    });
    $('#connGotoBtn').addEventListener('click', () => connAction('goto'));
    $('#connCloseBtn').addEventListener('click', () => connAction('close'));
    bindListPage({
      body: '#connBody', attr: 'data-conn-id', clearAttr: 'data-conn-clear', visibleKey: 'connVisibleIds', anchorKey: 'connAnchor', sel: state.connSel, kind: 'connection',
      render: () => { renderConnections(); renderStatusRight(); },
      openSheet: (id) => { state.connSel = new Set([id]); state.connAnchor = id; renderConnections(); openConnectionSheet(id); },
      menuItems: connMenuItems,
      clear: () => { state.connSearch = ''; state.connFilter = 'all'; $('#connSearch').value = ''; $$('#connFilterSeg button').forEach((b) => b.classList.toggle('active', b.dataset.filter === 'all')); renderConnections(); },
    });

    // History
    $('#historyContent').addEventListener('click', (e) => {
      const rg = e.target.closest('[data-hist-range]');
      if (rg) { state.historyRange = rg.dataset.histRange; renderHistory(); return; }
      const mt = e.target.closest('[data-hist-metric]');
      if (mt) { state.historyMetric = mt.dataset.histMetric; renderHistory(); return; }
      const kp = e.target.closest('[data-hist-kpi]');
      if (kp) { state.historyMetric = kp.dataset.histKpi; renderHistory(); return; }
      if (e.target.closest('[data-hist-export]')) { toast('success', `已导出 history-${state.historyRange}.wtrace（原型模拟）`); return; }
      const ha = e.target.closest('[data-hist-action]');
      if (ha) {
        const a = ha.dataset.histAction;
        if (a === 'startup') switchPage('startup');
        else { perfState.resource = a === 'gpu' ? 'gpu' : 'mem'; perfState.tab = 'overview'; switchPage('performance'); }
      }
    });
    $('#historyContent').addEventListener('contextmenu', (e) => {
      const row = e.target.closest('.top-row:not(.head)');
      if (row) {
        e.preventDefault();
        const rows = Array.from(document.querySelectorAll('.top-row:not(.head)'));
        const t = getHistoryRange(state.historyRange).top[rows.indexOf(row)];
        if (!t) return;
        openMenuAt(e.clientX, e.clientY, [
          { icon: 'info', label: '查看进程详情', action: () => openHistoryProcess(t) },
          { icon: 'copy', label: '复制进程名', action: () => copyText(t.name, '已复制进程名') },
          { icon: 'download', label: '导出所选时段 .wtrace', action: () => toast('success', `已导出 history-${state.historyRange}.wtrace（原型模拟）`) },
          { sep: true },
          { icon: 'history', label: '删除该进程历史（0.3.0 规划）', disabled: true, title: '0.3.0 开放' },
        ]);
        return;
      }
      const tl = e.target.closest('.tl-item');
      if (tl) {
        e.preventDefault();
        const items = Array.from(document.querySelectorAll('.tl-item'));
        const evt = getHistoryRange(state.historyRange).timeline[items.indexOf(tl)];
        if (!evt) return;
        openMenuAt(e.clientX, e.clientY, [
          { icon: 'copy', label: '复制事件', action: () => copyText(`${evt.time} ${evt.title}：${evt.desc}`, '已复制事件') },
          { icon: 'history', label: '回放该时刻（0.3.0 规划）', disabled: true, title: '0.3.0 开放' },
        ]);
      }
    });

    // Sheets / copy / detail actions (delegated)
    document.addEventListener('click', (e) => {
      const close = e.target.closest('[data-sheet-close]');
      if (close) { closeSheet(); return; }
      const copyEl = e.target.closest('[data-copy]');
      if (copyEl) {
        e.preventDefault();
        try { copyText(decodeURIComponent(copyEl.dataset.copy)); } catch { toast('error', '复制失败'); }
        return;
      }
      const act = e.target.closest('[data-detail-action]');
      if (act) {
        const action = act.dataset.detailAction;
        if (action === 'end') requestEndTask();
        else if (action === 'eff') toggleEfficiencySelected();
        else if (action === 'loc') toast('info', '已在资源管理器中定位文件位置（原型模拟）');
        return;
      }
      const svcAct = e.target.closest('[data-svc-action]');
      if (svcAct) {
        if (state.detailId && !state.svcSel.has(state.detailId)) { state.svcSel = new Set([state.detailId]); renderServices(); }
        svcAction(svcAct.dataset.svcAction);
        return;
      }
      const svcStartup = e.target.closest('[data-svc-startup]');
      if (svcStartup) {
        const s = svcById(state.detailId);
        if (s) { s.startup = svcStartup.dataset.svcStartup; renderServices(); renderActiveSheet(); toast('success', `启动类型已设为“${s.startup}”（原型）`); }
        return;
      }
      const startAct = e.target.closest('[data-startup-action]');
      if (startAct) {
        const a = startAct.dataset.startupAction;
        if (a === 'loc') { toast('info', '已在资源管理器中定位文件位置（原型模拟）'); return; }
        if (state.detailId && !state.startSel.has(state.detailId)) { state.startSel = new Set([state.detailId]); renderStartup(); }
        startupAction(a);
        return;
      }
      const connAct = e.target.closest('[data-conn-action]');
      if (connAct) {
        const a = connAct.dataset.connAction;
        const c = connById(state.detailId);
        if (!c) return;
        if (a === 'copy-remote') { if (c.remote !== '*:*') copyText(c.remote, '已复制远端地址'); return; }
        if (!state.connSel.has(state.detailId)) { state.connSel = new Set([state.detailId]); renderConnections(); }
        connAction(a);
      }
    });

    // Generic context menu
    $('#ctxMenu').addEventListener('click', (e) => {
      const item = e.target.closest('[data-ci]');
      if (!item || item.disabled) return;
      const action = state.ctxActions.get(item.dataset.ci);
      hideCtx();
      if (typeof action === 'function') action();
    });

    // Overlay delegation
    const overlay = $('#overlay');
    overlay.addEventListener('click', (e) => {
      if (e.target === overlay) { closeDialog(); return; }
      if (e.target.closest('[data-dialog-close]')) { closeDialog(); return; }
      const d = state.dialog;
      if (!d) return;
      const pal = e.target.closest('[data-pal-index]');
      if (pal) {
        const it = state.palette.items[Number(pal.dataset.palIndex)];
        if (it) runPaletteItem(it);
        return;
      }
      if (e.target.closest('[data-dialog-action="confirm"]')) {
        const cb = d.onConfirm;
        closeDialog();
        if (typeof cb === 'function') cb();
        return;
      }
      const cat = e.target.closest('[data-settings-cat]');
      if (cat) { d.cat = cat.dataset.settingsCat; renderDialog(); return; }
      const theme = e.target.closest('[data-theme-opt]');
      if (theme) { applyTheme(theme.dataset.themeOpt); renderDialog(); return; }
      const dens = e.target.closest('[data-density-opt]');
      if (dens) { setDensity(dens.dataset.densityOpt === 'compact'); renderDialog(); return; }
      const acc = e.target.closest('[data-accent-opt]');
      if (acc) { state.accent = acc.dataset.accentOpt; applyAccent(); renderDialog(); return; }
      const intv = e.target.closest('[data-interval-opt]');
      if (intv) { setIntervalMs(Number(intv.dataset.intervalOpt)); renderDialog(); return; }
      const sw = e.target.closest('[data-switch]');
      if (sw) {
        const key = sw.dataset.switch;
        if (key === 'statusbar') { state.showStatusbar = !state.showStatusbar; applyStatusbar(); }
        else if (key === 'motion') { state.reduceMotion = !state.reduceMotion; applyMotion(); }
        else if (key === 'paused') { setPaused(!state.paused); }
        else if (key === 'classicmenu') { state.classicMenu = !state.classicMenu; applyShell(); }
        else if (key === 'launchLogin') { state.startupWithWindows = !state.startupWithWindows; if (state.startupWithWindows) state.trayIcon = true; }
        else if (key === 'trayIcon') { state.trayIcon = !state.trayIcon; if (!state.trayIcon) state.closeToTray = false; }
        else if (key === 'trayHoverCard') state.trayHoverCard = !state.trayHoverCard;
        else if (key === 'closeToTray') { state.closeToTray = !state.closeToTray; if (state.closeToTray) state.trayIcon = true; }
        else if (key === 'desktopWidget') state.desktopWidget = !state.desktopWidget;
        else if (key === 'taskbarWidget') state.taskbarWidget = !state.taskbarWidget;
        else if (key === 'globalHotkey') state.globalHotkey = !state.globalHotkey;
        renderDialog();
        return;
      }
      const defPage = e.target.closest('[data-default-page]');
      if (defPage) { state.defaultPage = defPage.dataset.defaultPage; renderDialog(); return; }
      const closeBeh = e.target.closest('[data-close-behavior]');
      if (closeBeh) {
        state.closeToTray = closeBeh.dataset.closeBehavior === 'tray';
        if (state.closeToTray) state.trayIcon = true;
        renderDialog(); return;
      }
      const trayMenu = e.target.closest('[data-tray-menu]');
      if (trayMenu) { state.trayRightClick = trayMenu.dataset.trayMenu; renderDialog(); return; }
      const trayOpen = e.target.closest('[data-tray-open]');
      if (trayOpen) { state.trayOpenBehavior = trayOpen.dataset.trayOpen; renderDialog(); return; }
      const th = e.target.closest('[data-threshold]');
      if (th) {
        const v = Number(th.dataset.value);
        if (th.dataset.threshold === 'warn') state.alertWarn = v; else state.alertCrit = v;
        renderDialog(); return;
      }
      if (e.target.closest('[data-open-shortcuts]')) { closeDialog(); openDialog('shortcuts'); return; }
      if (e.target.closest('[data-copy-diag]')) { copyText(diagnosticText(), '已复制诊断信息（已脱敏）'); return; }
      if (e.target.closest('[data-link]')) { toast('info', '原型未配置远程仓库；正式版将打开官方链接'); return; }
      if (e.target.closest('[data-show-license]')) {
        openInfo('许可证', `<p class="form-hint" style="font-size:12.5px;line-height:1.7;margin:0">WinTask 以 <b>MIT License</b> 发布，© 2026 WinTask contributors。<br><br>任何人可以免费使用、复制、修改、合并、发布、分发、再许可和/或销售本软件的副本，但需在副本中保留版权声明与许可声明。软件按“现状”提供，不附带任何明示或暗示的担保。<br><br>完整文本见仓库根目录 <span class="mono">LICENSE</span>。</p>`, 'shield'); return;
      }
      if (e.target.closest('[data-show-thirdparty]')) {
        openInfo('第三方组件声明', `<div class="info-table"><div class="it-row head"><span>组件</span><span>用途</span><span>许可</span></div><div class="it-row"><span class="it-k">AwAUI</span><span class="it-v">UI 框架</span><span class="it-v">见项目许可</span></div><div class="it-row"><span class="it-k">Shadcn UI</span><span class="it-v">设计系统</span><span class="it-v">MIT</span></div><div class="it-row"><span class="it-k">Tailwind CSS</span><span class="it-v">样式引擎</span><span class="it-v">MIT</span></div><div class="it-row"><span class="it-k">Lucide</span><span class="it-v">图标</span><span class="it-v">ISC</span></div><div class="it-row"><span class="it-k">Microsoft.Data.Sqlite</span><span class="it-v">历史存储（0.3.0）</span><span class="it-v">MIT</span></div></div><p class="form-hint" style="margin-top:10px">正式发布前会由 SBOM 与许可扫描生成完整清单；原型不包含第三方运行时。</p>`, 'info'); return;
      }
      if (e.target.closest('[data-show-guide]')) {
        const steps = [
          ['熟悉布局', '顶部命令面板 <span class="kbd">Ctrl</span> <span class="kbd">K</span>，六页签 <span class="kbd">Ctrl</span>+<span class="kbd">1…6</span>；右键只保留上下文高频动作。'],
          ['找到占用', '在进程页点击 CPU / 内存 / GPU 列头排序，双击任意行打开详情 Sheet。'],
          ['安全操作', '结束多个进程前会确认；关键进程（如 dwm）受保护；受保护服务需额外确认。'],
          ['性能与历史', '性能页支持概览 / 详情；历史页保留 7 天，可切换范围与指标并导出 .wtrace。'],
          ['按需提权', '需要管理员权限的操作按次请求 UAC，不安装常驻服务或驱动。'],
        ];
        openInfo('首次启动引导', `<div class="detail-note" style="margin-bottom:10px">${icon('info', 13)}<span>WinTask 默认以标准权限运行、关窗即退出、零遥测并完全离线；不会默认替换任务管理器。</span></div><div class="guide-steps">${steps.map(([t, d], i) => `<div class="guide-step"><span class="guide-num">${i + 1}</span><div><b>${t}</b><p>${d}</p></div></div>`).join('')}</div>`, 'rocket'); return;
      }
      if (e.target.closest('[data-admin-restart]')) { toast('info', '原型不会触发 UAC；正式版将按次请求管理员权限'); return; }
      if (e.target.closest('[data-check-update]')) { toast('success', '当前已是最新版本（原型）'); return; }
      if (e.target.closest('[data-open-logs]')) { toast('info', '原型不写入诊断日志；正式版仅保存在本地'); return; }
    });
    overlay.addEventListener('submit', (e) => {
      if (e.target && e.target.id === 'newTaskForm') { e.preventDefault(); submitNewTask(); }
    });
    overlay.addEventListener('input', (e) => {
      if (!e.target) return;
      if (e.target.id === 'newTaskInput') {
        e.target.classList.remove('invalid');
        const err = $('#newTaskError'); if (err) err.classList.remove('show');
      } else if (e.target.id === 'paletteInput') {
        state.palette.query = e.target.value;
        state.palette.index = 0;
        renderPalette();
      }
    });
    overlay.addEventListener('keydown', (e) => {
      if (!state.dialog || state.dialog.type !== 'palette') return;
      const items = state.palette.items;
      if (e.key === 'ArrowDown') {
        e.preventDefault(); e.stopPropagation();
        if (items.length) { state.palette.index = (state.palette.index + 1) % items.length; renderPalette(); }
      } else if (e.key === 'ArrowUp') {
        e.preventDefault(); e.stopPropagation();
        if (items.length) { state.palette.index = (state.palette.index - 1 + items.length) % items.length; renderPalette(); }
      } else if (e.key === 'Enter') {
        e.preventDefault(); e.stopPropagation();
        const it = items[state.palette.index];
        if (it) runPaletteItem(it);
      } else if (e.key === 'Escape') {
        e.preventDefault(); e.stopPropagation(); closeDialog();
      }
    });

    // Global pointer/scroll/resize
    document.addEventListener('pointerdown', (e) => {
      if (!$('#ctxMenu').hidden && !e.target.closest('#ctxMenu')) hideCtx();
      if (!$('#colPop').hidden && !e.target.closest('#colPop') && !e.target.closest('#colsBtn')) closeColPop();
      if (state.openMenu) {
        const inMenu = e.target.closest('#menubar') || e.target.closest('#appMenu') || e.target.closest('#appMenuBtn');
        if (!inMenu) closeMenu();
      }
    });
    window.addEventListener('scroll', () => { if (!$('#ctxMenu').hidden) hideCtx(); }, true);
    window.addEventListener('resize', () => {
      hideCtx(); closeColPop();
      if (resizeRaf) cancelAnimationFrame(resizeRaf);
      resizeRaf = requestAnimationFrame(() => {
        resizeRaf = null;
        syncSheetResizeAria();
        applyPerfSideWidth();
        if (state.page === 'performance') drawPerfCharts();
        if (state.page === 'history') drawHistoryChart();
      });
    });
    try {
      const mq = window.matchMedia('(prefers-color-scheme: dark)');
      mq.addEventListener('change', () => {
        if (state.themePref === 'system') { applyTheme('system'); if (state.dialog && state.dialog.type === 'settings') renderDialog(); }
      });
    } catch { /* ignore */ }

    // Keyboard
    document.addEventListener('keydown', (e) => {
      const key = e.key;
      const target = e.target;
      const typing = target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.isContentEditable);
      if (state.dialog) {
        if (key === 'Escape') { e.preventDefault(); closeDialog(); }
        return;
      }
      if (state.sheet && key === 'Escape' && !typing) { e.preventDefault(); closeSheet(); return; }
      if (e.ctrlKey && !e.altKey && key.toLowerCase() === 'k') { e.preventDefault(); openPalette(); return; }
      if (e.ctrlKey && !e.altKey && key.toLowerCase() === 'f') {
        e.preventDefault();
        if (state.page !== 'processes') switchPage('processes');
        const input = $('#searchInput'); if (input) { input.focus(); input.select(); }
        return;
      }
      if (e.ctrlKey && !e.altKey && key === ',') { e.preventDefault(); openDialog('settings'); return; }
      if (e.ctrlKey && !e.altKey && key === '/') { e.preventDefault(); openDialog('shortcuts'); return; }
      if (typing) return;
      if (key === 'Escape') {
        if (state.openMenu || !$('#ctxMenu').hidden || !$('#colPop').hidden) { closeMenu(); hideCtx(); closeColPop(); return; }
        if (state.search) { clearSearch(); return; }
        if (state.page === 'processes' && state.selected.size) {
          state.selected.clear(); state.anchorId = null; renderTable();
          if (state.sheet === 'detail' && state.sheetKind === 'process') closeSheet();
          return;
        }
        return;
      }
      if (e.ctrlKey && !e.altKey && !e.shiftKey && ['1', '2', '3', '4', '5', '6'].includes(key)) {
        e.preventDefault(); switchPage(PAGES[Number(key) - 1]); return;
      }
      if (e.ctrlKey && key === 'Tab') {
        e.preventDefault();
        const i = PAGES.indexOf(state.page);
        switchPage(PAGES[(i + (e.shiftKey ? -1 : 1) + PAGES.length) % PAGES.length]);
        return;
      }
      if (e.altKey && !e.ctrlKey) {
        const m = { f: 'file', o: 'options', v: 'view', h: 'help' }[key.toLowerCase()];
        if (m) {
          e.preventDefault();
          if (state.classicMenu) toggleMenu(m, $(`.menu-trigger[data-menu="${m}"]`));
          else toggleAppMenu();
          return;
        }
      }
      if (key === 'F5') { e.preventDefault(); tick(true); return; }
      if (key === ' ' && !(target.closest && target.closest('button, a, input, select, textarea, [role="button"]'))) { e.preventDefault(); togglePauseUser(); return; }
      if (state.page !== 'processes') return;
      if (e.ctrlKey && !e.altKey && key.toLowerCase() === 'a') {
        e.preventDefault(); state.selected = new Set(state.visibleIds); state.anchorId = state.visibleIds[0] || null; renderTable();
        if (state.sheet === 'detail' && state.sheetKind === 'process') { if (state.selected.size === 1) renderDetailSheet(); else closeSheet(); }
        return;
      }
      if (e.ctrlKey && !e.altKey && key.toLowerCase() === 'c') { e.preventDefault(); copySelection(); return; }
      if (key === 'Delete' || (e.altKey && key.toLowerCase() === 'e')) { e.preventDefault(); requestEndTask(); return; }
      if (key === 'Enter' && state.selected.size) {
        const id = [...state.selected][state.selected.size - 1];
        if (id) { e.preventDefault(); openDetail(id); }
        return;
      }
      if (['ArrowDown', 'ArrowUp', 'Home', 'End', 'PageDown', 'PageUp'].includes(key)) {
        e.preventDefault(); moveSelection(key, e);
      }
    });

    function bindListPage(cfg) {
      const body = $(cfg.body);
      if (!body) return;
      body.addEventListener('click', (e) => {
        if (e.target.closest(`[${cfg.clearAttr}]`)) { cfg.clear(); return; }
        const rowEl = e.target.closest(`[${cfg.attr}]`);
        if (!rowEl) return;
        const id = rowEl.getAttribute(cfg.attr);
        const ids = state[cfg.visibleKey] || [];
        if (e.shiftKey && state[cfg.anchorKey] && ids.includes(state[cfg.anchorKey])) {
          const a = ids.indexOf(state[cfg.anchorKey]), b = ids.indexOf(id);
          const lo = Math.min(a, b), hi = Math.max(a, b);
          for (let i = lo; i <= hi; i++) cfg.sel.add(ids[i]);
        } else if (e.ctrlKey || e.metaKey) {
          if (cfg.sel.has(id)) cfg.sel.delete(id); else cfg.sel.add(id);
          state[cfg.anchorKey] = id;
        } else {
          cfg.sel.clear(); cfg.sel.add(id); state[cfg.anchorKey] = id;
        }
        cfg.render();
        if (state.sheet === 'detail' && state.sheetKind === cfg.kind) {
          if (cfg.sel.size === 1) { state.detailId = [...cfg.sel][0]; renderActiveSheet(); }
          else closeSheet();
        }
        const el = $(`${cfg.body} [${cfg.attr}="${id}"]`);
        if (el) el.focus({ preventScroll: true });
      });
      body.addEventListener('dblclick', (e) => {
        const rowEl = e.target.closest(`[${cfg.attr}]`);
        if (rowEl) cfg.openSheet(rowEl.getAttribute(cfg.attr));
      });
      body.addEventListener('contextmenu', (e) => {
        const rowEl = e.target.closest(`[${cfg.attr}]`);
        if (!rowEl) return;
        e.preventDefault();
        const id = rowEl.getAttribute(cfg.attr);
        if (!cfg.sel.has(id)) { cfg.sel.clear(); cfg.sel.add(id); state[cfg.anchorKey] = id; cfg.render(); }
        openMenuAt(e.clientX, e.clientY, cfg.menuItems(id));
      });
    }
  }
  // ------------------------------------------------------------------------
  // 17. 实时节拍与初始化
  // ------------------------------------------------------------------------
  function tick(force = false) {
    if (state.paused && !force) return;
    for (const g of GROUPS) {
      if (g.children.length === 0) fluctuateRow(g);
      else for (const ch of g.children) fluctuateRow(ch);
    }
    recalc();
    pushHist(HIST.cpu, totals.cpu);
    pushHist(HIST.mem, totals.memPct);
    perfState.diskActivity = round2(clamp(perfState.diskActivity + (rand() - 0.49) * 1.4 + (totals.diskMBps - 30) * 0.015, 0.4, 95));
    pushHist(HIST.diskActivity, perfState.diskActivity);
    const io = diskIO();
    pushHist(HIST.diskRead, Math.max(0, io.read + (rand() - 0.5) * 0.3));
    pushHist(HIST.diskWrite, Math.max(0, io.write + (rand() - 0.5) * 0.2));
    const recv = HIST.netRecv[N - 1], send = HIST.netSend[N - 1];
    pushHist(HIST.netRecv, clamp(recv + (totals.net * 0.76 - recv) * 0.35 + (rand() - 0.5) * 0.28, 0, 90));
    pushHist(HIST.netSend, clamp(send + (totals.net * 0.24 - send) * 0.35 + (rand() - 0.5) * 0.09, 0, 40));
    pushHist(HIST.gpu, totals.gpu);
    perfState.gpu1 = round2(clamp(perfState.gpu1 + (rand() - 0.5) * 0.5 + (0.8 - perfState.gpu1) * 0.15, 0, 12));
    pushHist(HIST.gpu1, perfState.gpu1);
    perfState.batteryPct = clamp(perfState.batteryPct - 0.0035, 1, 100);
    pushHist(HIST.battery, perfState.batteryPct);
    perfState.batteryPower = round1(clamp(perfState.batteryPower + (rand() - 0.5) * 0.5 + (3.2 - perfState.batteryPower) * 0.15, 0.5, 9));
    pushHist(HIST.batteryPower, perfState.batteryPower);
    advanceCores();
    state.lastUpdated = new Date();
    updateSamplingUI();
    if (state.page === 'processes') { if (!state.dragActive) renderTable(); }
    else if (state.page === 'performance') { updateSidebar(); updatePerfLive(); }
  }

  function init() {
    finalizeData();
    recalc();
    initHistories();
    const params = new URLSearchParams(location.search);
    const pTheme = params.get('theme');
    state.themePref = ['light', 'dark', 'system'].includes(pTheme) ? pTheme : 'light';
    if (params.get('view') && ['apps', 'tree', 'list'].includes(params.get('view'))) state.view = params.get('view');
    if (params.get('compact') === '1') state.compact = true;
    if (params.get('paused') === '1') state.paused = true;
    if (params.get('accent') && ACCENTS[params.get('accent')]) state.accent = params.get('accent');
    if (params.get('resource') && ['cpu', 'mem', 'disk', 'net', 'gpu', 'gpu1', 'battery'].includes(params.get('resource'))) perfState.resource = params.get('resource');
    if (params.get('cpumode') && ['overall', 'logic', 'numa'].includes(params.get('cpumode'))) perfState.cpuMode = params.get('cpumode');
    if (params.get('tab') === 'detail') perfState.tab = 'detail';
    if (params.get('range') && ['1h', '24h', '7d'].includes(params.get('range'))) state.historyRange = params.get('range');
    if (params.get('metric') && HIST_METRICS[params.get('metric')]) state.historyMetric = params.get('metric');
    if (params.get('classic') === '1') state.classicMenu = true;

    applyTheme(state.themePref);
    applyDensity();
    applyMotion();
    applyStatusbar();
    applyShell();
    applyProcCols();
    applySheetDims();
    applyPerfSideWidth();
    updateViewSeg();
    bindEvents();
    const initPage = PAGES.includes(params.get('page')) ? params.get('page') : 'processes';
    switchPage(initPage);
    updateSamplingUI();
    requestAnimationFrame(syncSheetResizeAria);

    const detailId = params.get('detail');
    if (detailId) {
      const ref = findRefById(detailId);
      if (ref) {
        if (state.page !== 'processes') switchPage('processes');
        state.search = '';
        state.selected = new Set([detailId]);
        state.anchorId = detailId;
        renderTable();
        state.sheetKind = 'process';
        state.detailId = detailId;
        renderDetailSheet();
        setSheet('detail');
      }
    }
    const sheetParam = params.get('sheet');
    if (sheetParam === 'hardware') {
      if (state.page !== 'performance') switchPage('performance');
      openHardwareSheet();
    } else if (sheetParam === 'service' && params.get('id')) {
      if (state.page !== 'services') switchPage('services');
      state.svcSel = new Set([params.get('id')]); renderServices(); openServiceSheet(params.get('id'));
    } else if (sheetParam === 'startup' && params.get('id')) {
      if (state.page !== 'startup') switchPage('startup');
      state.startSel = new Set([params.get('id')]); renderStartup(); openStartupSheet(params.get('id'));
    } else if (sheetParam === 'connection' && params.get('id')) {
      if (state.page !== 'connections') switchPage('connections');
      state.connSel = new Set([params.get('id')]); renderConnections(); openConnectionSheet(params.get('id'));
    }
    if (params.get('settings') === '1') openDialog('settings', { cat: params.get('cat') || 'appearance' });
    if (params.get('shortcuts') === '1') openDialog('shortcuts');
    if (params.get('newtask') === '1') openDialog('newtask');
    if (params.get('palette') === '1') openPalette();
    restartTimer();
  }

  document.addEventListener('DOMContentLoaded', init);
})();
