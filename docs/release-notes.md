## 2.3.0-beta.1 — 2026-12-25

- 全新「Mineral Studio · 青岚制图」浅色主调设计体系（同步支持深色与高对比度主题），重构导航、首页四步创作流、卡片层级与克制的微动效。
- 统一内嵌 AI 模型工作台与原生壳层视觉（针对 ACE Music V1 Flash 及 Gradio 工作台修复配色注入与 HDR 色彩还原），并升级专业音频工作流：支持沉浸式可折叠侧栏、工具页批处理置顶与一键转入后续流程，以及弹窗态安全快捷键。
- 专项优化标签页切换与页面刷新性能：模型健康检查跳过虚拟环境与缓存目录（冷扫描显著提速），配合异步刷新、状态缓存、增量列表更新、按需本地化与脏标记草稿保存，大幅缓解切页卡顿且不降低视觉质量。
- 本次为 Windows 预览测试版，提供未签名 Windows x64 安装包与对应纯净源码包；macOS 仅随正式版签名公证发布（当前正式版仍为 Windows/macOS 2.2.3）；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Introduced the new "Mineral Studio" light-first design system (with full Dark and High Contrast themes), redesigning navigation, the 4-stage home production pipeline, surface hierarchy, and subtle motion cues.
- Unified embedded AI model workbenches with the native shell (fixing ACE Music V1 Flash and Gradio theme injection and 10-bit HDR color fidelity) and upgraded pro-audio workflows: collapsible full-bleed Studio inspector, above-the-fold batch utilities with one-click downstream handoff, and modal-safe keyboard shortcuts.
- Optimized tab-switching and page-refresh responsiveness without sacrificing visual quality: model health scanning now skips virtual environments and caches, combined with async refreshes, state caching, incremental list updates, on-demand localization, and dirty-tracked draft persistence.
- Ships as a Windows preview prerelease with an unsigned Windows x64 installer and matching clean source archive; macOS ships on formal notarized releases only (current Stable remains Windows/macOS 2.2.3); bare-metal Windows first-install without VC++/WebView2 remains untested.
