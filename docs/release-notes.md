## 2.2.0-beta.1 — 2026-12-10

- 统一 AuroraAudioStudio.Core 共享核心层并模块化拆分主页面与后端服务，优化四语种本地化静态查找与预编译模板性能。
- 新增跨平台离线 Web Audio 多轨同步波形混音试听器（Mute/Solo/音量/跳转）与交互式乐谱钢琴卷帘预览（分声部过滤与超音域高亮）。
- 补齐 Windows 与 Mac 多项稳定性修复：WebView2 崩溃恢复与退出释放、窗口多屏 WorkArea 边界钳制、BundledTools 环境清理、MiniMax-Music3 多语言与临时目录去重、Mac 原子写状态与实时任务监听。
- 新增统一跨平台 Avalonia 12 桌面预览端源码（AuroraAudioStudio.Desktop），支持 WindowsStudioRuntime 与 MacStudioRuntime 双运行时适配。
- 本次 Beta 提供未签名 Windows x64 安装包与对应源码；Apple Silicon Mac 包待实机签名公证，缺 VC++/WebView2 裸机首装与前台交互验收保留待办。

- Unified AuroraAudioStudio.Core shared layer, decomposed MainPage and BackendService into focused partials, and optimized four-language localization with static lookups and precompiled templates.
- Added offline cross-platform Web Audio multi-stem synchronized waveform mixer (Mute/Solo/Volume/Seek) and interactive score piano-roll preview (part filters and out-of-range highlights).
- Closed Windows and macOS P1 stability gaps: WebView2 crash recovery and teardown, WorkArea window clamping, BundledTools Python env hygiene, MiniMax-Music3 language/temp WAV dedup, Mac atomic JSON + FileLock + AURORA_TASK_EVENTS.
- Added unified cross-platform Avalonia 12 desktop preview source (AuroraAudioStudio.Desktop) with WindowsStudioRuntime and MacStudioRuntime adapters.
- This beta ships an unsigned Windows x64 installer and source archive; Apple Silicon macOS packaging/notarization, bare-metal VC++/WebView2 first-install, and foreground interactive checks remain pending.
