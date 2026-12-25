## 2.3.0 — 2026-12-25

- 全新「Mineral Studio · 青岚制图」浅色主调设计体系（同步支持深色与高对比度主题），重构导航、首页四步制作流、卡片层级与克制微动效，官网与 GitHub 图文视觉同步焕新。
- 统一内嵌 AI 模型工作台与原生壳层视觉（针对 ACE Music V1 Flash 与 Gradio 工作台修复暗色配色注入及 10-bit HDR 色彩还原），并升级专业音频工作流：支持沉浸式可折叠侧栏、工具页批处理置顶与一键转入后续流程，以及弹窗态安全快捷键。
- 专项优化切页与页面刷新性能：模型健康检查跳过虚拟环境与缓存目录，配合异步刷新、状态缓存、增量列表更新、按需本地化与脏标记草稿保存，大幅缓解切页卡顿；同步全面补齐 Windows / macOS 模型更新检查在 GitHub API 403/429 限流下的自动降级（git ls-remote、expanded_assets、Token 支持与 5 分钟缓存），消除匿名限流导致的批量检查失败。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Introduced the new "Mineral Studio" light-first design system (with Dark and High Contrast themes) across the desktop apps and redesigned official website, refreshing navigation, the 4-stage home production pipeline, surface hierarchy, and subtle motion.
- Unified embedded AI model workbenches with the native shell (fixing ACE Music V1 Flash and Gradio theme injection and 10-bit HDR color fidelity) and upgraded pro-audio workflows: collapsible full-bleed Studio inspector, above-the-fold batch utilities with one-click downstream handoff, and modal-safe keyboard shortcuts.
- Optimized tab-switching responsiveness (skipping virtual environments and caches during model health scans, plus async refreshes, state caching, incremental list updates, on-demand localization, and dirty-tracked draft persistence) and hardened Windows & macOS model update checks against GitHub API 403/429 rate limits via git ls-remote, expanded_assets, optional token support, and 5-minute metadata caching.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.
