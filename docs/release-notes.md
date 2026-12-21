## 2.2.0-beta.2 — 2026-12-21

- 新增 ACE Music V1 Flash 作为新一代默认音乐创作引擎，支持从 GitHub 官方发行版校验 SHA-256 自动下载 acemusic.exe、自动配置环境与下载适配本机显卡的量化权重，并直接内嵌运行与释放显存。
- 补齐 Faster-Whisper Large v3 Turbo 为默认字幕模型；全量核验 28 个组件上游地址与安装链路（含 bs-roformer-infer v0.3.0、Subtitle Edit v5.5.0、F5-TTS 1.2.0、mt3-infer v0.2.0）。
- 保留 2.2.0-beta.1 全部架构升级：统一 AuroraAudioStudio.Core、离线 Web Audio 多轨同步波形混音试听器、交互式乐谱钢琴卷帘预览与 Avalonia 12 跨平台统一桌面预览端源码。
- 仓库新增仅正式版可用的 Apple Silicon macOS GitHub Actions 自动签名公证工作流（已干跑验证通过）。
- 本次 Beta 仅提供未签名 Windows x64 安装包与纯净源码包；macOS 仅在正式版发布，缺 VC++/WebView2 裸机首装仍待验收。

- Added ACE Music V1 Flash as the new default music generation engine with SHA-256-verified acemusic.exe download from official GitHub Releases, automated setup and GPU-tuned weight download, and embedded native serving with clean VRAM release.
- Marked Faster-Whisper Large v3 Turbo as the default subtitle model and verified all 28 component upstream endpoints and installers (including bs-roformer-infer v0.3.0, Subtitle Edit v5.5.0, F5-TTS 1.2.0, and mt3-infer v0.2.0).
- Retains all 2.2.0-beta.1 upgrades: unified AuroraAudioStudio.Core, offline Web Audio multi-stem synchronized waveform mixer, interactive score piano-roll preview, and Avalonia 12 cross-platform unified desktop preview source.
- Added and dry-run verified a formal-only Apple Silicon macOS signing & notarization GitHub Actions workflow.
- This beta ships an unsigned Windows x64 installer and clean source archive only; macOS packages ship on formal releases only, and bare-metal VC++/WebView2 first-install remains untested.
