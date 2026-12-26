## 2.3.1 — 2026-12-27

- 全面修复双端核心功能与稳定性：解决 macOS 内嵌工作台未注入本地化与样式脚本、ACE Music V1 Flash 成品未自动收录至成品库与运行验证状态、Windows 安装后由 Inno Setup RedirectionGuard 继承导致的 uv `os error 448`（不受信任装入点）失败，以及无外置音频时乐谱预览无法使用内置 Web Audio 合成回放等问题。
- 全面加固更新与模型生命周期：应用更新与模型检查在 GitHub API 403/429 匿名限流时自动降级至已核验官网清单与官方直连（并支持可选 Token 与 5 分钟缓存）；ACE Music V1 Flash 更新复用现有权重避免重复拷贝 14 GB；Windows 模型卡片锁定右侧按钮列宽防截断，并补齐深色主题弹窗/混音/乐谱一致性、四语种完整译文及长路径支持。
- 同步加固双端工程与 CI 流水线：升级 Windows 内置工具链至 uv 0.14.0 / MinGit 2.56.1.2 / FFmpeg 9.1（全量 SHA-256 核验），修复工作台繁中乱码与日语识别关键词，锁定 macOS 仅发布正式版与依赖锁校验，并将全部 GitHub Actions 动作固定至 Commit SHA。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Fixed critical dual-platform issues: macOS embedded workbenches now receive Mineral Studio localization and styling scripts; ACE Music V1 Flash outputs automatically import into Results and update verified run status on both platforms; Windows launches now strip inherited Inno Setup RedirectionGuard so uv no longer fails with `os error 448` on managed Python junctions; and Score Preview falls back to multi-tempo Web Audio synth playback when no review WAV is loaded.
- Hardened app and model lifecycles: app and model update checks now fall back gracefully on GitHub API 403/429 rate limits (with verified snapshot fallback, optional token auth, and 5-minute caching); ACE Music V1 Flash updates reuse existing weights without copying 14 GB; Model Center cards keep a fixed action column so Update/Uninstall buttons never clip; and Dark theme, 4-language translations, long-path awareness, and Recycle Bin safety guards are aligned end-to-end.
- Updated bundled Windows tools to verified SHA-256 releases (uv 0.14.0, MinGit 2.56.1.2, FFmpeg 9.1), fixed Traditional Chinese workbench mojibake and Japanese audio capture keywords, enforced macOS formal-only distribution and NuGet lockfile verification, and SHA-pinned all GitHub Actions workflows.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.
