## 2.2.1 — 2026-12-21

- 修复 Windows 通过安装程序结束页自动启动 Aurora 时，因继承 Inno Setup RedirectionGuard（ProcessRedirectionTrustPolicy）导致 uv 与 ACE Music V1 Flash 无法遍历 Python 目录联接并报 os error 448 的问题；启动时自动通过 Explorer 无感重启为干净桌面进程。
- 保留 2.2.0 全部核心升级：ACE Music V1 Flash 新一代默认音乐引擎与自动配置、Faster-Whisper Large v3 Turbo 默认字幕模型、离线 Web Audio 多轨同步波形混音试听器、交互式乐谱钢琴卷帘预览，以及 GitHub API 403/429 限流自动回退官网 CDN 清单。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Fixed an issue on Windows where launching Aurora directly from the Inno Setup finish page inherited RedirectionGuard (ProcessRedirectionTrustPolicy), causing uv and ACE Music V1 Flash model updates to fail with os error 448 on Python directory junctions; Aurora now automatically re-dispatches a clean desktop process via Explorer.
- Retains all 2.2.0 upgrades: ACE Music V1 Flash default music engine with automated setup, Faster-Whisper Large v3 Turbo default subtitle model, offline Web Audio multi-stem synchronized mixer, interactive score piano-roll preview, and automatic GitHub Pages CDN fallback on GitHub API 403/429 rate limits.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.
