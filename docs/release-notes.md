## 2.2.0 — 2026-12-21

- 新增 ACE Music V1 Flash 作为新一代默认音乐创作引擎（Windows 支持从 GitHub 官方发行版自动校验下载、配置环境与量化权重并内嵌运行），同时将 Faster-Whisper Large v3 Turbo 设为默认字幕模型，并核验全部 28 个组件上游链路。
- 新增跨平台离线 Web Audio 多轨同步波形混音试听器（Mute/Solo/音量/波形跳转）与交互式乐谱钢琴卷帘预览（分声部过滤与超音域高亮）。
- 统一 AuroraAudioStudio.Core 共享核心层并模块化拆分主页面与后端服务，优化四语种本地化查找；新增 GitHub API 403/429 限流时自动回退至官网 CDN 清单（下载与 SHA-256 校验不变）。
- 补齐 Windows 与 macOS 多项稳定性修复（WebView2 崩溃恢复与释放、多屏 WorkArea 窗口钳制、BundledTools 环境清理、MiniMax-Music3 多语言与临时文件去重、Mac 原子写状态与实时任务监听），并随源码提供 Avalonia 12 跨平台统一桌面预览端。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Added ACE Music V1 Flash as the new default music generation engine (automated SHA-256-verified download, setup, GPU-tuned weight download, and embedded native serving on Windows), marked Faster-Whisper Large v3 Turbo as the default subtitle model, and verified all 28 component upstream pipelines.
- Added offline cross-platform Web Audio multi-stem synchronized waveform mixer (Mute/Solo/Volume/Seek) and interactive score piano-roll preview (part filters and out-of-range highlights).
- Unified AuroraAudioStudio.Core, modularized MainPage and BackendService, optimized four-language localization, and added automatic GitHub Pages CDN snapshot fallback when GitHub API returns 403/429 rate limits (preserving official downloads and SHA-256 verification).
- Closed Windows and macOS P1 stability gaps (WebView2 crash recovery & teardown, WorkArea window clamping, BundledTools Python env cleanup, MiniMax-Music3 language/temp WAV dedup, Mac atomic JSON + FileLock + AURORA_TASK_EVENTS) and bundled the unified Avalonia 12 desktop preview source.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.
