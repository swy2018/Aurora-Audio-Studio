## 2.2.2 — 2026-12-21

- macOS 新增 ACE Music V1 Flash 原生识别与运行适配：自动检测本机已安装的 acemusic / ACE Music.app 与权重目录，并支持在 Mac 上直接自动下载配置与内嵌运行工作台。
- 修复 macOS 更新 BS-RoFormer / YourMT3+ 等运行环境时，因 GitHub API 403/429 限流导致卡在“安装 Mac 运行环境”并失败的问题，自动回退使用 git ls-remote 解析最新正式标签（不消耗 GitHub API 额度）。
- 完整保留 2.2.1 / 2.2.0 全部升级：Windows 安装器 RedirectionGuard 继承自动通过 Explorer 无感重启（修复 uv os error 448）、GitHub API 403/429 官网 CDN 清单回退、离线 Web Audio 多轨波形混音试听器与交互式乐谱钢琴卷帘预览。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Added native macOS ACE Music V1 Flash detection, auto-installer, and embedded workbench support: automatically recognizes existing local acemusic / ACE Music.app binaries and weights directories on Apple Silicon Macs.
- Fixed macOS model environment updates (such as BS-RoFormer and YourMT3+) failing at the runtime setup stage when GitHub API returns 403/429 rate limits by falling back cleanly to git ls-remote formal tag resolution.
- Retains all 2.2.1 / 2.2.0 upgrades: automatic Explorer re-dispatch when Inno Setup RedirectionGuard is inherited on Windows (fixing uv os error 448), GitHub Pages CDN fallback for app updates, offline Web Audio multi-stem mixer, and interactive score piano-roll preview.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.
