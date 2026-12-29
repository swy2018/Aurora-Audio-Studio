# Aurora Audio Studio 更新日志 / Changelog

## 2.4.0 — 2026-12-29

- 原生接入 Qwen3-ASR 离线字幕与 IndexTTS-2.5 配音工作台：新增双端共享离线字幕执行器 Qwen3-ASR 0.6B/1.7B（自动联动 Qwen3-ForcedAligner 0.6B 词级对齐与无损原文回退）与 IndexTTS-2.5 原生嵌入式配音工作台（含 4 项离线辅助模型预下载与三组件原子回退）；支持 WAV/FLAC（含 32-bit 与 RFC 校验）/MP3/M4A/OGG 严格结构校验、多格式成片自动入库、成品库一键流转（分轨 / MIDI / 全分轨 MIDI / 字幕）及递归文件夹拖拽导入。
- 升级乐谱预览 2.0、多轨混音 WAV 导出与双端成品库交互：乐谱预览新增离屏画布缓存、0–127 全音域切换、试听 WAV/合成器 A/B 切换与安全 A-B 区间循环；多轨混音器新增 OfflineAudioContext 原生分块 WAV 导出（256 MB 校验与全静音保护）、原混音 A/B、实时 dB 读数并排除派生混音叠轨；WinUI 活动/文件列表升级增量刷新并补齐纵向滚动，双端成品库新增实时搜索与分类筛选。
- 强化运行时性能、模型安装事务与回归防护：核心查表与正则迁移至 FrozenDictionary/FrozenSet 与 [GeneratedRegex]；模型安装事务新增可信来源标记、原子提交逆转（兼容只读 .git 对象）与 7 天超期备份清理；完成 6 工程 0 警告构建、60 项 2.4.0 专项回归、6 种真实 FFmpeg 编码音频校验及 7 轮官方 Codex 只读交叉盲审（CLEAN 签收），并在本机 Windows 实测验证 Qwen3-TTS / ACE Music V1 Flash / Faster-Whisper 真实产出。
- 双端正式版同步发布：提供 Windows x64 安装包（未签名，随附 SHA-256 与纯净源码包）及 Apple Silicon macOS 安装包（GitHub Actions macos-15 构建、Developer ID 签名与 Apple 公证，随附 SHA-256 与 macOS 源码包）。macOS 端本地大模型多 GB 实机推理表现仍取决于用户芯片与内存配置。

- Added native Qwen3-ASR offline subtitles and IndexTTS-2.5 voice workbench: introduced the shared Qwen3-ASR 0.6B/1.7B offline subtitle runner (with automatic Qwen3-ForcedAligner 0.6B word alignment and lossless transcript fallback) and native IndexTTS-2.5 embedded voice workbench (with 4 offline auxiliary hf_cache pre-downloads and atomic 3-component rollback); added strict WAV/FLAC (including 32-bit & RFC CRC checks)/MP3/M4A/OGG structural validation, multi-format workbench capture, universal Results handoffs (Separation / MIDI / All-Stems MIDI / Subtitles), and recursive folder drag-and-drop.
- Upgraded Score Preview 2.0, Stem Mixer 2.0 WAV export, and dual-platform Results UX: Score Preview adds offscreen static canvas caching, full 0–127 pitch range toggle, Review WAV vs. Synth A/B with fallback, and clamped A-B loop playback; Stem Mixer adds native chunked OfflineAudioContext PCM16 WAV export (256 MB cap & muted-all guard), Original Mix A/B, live dB readout, and authoritative stem discovery excluding exported mixes; WinUI activity/file lists use incremental collection sync with proper scrolling, and Results adds live search & kind filters on both platforms.
- Hardened runtime performance, transactional installs, and automated verification: migrated hot lookups/regexes to FrozenDictionary/FrozenSet and [GeneratedRegex]; added trusted-origin markers, atomic CommitWithReceipt/RevertCommit (safe with read-only .git objects), and 7-day stale backup pruning; verified with zero-warning Release builds across 6 .NET projects, 60 2.4.0 regression checks, 6 real FFmpeg-encoded audio fixtures, 7 rounds of read-only Codex cross-review (CLEAN), and real local Windows runs on Qwen3-TTS, ACE Music V1 Flash, and Faster-Whisper.
- Dual-platform formal release: ships unsigned Windows x64 installer with SHA-256 and clean source archive, alongside Developer ID signed & Apple notarized Apple Silicon macOS DMG (built on GitHub Actions macos-15) with SHA-256 and macOS source archive. Real multi-GB local model inference performance on macOS depends on local Apple Silicon hardware and unified memory.

## 2.4.0-beta.1 — 2026-12-27

- 补齐核心原生模型接入与多格式音频管线：新增双端共享离线字幕执行器 Qwen3-ASR 0.6B/1.7B（自动联动 Qwen3-ForcedAligner 0.6B 词级对齐与无损原文回退）与 IndexTTS-2.5 原生嵌入式配音工作台（含 4 项离线辅助模型预下载与三组件原子回退）；支持 WAV/FLAC（含 32-bit 与 RFC 校验）/MP3/M4A/OGG 结构校验、多格式成片自动入库、成品库一键流转（分轨 / MIDI / 全分轨 MIDI / 字幕）及递归文件夹拖拽导入。
- 升级乐谱预览 2.0、多轨混音导出与双端交互：乐谱预览新增离屏画布缓存、0–127 全音域切换、试听 WAV/合成器 A/B 切换与安全 A-B 区间循环；多轨混音器新增 OfflineAudioContext 原生分块 WAV 导出（256 MB 校验与全静音保护）、原混音 A/B、实时 dB 读数并排除派生混音叠轨；WinUI 活动/文件列表升级增量刷新并补齐纵向滚动，双端成品库新增实时搜索与分类筛选。
- 强化运行时性能、事务恢复与回归防护：核心查表与正则全面迁移至 FrozenDictionary/FrozenSet 与 [GeneratedRegex]；模型安装事务新增可信来源标记、原子提交逆转（含只读 .git 兼容）与 7 天超期备份清理；完成 6 工程 0 警告构建、60 项 2.4.0 专项回归、6 种真实 FFmpeg 编码音频校验及 7 轮官方 Codex 只读交叉盲审（最终签收 CLEAN）。
- 本次为 Windows x64 预发布测试版（未签名，随附 SHA-256 与纯净源码包）；按策略 macOS 仅发布公证正式版，正式通道维持 2.3.2；多 GB 真权重端到端 GPU/CPU 实测与 Apple Silicon 真机验收留待正式版前补齐。

- Expanded native local model engines and multi-format audio pipelines: added shared offline Qwen3-ASR 0.6B/1.7B subtitle execution (with automatic Qwen3-ForcedAligner 0.6B word alignment and lossless transcript fallback) and native IndexTTS-2.5 embedded voice workbench (with offline auxiliary hf_cache pre-downloads and atomic 3-component rollback); added strict WAV/FLAC (including 32-bit & RFC CRC checks)/MP3/M4A/OGG structural validation, multi-format workbench capture, universal Results handoffs (Separation / MIDI / All-Stems MIDI / Subtitles), and recursive folder drag-and-drop.
- Upgraded Score Preview 2.0, Stem Mixer 2.0 WAV export, and dual-platform UX: Score Preview now features offscreen static canvas caching, full 0–127 pitch range toggle, Review WAV vs. Synth A/B with fallback, and clamped A-B loop playback; Stem Mixer adds native chunked OfflineAudioContext PCM16 WAV export (256 MB cap & muted-all guard), Original Mix A/B, live dB readout, and authoritative stem discovery excluding exported mixes; WinUI activity/file lists use incremental collection sync with proper scrolling, and Results adds live search & kind filters on both platforms.
- Hardened runtime performance, transaction recovery, and automated verification: migrated hot lookups/regexes to FrozenDictionary/FrozenSet and [GeneratedRegex]; added trusted-origin markers, atomic CommitWithReceipt/RevertCommit (safe with read-only .git objects), and 7-day stale backup pruning; verified with zero-warning Release builds across 6 .NET projects, 60 new 2.4.0 regression checks, 6 real FFmpeg-encoded audio fixtures, and 7 rounds of independent read-only Codex cross-review (signed off CLEAN).
- Ships as an unsigned Windows x64 Beta prerelease with SHA-256 and clean source archive; per policy macOS ships on notarized formal releases only and Stable remains 2.3.2. Real multi-GB weight inference on GPU/CPU and real Apple Silicon hardware verification remain pending before formal 2.4.0.

## 2.3.2 — 2026-12-27

- 全面修复双端核心功能与稳定性：解决 macOS 内嵌工作台未注入本地化与样式脚本、ACE Music V1 Flash 成品未自动收录至成品库与运行验证状态、macOS 嵌套符号链接输出目录（如 /var -> /private/var）导致回执路径校验失败、Windows 安装后由 Inno Setup RedirectionGuard 继承导致的 uv `os error 448`（不受信任装入点）失败，以及无外置音频时乐谱预览无法使用内置 Web Audio 合成回放等问题。
- 全面加固更新与模型生命周期：应用更新与模型检查在 GitHub API 403/429 匿名限流时自动降级至已核验官网清单与官方直连（并支持可选 Token 与 5 分钟缓存）；ACE Music V1 Flash 更新复用现有权重避免重复拷贝 14 GB；Windows / macOS 模型卡片锁定右侧按钮列宽防截断，并补齐深色主题弹窗/混音/乐谱一致性、四语种完整译文、原子化任务提交与长路径支持。
- 同步加固双端工程与 CI 流水线：升级 Windows 内置工具链至 uv 0.14.0 / MinGit 2.56.1.2 / FFmpeg 9.1（全量 SHA-256 核验），修复工作台繁中乱码与日语识别关键词，锁定 macOS 仅发布正式版与依赖锁校验（`osx-arm64`），并将全部 GitHub Actions 动作固定至 Commit SHA。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Fixed critical dual-platform issues: macOS embedded workbenches now receive Mineral Studio localization and styling scripts; ACE Music V1 Flash outputs automatically import into Results and update verified run status on both platforms; nested symlink canonicalization (such as macOS `/var -> /private/var` output links) now resolves cleanly during receipt validation; Windows launches strip inherited Inno Setup RedirectionGuard so uv no longer fails with `os error 448` on managed Python junctions; and Score Preview falls back to multi-tempo Web Audio synth playback when no review WAV is loaded.
- Hardened app and model lifecycles: app and model update checks now fall back gracefully on GitHub API 403/429 rate limits (with verified snapshot fallback, optional token auth, and 5-minute caching); ACE Music V1 Flash updates reuse existing weights without copying 14 GB; Model Center cards keep a fixed action column so Update/Uninstall buttons never clip; and Dark theme, 4-language translations, atomic task commits, long-path awareness, and Recycle Bin safety guards are aligned end-to-end.
- Updated bundled Windows tools to verified SHA-256 releases (uv 0.14.0, MinGit 2.56.1.2, FFmpeg 9.1), fixed Traditional Chinese workbench mojibake and Japanese audio capture keywords, enforced macOS formal-only distribution and `osx-arm64` NuGet lockfile verification, and SHA-pinned all GitHub Actions workflows.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.

## 2.3.1 — 2026-12-27

- 全面修复双端核心功能与稳定性：解决 macOS 内嵌工作台未注入本地化与样式脚本、ACE Music V1 Flash 成品未自动收录至成品库与运行验证状态、Windows 安装后由 Inno Setup RedirectionGuard 继承导致的 uv `os error 448`（不受信任装入点）失败，以及无外置音频时乐谱预览无法使用内置 Web Audio 合成回放等问题。
- 全面加固更新与模型生命周期：应用更新与模型检查在 GitHub API 403/429 匿名限流时自动降级至已核验官网清单与官方直连（并支持可选 Token 与 5 分钟缓存）；ACE Music V1 Flash 更新复用现有权重避免重复拷贝 14 GB；Windows 模型卡片锁定右侧按钮列宽防截断，并补齐深色主题弹窗/混音/乐谱一致性、四语种完整译文及长路径支持。
- 同步加固双端工程与 CI 流水线：升级 Windows 内置工具链至 uv 0.14.0 / MinGit 2.56.1.2 / FFmpeg 9.1（全量 SHA-256 核验），修复工作台繁中乱码与日语识别关键词，锁定 macOS 仅发布正式版与依赖锁校验，并将全部 GitHub Actions 动作固定至 Commit SHA。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Fixed critical dual-platform issues: macOS embedded workbenches now receive Mineral Studio localization and styling scripts; ACE Music V1 Flash outputs automatically import into Results and update verified run status on both platforms; Windows launches now strip inherited Inno Setup RedirectionGuard so uv no longer fails with `os error 448` on managed Python junctions; and Score Preview falls back to multi-tempo Web Audio synth playback when no review WAV is loaded.
- Hardened app and model lifecycles: app and model update checks now fall back gracefully on GitHub API 403/429 rate limits (with verified snapshot fallback, optional token auth, and 5-minute caching); ACE Music V1 Flash updates reuse existing weights without copying 14 GB; Model Center cards keep a fixed action column so Update/Uninstall buttons never clip; and Dark theme, 4-language translations, long-path awareness, and Recycle Bin safety guards are aligned end-to-end.
- Updated bundled Windows tools to verified SHA-256 releases (uv 0.14.0, MinGit 2.56.1.2, FFmpeg 9.1), fixed Traditional Chinese workbench mojibake and Japanese audio capture keywords, enforced macOS formal-only distribution and NuGet lockfile verification, and SHA-pinned all GitHub Actions workflows.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.

## 2.3.0 — 2026-12-25

- 全新「Mineral Studio · 青岚制图」浅色主调设计体系（同步支持深色与高对比度主题），重构导航、首页四步制作流、卡片层级与克制微动效，官网与 GitHub 图文视觉同步焕新。
- 统一内嵌 AI 模型工作台与原生壳层视觉（针对 ACE Music V1 Flash 与 Gradio 工作台修复暗色配色注入及 10-bit HDR 色彩还原），并升级专业音频工作流：支持沉浸式可折叠侧栏、工具页批处理置顶与一键转入后续流程，以及弹窗态安全快捷键。
- 专项优化切页与页面刷新性能：模型健康检查跳过虚拟环境与缓存目录，配合异步刷新、状态缓存、增量列表更新、按需本地化与脏标记草稿保存，大幅缓解切页卡顿；同步全面补齐 Windows / macOS 模型更新检查在 GitHub API 403/429 限流下的自动降级（git ls-remote、expanded_assets、Token 支持与 5 分钟缓存），消除匿名限流导致的批量检查失败。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Introduced the new "Mineral Studio" light-first design system (with Dark and High Contrast themes) across the desktop apps and redesigned official website, refreshing navigation, the 4-stage home production pipeline, surface hierarchy, and subtle motion.
- Unified embedded AI model workbenches with the native shell (fixing ACE Music V1 Flash and Gradio theme injection and 10-bit HDR color fidelity) and upgraded pro-audio workflows: collapsible full-bleed Studio inspector, above-the-fold batch utilities with one-click downstream handoff, and modal-safe keyboard shortcuts.
- Optimized tab-switching responsiveness (skipping virtual environments and caches during model health scans, plus async refreshes, state caching, incremental list updates, on-demand localization, and dirty-tracked draft persistence) and hardened Windows & macOS model update checks against GitHub API 403/429 rate limits via git ls-remote, expanded_assets, optional token support, and 5-minute metadata caching.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.

## 2.3.0-beta.1 — 2026-12-25

- 全新「Mineral Studio · 青岚制图」浅色主调设计体系（同步支持深色与高对比度主题），重构导航、首页四步创作流、卡片层级与克制的微动效。
- 统一内嵌 AI 模型工作台与原生壳层视觉（针对 ACE Music V1 Flash 及 Gradio 工作台修复配色注入与 HDR 色彩还原），并升级专业音频工作流：支持沉浸式可折叠侧栏、工具页批处理置顶与一键转入后续流程，以及弹窗态安全快捷键。
- 专项优化标签页切换与页面刷新性能：模型健康检查跳过虚拟环境与缓存目录（冷扫描显著提速），配合异步刷新、状态缓存、增量列表更新、按需本地化与脏标记草稿保存，大幅缓解切页卡顿且不降低视觉质量。
- 本次为 Windows 预览测试版，提供未签名 Windows x64 安装包与对应纯净源码包；macOS 仅随正式版签名公证发布（当前正式版仍为 Windows/macOS 2.2.3）；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Introduced the new "Mineral Studio" light-first design system (with full Dark and High Contrast themes), redesigning navigation, the 4-stage home production pipeline, surface hierarchy, and subtle motion cues.
- Unified embedded AI model workbenches with the native shell (fixing ACE Music V1 Flash and Gradio theme injection and 10-bit HDR color fidelity) and upgraded pro-audio workflows: collapsible full-bleed Studio inspector, above-the-fold batch utilities with one-click downstream handoff, and modal-safe keyboard shortcuts.
- Optimized tab-switching and page-refresh responsiveness without sacrificing visual quality: model health scanning now skips virtual environments and caches, combined with async refreshes, state caching, incremental list updates, on-demand localization, and dirty-tracked draft persistence.
- Ships as a Windows preview prerelease with an unsigned Windows x64 installer and matching clean source archive; macOS ships on formal notarized releases only (current Stable remains Windows/macOS 2.2.3); bare-metal Windows first-install without VC++/WebView2 remains untested.

## 2.2.3 — 2026-12-22

- 修复 macOS 内置 Git 缺少 git-submodule 及辅助脚本，导致 BS-RoFormer / YourMT3+ 等 git+https:// 源码更新报错失败的问题，并在 macOS 打包流程增加隔离环境 git submodule status 自检与 uv pip install 有限重试。
- 全面补齐 macOS 更新检查（source_updates.py 与 subtitle_edit.py）在 GitHub API 403/429 限流下的自动降级（git ls-remote + 版本比较 + Token 支持 + 5 分钟元数据缓存），不再因匿名限流中断批量更新。
- 增强 macOS ACE Music V1 Flash 自动探测（支持 ~/.local/share/acemusic/models）与 APFS COW 零拷贝导入复用本机已有权重（避免重复下载 10 GB），并补齐虚拟环境失败回收、旧环境清理与同族共享环境更新去重。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Fixed macOS bundled Git missing git-submodule and helper scripts, which caused git+https:// source updates (BS-RoFormer, YourMT3+) to fail; added an isolated git submodule status self-check to the macOS packaging pipeline and bounded retries for uv pip install.
- Hardened macOS update checks (source_updates.py and subtitle_edit.py) against GitHub API 403/429 rate limits across compare, HEAD, and release endpoints with git ls-remote fallbacks, optional GITHUB_TOKEN/GH_TOKEN support, and 5-minute metadata caching.
- Added macOS ACE Music V1 Flash detection for ~/.local/share/acemusic/models with APFS copy-on-write (cp -cR) zero-copy import of existing local weights, plus failed venv cleanup, stale venv pruning, and shared-family batch update deduplication.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.

## 2.2.2 — 2026-12-21

- macOS 新增 ACE Music V1 Flash 原生识别与运行适配：自动检测本机已安装的 acemusic / ACE Music.app 与权重目录，并支持在 Mac 上直接自动下载配置与内嵌运行工作台。
- 修复 macOS 更新 BS-RoFormer / YourMT3+ 等运行环境时，因 GitHub API 403/429 限流导致卡在“安装 Mac 运行环境”并失败的问题，自动回退使用 git ls-remote 解析最新正式标签（不消耗 GitHub API 额度）。
- 完整保留 2.2.1 / 2.2.0 全部升级：Windows 安装器 RedirectionGuard 继承自动通过 Explorer 无感重启（修复 uv os error 448）、GitHub API 403/429 官网 CDN 清单回退、离线 Web Audio 多轨波形混音试听器与交互式乐谱钢琴卷帘预览。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Added native macOS ACE Music V1 Flash detection, auto-installer, and embedded workbench support: automatically recognizes existing local acemusic / ACE Music.app binaries and weights directories on Apple Silicon Macs.
- Fixed macOS model environment updates (such as BS-RoFormer and YourMT3+) failing at the runtime setup stage when GitHub API returns 403/429 rate limits by falling back cleanly to git ls-remote formal tag resolution.
- Retains all 2.2.1 / 2.2.0 upgrades: automatic Explorer re-dispatch when Inno Setup RedirectionGuard is inherited on Windows (fixing uv os error 448), GitHub Pages CDN fallback for app updates, offline Web Audio multi-stem mixer, and interactive score piano-roll preview.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.

## 2.2.1 — 2026-12-21

- 修复 Windows 通过安装程序结束页自动启动 Aurora 时，因继承 Inno Setup RedirectionGuard（ProcessRedirectionTrustPolicy）导致 uv 与 ACE Music V1 Flash 无法遍历 Python 目录联接并报 os error 448 的问题；启动时自动通过 Explorer 无感重启为干净桌面进程。
- 保留 2.2.0 全部核心升级：ACE Music V1 Flash 新一代默认音乐引擎与自动配置、Faster-Whisper Large v3 Turbo 默认字幕模型、离线 Web Audio 多轨同步波形混音试听器、交互式乐谱钢琴卷帘预览，以及 GitHub API 403/429 限流自动回退官网 CDN 清单。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Fixed an issue on Windows where launching Aurora directly from the Inno Setup finish page inherited RedirectionGuard (ProcessRedirectionTrustPolicy), causing uv and ACE Music V1 Flash model updates to fail with os error 448 on Python directory junctions; Aurora now automatically re-dispatches a clean desktop process via Explorer.
- Retains all 2.2.0 upgrades: ACE Music V1 Flash default music engine with automated setup, Faster-Whisper Large v3 Turbo default subtitle model, offline Web Audio multi-stem synchronized mixer, interactive score piano-roll preview, and automatic GitHub Pages CDN fallback on GitHub API 403/429 rate limits.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.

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

## 2.1.0 — 2026-12-03

- Windows 与 Mac 支持整理多轨 MIDI、导出 MusicXML 和回放校对，保留原始文件。
- 修复取消分轨后立即关窗可能误报失败的问题，等待引擎和任务记录完成后再关闭。
- Mac 修复分轨 WAV 时长检查中的变量遮蔽错误；兼容更新后的随包工具。
- 提供 Windows x64 未签名安装包、已签名并公证的 Apple Silicon Mac 安装包及各自对应源码。缺 VC++/WebView2 的 Windows 裸机首装仍待验。
- 改进工作台停止提示与模型来源检查；Windows 卸载继续保留用户数据。

- Windows and Mac prepare multitrack MIDI scores, export MusicXML and audition arrangements without changing original files.
- Closing after canceling stem separation waits for the engine and task records instead of marking the task failed.
- Mac fixes a shadowed WAV reader in stem duration validation and supports updated bundled tools.
- Unsigned Windows x64 installer, signed and notarized Apple Silicon Mac package, and matching source archives. Windows first installation without VC++/WebView2 remains untested.
- Improved workbench stop messages and model source checks; Windows uninstall preserves user data.

## 2.1.0-beta.3 — 2026-12-03

- 请求取消任务时，界面不再同步等待引擎回调；批处理和关闭窗口也使用异步取消。
- Windows 工作台加载时若引擎已停止，会明确提示重新打开。
- Mac 源码修正字幕时间倒退并保留合法重叠；任务进度仅更新对应行。
- 本次提供未签名的 Windows x64 安装包和源码；Mac Beta 保持 2.0.2-beta.1，正式版保持 2.0.1。

- Canceling a task no longer makes the interface wait synchronously for engine callbacks, including during batch cancellation and window close.
- Windows explains when an engine stops before its workbench is ready.
- Mac source keeps subtitle start times ordered without suppressing overlapping speech and updates task progress in place.
- Unsigned Windows x64 installer and full source. Mac Beta remains 2.0.2-beta.1; Stable remains 2.0.1.

## 2.1.0-beta.2 — 2026-12-02

- Windows 卸载仅移除应用；所有账户的配置、任务、模型和作品均保留，避免使用另一管理员账户时清错数据。
- 修正任务队列暂停、恢复、取消及完成之间的并发更新，维护检查可区分受损的本地版本记录。
- 乐谱整理可在副本中补全有明确轨尾的音符，提示跳过无时长的音符；修正附点节奏符杠、导出计数及大谱操作。
- 分轨按实际解码的音轨长度校验；改善设置错误提示、诊断日志读取，以及 Mac 源码中的字幕边界、断点下载、预览和深色主题。
- 本次提供未签名 Windows x64 安装包与源码。Mac Beta 下载仍为 2.0.2-beta.1；双平台正式版仍为 2.0.1。

- Windows uninstall removes the application only and preserves every account’s preferences, history, models and work, including when another administrator supplies credentials.
- Synchronize pause, resume, cancellation and completion in the task queue. Damaged local source records are reported separately in model maintenance.
- Prepare dangling MIDI notes in a separate arrangement, with counts for closed and skipped notes. Correct dotted-rhythm beams, exported part counts and large-score interactions.
- Validate stems against decoded audio rather than video length. Improve settings feedback and diagnostic log access; Mac source includes subtitle normalization, resumable downloads, concurrent previews and dark-theme fixes.
- Unsigned Windows x64 installer and full source. Mac Beta remains 2.0.2-beta.1 pending native acceptance. Stable remains 2.0.1 on both platforms.

## 2.1.0-beta.1 — 2026-11-27

- 本轮提供 Windows 2.1.0-beta.1 与完整源码；Mac Beta 暂保留已验收的 2.0.2-beta.1，待 Mac 原生构建、签名及验收后补包。Stable 仍为 2.0.1。
- 字幕校对在格式错误、取消保存或写入失败时保留编辑内容；导出采用临时目录校验后完成，避免不完整文件被误认为成品。
- 增加设置与草稿恢复入口，恢复前保留原始文件；改进 Mac 草稿保存失败时的退出选择、工作台启动状态和深色主题对比度。
- Windows 更新后优先以普通桌面用户身份启动；回退至不支持安全重启的旧正式版时提示手动重新打开，保留用户设置和作品。
- BS-RoFormer 与 YourMT3 区分正式源码、未发布修订和权重更新。正式版优先，无正式发布时检测日期版本；较新或分叉的本地源码不会被自动降级。
- Windows Basic Pitch 新安装与主动维护使用较轻的 ONNX 环境，保留可工作的旧环境。短样本与 TensorFlow 输出音符、时间一致；不代表识别精度提升。
- 新增 MIDI 乐谱整理：多文件声部合并、节拍量化、乐器与音域提示、可选音符简化、MusicXML 和整理版 MIDI 导出、合成音色回放校对。原始 MIDI 保留，正式演奏前仍需人工复核。
- 补充分轨完整性和时长检查、关键回归及随包工具完整性核验。Windows 包未签名；全新操作系统、所有可选模型和长素材不在本轮验收范围。

- This release provides Windows 2.1.0-beta.1 and full source. Mac Beta remains the accepted 2.0.2-beta.1 until native building, signing and acceptance are completed. Stable remains 2.0.1.
- Subtitle edits survive validation errors, canceled saving and write failures. Exports are staged and validated before final promotion so incomplete files are not presented as finished results.
- Add explicit settings and draft recovery with original-file preservation. Improve Mac exit choices after draft-save failures, workbench startup state and dark-theme contrast.
- Windows updates request an ordinary desktop-user restart. Rollback to older stable versions without safe restart support asks users to reopen manually, preserving settings and creations.
- Track BS-RoFormer and YourMT3 formal source releases, unreleased revisions and weights separately. Prefer formal releases; use dated revisions only when no formal release exists. Newer or diverged local source is not automatically downgraded.
- New Windows Basic Pitch installations and user-requested maintenance use a lighter ONNX environment while preserving working legacy environments. Notes and timing matched TensorFlow on the short fixture; this is not a transcription-accuracy improvement.
- Add MIDI score preparation: synchronized part merging, rhythm quantization, instrument/range warnings, optional note simplification, MusicXML and arranged-MIDI export, and synthesized reference playback. Original MIDI is preserved; human review is required before performance.
- Extend stem completeness/duration checks, critical regression coverage and bundled-tool verification. The Windows installer is unsigned. Pristine operating systems, every optional model and long inputs were not covered in this acceptance.

## 2.0.2-beta.1 — 2026-10-09

- Windows 与 Mac 2.0.2-beta.1 安装包及完整源码现已提供；Mac Apple Silicon 包已签名、公证并完成原生验收，Stable 继续提供 2.0.1。
- 改进未预装开发环境时的模型安装：应用随附 Git、音频工具和环境管理组件，安装程序包含 Visual C++ 与 WebView2 前置组件；Python 与模型依赖按需部署到隔离目录。
- 修复 Whisper 共享组件缺失、部分模型依赖冲突、CUDA 依赖被替换、ACE 权重不完整及下载文件漏选等首次安装问题。
- Basic Pitch 的大型依赖支持保留断点、备用下载服务和官方 SHA-256 校验，并修复运行依赖缺失导致无法启动的问题。
- 改进长任务进度反馈与取消收尾，避免取消后下载进程继续运行；保留已有模型、设置和作品。
- 修复 SoX 在不同 Windows 系统语言下无法读取中文等文件名的问题；进程级 UTF-8 清单随包提供，不改系统设置。完整 Unicode 支持需要 Windows 10 1903 或更新版本。
- Windows 隔离环境已验证 11 个引擎的短样本输出；Basic Pitch 的 12 音符样本音高全部匹配，但不代表复杂乐曲或演出总谱精度。
- Windows 包未签名。Mac 已验证隔离首次安装、九个模型短样本及升级回退；全新操作系统、Intel Mac、全部可选模型与长素材未覆盖。首次模型下载需要网络。

- Windows and Mac 2.0.2-beta.1 installers and full source are available. The Apple Silicon package is signed, notarized and natively tested; Stable remains 2.0.1.
- Improve model setup without preinstalled developer tools. Aurora includes Git, audio tools and environment management; setup includes Visual C++ and WebView2 prerequisites. Python and model dependencies are provisioned on demand in isolated directories.
- Fix missing Whisper shared components, model dependency conflicts, CUDA dependency replacement, incomplete ACE weights and omitted download files during first installation.
- Basic Pitch retains partial downloads of its large dependency, supports an alternate download server and verifies the official SHA-256. Fix a missing runtime dependency that prevented startup.
- Improve progress feedback and cancellation cleanup so downloads do not keep running after cancellation. Existing models, settings and outputs are preserved.
- Fix SoX file access across Windows system languages using a bundled per-process UTF-8 manifest, without changing system settings. Full Unicode support requires Windows 10 1903 or newer.
- Short-output acceptance covers 11 engines in isolated Windows environments. All 12 pitches in the Basic Pitch test fixture matched; this does not establish complex-music or performance-score accuracy.
- The Windows installer is unsigned. Mac acceptance covers isolated first setup, short outputs from nine models, update and rollback. Pristine operating systems, Intel Macs, every optional model and long inputs were not tested. First model downloads require network access.

## 2.0.1 — 2026-10-04

- Windows 与 Mac 2.0.1 正式版均已发布；Mac Apple Silicon 安装包已完成实机验收、Developer ID 签名与 Apple 公证。
- 修复部分桌面启动环境下 Qwen 工作台报“句柄无效”的问题，统一后台引擎与维护工具的非交互输入处理。
- 修正引擎日志中中文路径的编码；维护检查明确区分文件齐全与实际运行验证。
- 包含 2.0.1 测试版的任务取消后重试、批量成果保存、更新缓存恢复、字幕导出及卸载数据保护修复。
- 保留四语言界面、窄窗口和日语排版改进；旧版配置、处理记录与用户成品受到原有保护。
- Windows 安装包未签名。Mac 已验证八个已安装模型的短样本、四语言界面及升级回退；未安装模型、长素材与 Intel Mac 不在本次实机验收范围内。

- Windows and Mac 2.0.1 Stable are available. The Apple Silicon package has passed native Mac acceptance, Developer ID signing and Apple notarization.
- Fix Qwen workbench startup failing with an invalid handle in some desktop launch environments. Background engines and maintenance tools now receive valid non-interactive input.
- Preserve Unicode paths in engine logs and distinguish file completeness from verified operation in maintenance results.
- Includes the 2.0.1 Beta fixes for retry after cancellation, batch result preservation, update-cache recovery, subtitle export and uninstall data protection.
- Retains four-language, compact-window and Japanese typography improvements, with existing safeguards for settings, processing records and user outputs.
- The Windows installer is unsigned. Mac acceptance covers short samples on eight installed models, four UI languages, update and rollback. Missing models, long inputs and Intel Macs were not tested.

## 2.0.1-beta.2 — 2026-10-01

- Windows 与 Mac 均提供 2.0.1-beta.2。Mac Apple Silicon 安装包已完成实机验收、Developer ID 签名与 Apple 公证；正式版仍为 2.0.0。
- Windows 卸载仅清除明确的设置与任务历史文件，不递归删除配置目录，保护自定义目录中的模型、素材和成品。
- 修复取消后重试、更新失败缓存恢复，以及静音字幕连同识别记录导出；保留原有取消和完整性校验。
- 处理记录增加字段结构校验与原件保留，批量任务保存不再覆盖较新的任务和成果索引。
- Mac 增加工作台忙碌保护、分轨模式一致性，以及引擎身份和可操作界面就绪检查。
- Mac 环境修复在独立目录安装并通过检查后切换，失败保留旧环境；隔离不同版本的下载暂存，并明确权重更新检查范围。
- 修复窄窗口下工作台空白状态的居中和日语标题裁切，布局按实际可用空间适配。
- Windows 安装包未签名。Mac 实测覆盖代表性短样本，不代表所有模型、长素材或其他 macOS 版本均已验收。

- Windows and Mac 2.0.1-beta.2 are available. The Mac Apple Silicon package has passed native acceptance, Developer ID signing and Apple notarization; Stable remains 2.0.0.
- Windows uninstall clears only explicitly listed preference and task-history files. It no longer recursively deletes the settings directory, preserving custom model, media and output folders.
- Fix explicit retry after cancellation, recovery from corrupt update caches, and silent-subtitle exports with recognition evidence. Cancellation and integrity protections remain in place.
- Validate processing-record fields while preserving invalid originals. Batch saves retain newer task and result indexes.
- Mac adds active-workbench protection, matching stem modes, and engine identity plus usable-interface readiness checks.
- Mac environment repair installs and validates an independent candidate before activation, preserving the old environment on failure. Download staging is separated by revision and weight-update coverage is stated explicitly.
- Fix empty-workbench alignment and clipped Japanese headings in compact windows using the actual available viewport.
- The Windows installer is unsigned. Mac acceptance covers representative short samples, not every model, long input, or other macOS version.

## 2.0.1-beta.1 — 2026-09-27

- Windows 与 Mac 均提供 2.0.1-beta.1，Mac Apple Silicon 安装包已通过 Developer ID 签名与 Apple 公证；正式版保持 2.0.0。
- 修复日语选择框字体拥挤与对齐，活动记录可随四语言界面重新显示；空白预览不再叠加播放控件。
- 增加素材音轨和解码预检、成品时长／声道／MIDI 音符／字幕条数摘要；分轨可直接加入 MIDI 草稿并保留来源记录。MIDI 仍需人工校对。
- 加强 WAV、MIDI、SRT 结构校验，避免缺失或损坏的结果被报告为成功。存储异常时保留旧记录，暂停新任务并提供重试入口。
- 模型检查明确校验范围；支持固定版本缺失及损坏文件的定向修复。补充功能与状态筛选、预设说明和自定义模型状态。
- 优化大型处理记录库刷新，官网增加已核验下载清单回退；正式版与 Beta、Windows 与 Mac 下载保持独立。
- Windows 安装包未签名。Beta 建议先用短素材试用，升级前请备份重要配置与作品。

- Windows and Mac 2.0.1-beta.1 are available. The Mac Apple Silicon package is Developer ID signed and Apple notarized; Stable remains 2.0.0.
- Improve Japanese picker typography and alignment, re-render activity messages when switching among four UI languages, and remove playback controls from empty previews.
- Check input audio streams and decoding before processing. Show duration, channels, MIDI notes and subtitle counts. Send stems to a MIDI draft with source links preserved. MIDI still needs human review.
- Strengthen WAV, MIDI and SRT validation so missing or damaged output cannot be reported as success. Preserve records, pause new work and offer retry when storage is unavailable.
- State model verification scope clearly and repair missing or damaged files for the installed revision. Add feature/status filters, preset explanations and a Custom model state.
- Speed up large processing libraries and add a verified website download snapshot fallback. Stable/Beta and Windows/Mac packages remain separate.
- The Windows installer is unsigned. Test Beta with short inputs and back up important settings and work before upgrading.

## 2.0.0 — 2026-09-13

- Windows 与 Mac 2.0.0 正式版现已提供。Mac 安装包使用 Developer ID 签名并通过 Apple 公证。
- 音乐创作、配音与声音克隆、歌声转换、分轨、MIDI 扒谱和字幕制作，集中在本地工作台完成。
- 完善工作台连接、处理设置保存、任务与成品关联，以及模型局部修复和应用版本回退。
- Aurora 的任务状态与运行提示支持简体中文、繁体中文、英文和日文，并随界面语言切换。
- 运行日志区分 Aurora 提示与引擎原始输出，保留错误详情、退出码和文件路径，便于排查问题。
- 修复 Mac 模型维护日志无法写入时意外退出的问题，检查与维护操作可正常结束并恢复界面状态。
- 正式版适合日常使用，Beta 通道可选。Windows 安装包未代码签名；升级或回退前请备份重要配置与作品。

- Windows and Mac 2.0.0 Stable are available. The Mac installer is Developer ID signed and Apple notarized.
- Create music, voiceovers, voice clones, converted vocals, stems, MIDI, and subtitles in one local workspace.
- Improve workbench connections, saved processing settings, task-to-result links, targeted model repair, and application rollback.
- Aurora task status and runtime messages follow the interface language: Simplified Chinese, Traditional Chinese, English, or Japanese.
- Logs distinguish Aurora messages from original engine output and retain error details, exit codes, and file paths for troubleshooting.
- Fix a Mac crash when model-maintenance logs cannot be written, allowing checks and maintenance to finish and restore the interface state.
- Stable is recommended for everyday use; Beta is optional. The Windows installer is unsigned. Back up important settings and work before upgrading or reverting.

## 2.0.0-beta.4 — 2026-09-13

- Mac 2.0 Beta 4 修复回退到 1.9.9 后的启动提示兼容问题；Windows 同步提供 Beta 4，功能与 Beta 3 保持一致。
- 可在设置或关于页选择“回退到上一个正式版”，确认目标版本和数据兼容提醒后执行。
- 应用替换期间临时保留旧应用，验证成功后清除；失败时尝试恢复。无法清理时明确提示，不影响模型自身的备份。
- 优化 Aurora 自有四语言文案。模型、配置、素材和成品独立保留。
- Beta 需主动选择，正式版仍为 1.9.9。升级或回退前请备份重要配置与作品；不同模型、设备及长任务仍需分别验证。

- Mac 2.0 Beta 4 fixes the startup notification after reverting to 1.9.9. Windows also offers Beta 4, with the same functionality as Beta 3.
- Choose Revert to previous stable release in Settings or About, then confirm the target version and data-compatibility warning.
- The old app is kept temporarily during replacement and removed after validation; failures attempt restoration. Cleanup failures are reported, and model backups remain independent.
- Refine Aurora-authored copy in four languages. Models, settings, source media, and results remain separate.
- Beta is opt-in; Stable remains 1.9.9. Back up important settings and work before upgrading or reverting. Other models, devices, and long-running tasks require separate validation.

## 2.0.0-beta.3 — 2026-09-13

- Windows 2.0 Beta 3：改进工作台连接、任务管理和模型维护。Mac 当前仍为 Beta 2，Beta 3 将由 Mac 端单独构建。
- 修复部分 Gradio 工作台已连接但操作区空白的问题，以及 ACE-Step 启动兼容问题。
- Windows 分轨、MIDI 扒谱和字幕工作区自动保存素材与处理设置，切换页面或重启后可继续使用。
- 支持的工作台生成任务可在任务中心跟踪，并与最终成品关联；改进取消和重复结果处理。
- 模型维护区分缺失文件、运行环境和完整重装，仅在可确认的范围内执行局部修复。
- 新增“回退到上一个正式版”，正式版和 Beta 均可使用；回退前显示目标版本与数据兼容提醒。
- 统一自有四语言文案，修正设置页更新通道对齐。模型、素材和成品不会因应用回退被删除。
- 本轮 Windows 六类功能已完成短样本测试；未覆盖所有可选模型和设备。Mac 安装与回退仍需单独验收。

- Windows 2.0 Beta 3 improves workbench connections, task tracking, and model maintenance. Mac remains on Beta 2 until Beta 3 is built and verified on Mac.
- Fix blank controls in some connected Gradio workbenches and an ACE-Step startup compatibility issue.
- Windows stem separation, MIDI transcription, and subtitle workspaces retain sources and settings across navigation and restarts.
- Track supported workbench generation tasks in Task Center and associate them with final results. Improve cancellation and duplicate-result handling.
- Model maintenance distinguishes missing files, runtime repair, and full reinstallation; partial repairs run only when their scope can be verified.
- Add Revert to previous stable release for both Stable and Beta, with target-version confirmation and a data-compatibility warning.
- Refine Aurora-authored copy in four languages and align the update-channel control. App rollback does not delete models, source media, or results.
- Short samples passed for all six Windows workflow categories. Not every optional model or device was tested. Mac installation and rollback require separate acceptance.

## 2.0.0-beta.2 — 2026-09-12

- 2.0 Beta 2 提供 Windows x64 与 macOS Apple Silicon 安装包；Mac 版已完成 Developer ID 签名与 Apple 公证。
- 修复模型检查或安装结束后进度面板不关闭、空日志下拉、下载文件占用、超时误判及批量取消后继续安装。
- 工作台校验本次引擎身份与操作控件；切换模型不再静默结束其他引擎，失败重连保留原有引擎。
- 修复重试进度串线、分轨模式不一致、维护期间路径变更及丢失成品误建目录；增强诊断凭据脱敏与设置保存失败处理。
- 自动释放显存尚未支持，已禁用无效开关并提示手动结束引擎。模型支持范围因平台而异，完整六功能推理与自动升级安装流程仍待进一步验证。

- Beta 2 is available for Windows x64 and macOS Apple Silicon. The Mac app is Developer ID signed and notarized by Apple.
- Fix maintenance panels surviving completion, empty log expanders, download file locks, timeout classification, and batch installs continuing after cancellation.
- Verify the launched engine identity and workbench controls. Switching models no longer silently stops another engine; failed reconnection preserves existing engines.
- Fix stale retry progress, inconsistent stem modes, storage changes during maintenance, and missing results creating folders. Improve credential redaction and failed settings saves.
- Automatic VRAM release remains unsupported; use the manual engine controls. Model support varies by platform. Full six-workflow inference and automatic update installation still need further validation.

## 2.0.0-beta.1 — 2026-09-09

- Aurora 2.0 Beta 1 现已推出，提供 Windows 与 macOS 本地音频创作体验。
- Windows 与 Mac 统一版本号；同一个 Release 提供各自安装包与独立 SHA-256 校验文件。
- 新增正式版与测试版更新通道，默认正式版。测试版需主动选择，切回正式版不自动降级。
- 修复混合平台发布的安装包选择与校验；支持 Beta 数字排序及 Beta 升级到后续正式版。
- Mac 接入六类本地音频工作流与官方字幕编辑器；原有模型、设置及作品继续保留。

- Aurora 2.0 Beta 1 is available for local audio creation on Windows and macOS.
- Windows and Mac share one version and Release, with separate installers and SHA-256 checksum files.
- Add Stable and Beta update channels, defaulting to Stable. Betas are opt-in; switching back never silently downgrades.
- Select and verify the exact platform package, order beta revisions numerically, and upgrade betas to later stable releases.
- Bring six local audio workflows and the official subtitle editor to Mac while preserving models, settings, and results.

## 1.9.9 — 2026-09-09

- Windows 与 Mac 统一版本号；同一个 Release 提供各自安装包与独立 SHA-256 校验文件。
- 新增正式版与测试版更新通道，默认正式版。测试版需主动选择，切回正式版不自动降级。
- 修复混合平台发布的安装包选择与校验；支持 Beta 数字排序及 Beta 升级到后续正式版。
- Mac 接入六类本地音频工作流与官方字幕编辑器；原有模型、设置及作品继续保留。

- Windows and Mac share one version and Release, with separate installers and SHA-256 checksum files.
- Add Stable and Beta update channels, defaulting to Stable. Betas are opt-in; switching back never silently downgrades.
- Select and verify the exact platform package, order beta revisions numerically, and upgrade betas to later stable releases.
- Bring six local audio workflows and the official subtitle editor to Mac while preserving models, settings, and results.

## 1.8.1 — 2026-09-03

### 中文

- 修复 1.8.0 正式安装到 `C:\Program Files\Aurora Audio Studio` 后，创作引擎显示“已连接”、中央工作区却完全空白的问题。
- WebView2 用户数据目录不再跟随只读安装目录，而是显式保存到 `%LOCALAPPDATA%\Aurora Audio Studio\WebView2`；音乐、配音和歌声三个嵌入式工作台可正常呈现并操作。
- 新增安装目录回归门禁，防止将 WebView2 默认数据目录重新放回 Program Files。
- 实机验证 Qwen3-TTS 与 Seed-VC 嵌入式工作台可见；分轨、扒谱与字幕原生页保留素材、引擎和开始处理入口。
- 同步应用版本、四语内置更新日志、README、官网、About、产品文档与音乐人使用说明；界面没有改版，继续沿用现有截图。

### English

- Fixed the 1.8.0 installed build reporting Connected while every embedded creative workspace remained blank under `C:\Program Files\Aurora Audio Studio`.
- WebView2 user data now explicitly lives in `%LOCALAPPDATA%\Aurora Audio Studio\WebView2` instead of beside the read-only executable, restoring the music, voice, and singing workbenches.
- Added an installed-location regression gate so the default WebView2 data directory cannot silently move back under Program Files.
- Verified visible Qwen3-TTS and Seed-VC embedded controls, while separation, MIDI, and subtitle native pages retain their media, engine, and start-processing actions.
- Synchronized application metadata, four-language in-app notes, README, website, About, product documentation, and the musician guide while retaining existing screenshots.
## 1.8.0 — 2026-09-03

### 中文

- 修复正式安装版后端已经就绪、界面却仍停在“正在启动”的问题：WebView2 会先进入可加载状态，再初始化和导航；初始化与页面加载均有 30 秒超时和取消保护。
- ACE-Step 启动增加进程退出、端口、超时、取消和日志校验，失败会返回可操作原因；取消工作台或切换页面只结束对应创作引擎。
- 音乐、配音、歌声、分轨、扒谱与字幕六条工作流补齐真实可操作入口；嵌入式工作台启动时显示阶段、取消按钮与错误提示，不再只有空白框架。
- GPU 优先链路统一校正：Qwen3-TTS、Seed-VC、TransKun、分轨和字幕环境会验证 CUDA 版 PyTorch；字幕优先使用 GPU，只有 GPU 实际失败后才明确回退 CPU。
- 模型健康检查从“目录存在”提升为权重、运行时和关键依赖的联合验证；ACE-Step、Seed-VC、TransKun、Qwen3-TTS 与 Faster-Whisper 的部署和旧目录迁移更完整。
- Qwen3-TTS 安装会补齐并验证 SoX；Seed-VC 会下载全部固定依赖；TransKun 调整安装顺序，防止 CUDA PyTorch 被 CPU 依赖覆盖。
- WebView2 在导航前完成初始化；文件选择器迁移至现代 Windows Picker，工作区支持滚动与窄窗口布局，动态界面切换后会重新应用本地化。
- 新增稳定的自动化标识、状态播报和操作门禁：素材、模型健康和安全模式不满足条件时不会误启动任务。
- 同步应用版本、四语内置更新日志、README、官网、About、产品文档与音乐人使用说明；继续沿用现有产品截图。

### English

- Fixed installed builds remaining on Starting after the backend was ready. WebView2 now becomes loadable before initialization and navigation, both guarded by 30-second timeouts and cancellation.
- ACE-Step startup validates process exit, port readiness, timeout, cancellation, and logs. Canceling or switching pages stops only the corresponding creative engine.
- Completed actionable entry points for all six workflows: music, voice, singing, separation, MIDI, and subtitles. Embedded workbench startup now exposes stages, cancellation, and errors instead of an empty shell.
- Standardized GPU-first execution. Qwen3-TTS, Seed-VC, TransKun, separation, and subtitle environments verify CUDA PyTorch; subtitles fall back to CPU only after an explicit GPU failure.
- Readiness checks now validate weights, runtimes, and critical dependencies together. ACE-Step, Seed-VC, TransKun, Qwen3-TTS, and Faster-Whisper deployment and legacy-folder migration are more complete.
- Qwen3-TTS installs and validates SoX, Seed-VC downloads every pinned dependency, and TransKun installs CUDA PyTorch last so CPU dependencies cannot overwrite it.
- WebView2 initializes before navigation, file intake uses modern Windows pickers, workspaces scroll and adapt to narrow windows, and localization reapplies after dynamic layout changes.
- Added stable automation IDs, live status announcements, and execution gates so missing media, unhealthy models, or Safe Mode cannot accidentally start a task.
- Synchronized application metadata, four-language in-app notes, README, website, About, product documentation, and the musician guide while retaining the existing product screenshots.


## 1.7.0 — 2026-09-02

### 中文

- 修复已取消的排队任务仍可能启动、取消单个任务误停其他引擎、重试丢失原预设，以及批处理异常后按钮无法恢复的问题。
- 模型安装改用独立 Hugging Face 下载环境，不再依赖 Qwen3-TTS；ACE-Step 和 Seed-VC 可从干净机器完成代码、Python 环境、依赖与官方权重部署。
- 模型更新检查改为最多四路并发，支持进度、取消和 Git 超时；模型状态会同时检查权重与后端必需运行环境。
- 安装浮层新增可换行阶段、最近活动与详情日志；TransKun 下载与空间估算包含 CUDA PyTorch，大型模型保留明确确认。
- 修复设置部分写入、任意文件导入和健康扫描卡界面；处理记录保存实际模型版本与实际成品文件。
- 第二次启动会唤醒现有窗口，并保存窗口大小与最大化状态；任务卡片和设置路径区域可适应较窄窗口。
- 同步应用版本、四语内置更新日志、README、官网、About、产品文档与音乐人使用说明；界面主体未重做，继续使用现有截图。

### English

- Fixed canceled queued tasks still starting, single-task cancellation stopping unrelated engines, retry losing its preset, and batch controls remaining stuck after errors.
- Model installation now uses an independent Hugging Face environment instead of relying on Qwen3-TTS. ACE-Step and Seed-VC can deploy code, Python, dependencies, and official weights from a clean machine.
- Model checks use up to four concurrent workers with progress, cancellation, and Git timeouts. Readiness now verifies both weights and backend runtime requirements.
- The installation surface adds wrapped stages, recent activity, and detailed logs. TransKun estimates now include CUDA PyTorch, and large deployments keep an explicit confirmation.
- Fixed partial settings commits, unrestricted file intake, and UI-blocking health checks. Processing records now capture the actual model version and output files.
- A second launch restores the existing window; size and maximized state persist, while task cards and setting paths adapt better to narrow windows.
- Synchronized application metadata, four-language in-app notes, README, website, About, product documentation, and the musician guide. Existing screenshots remain because the core visual design is unchanged.

## 1.6.1 — 2026-09-02

### 中文

- 模型安装改为单任务串行执行；已有安装进行时再次点击其他模型，会明确提示等待，不再启动第二个部署进程写入同一环境。
- 安装进度增加当前模型名称，取消操作始终绑定正在运行的安装任务，不会被后一次点击覆盖；下载大型 PyTorch CUDA 组件时保留明确的等待提示，不再被 `uv` 的 Python 环境标题覆盖。
- 增加模型安装并发保护与进度归属回归检查，保留 1.6.0 的六类模型分组、正式 Release 优先和日期版更新检测。
- 同步应用版本、四语内置更新日志、README、官网、About、产品文档与音乐人使用说明；界面布局未变，继续使用现有截图。

### English

- Model installation is now serialized. Starting another model while one is active returns a clear wait message instead of launching a second deployment into the same environment.
- Installation progress identifies the active model, and Cancel remains bound to that operation rather than being replaced by a later click. Large PyTorch CUDA downloads retain an explicit wait message instead of being overwritten by uv's Python environment header.
- Added regression coverage for installation concurrency and progress ownership while retaining the six workflow groups, stable-Release-first policy, and date-version fallback from 1.6.0.
- Synchronized application metadata, four-language in-app notes, README, website, About, product documentation, and the musician guide. Existing screenshots remain because the interface layout is unchanged.

## 1.6.0 — 2026-09-02

### 中文

- 模型管理按音乐创作、AI 配音与声音克隆、歌声克隆、去人声 / AI 分轨、AI 扒谱、视频 AI 字幕六个产品功能分组，模型较多时也能快速定位。
- ACE-Step、Seed-VC 等 GitHub 模型优先检测正式 Release；没有正式 Release 时，改用默认分支最新提交日期作为日期版，并以精确提交比较更新。
- Hugging Face 模型使用官方 `lastModified` 日期展示版本，并用精确快照 SHA 判断是否需要更新。
- 新增 HeartMuLa、IndexTTS 2.5、SoulX-Singer SVC、Qwen3-ASR 0.6B / 1.7B 与 Qwen3-ForcedAligner 的模型管理入口；不会自动下载，需用户主动安装。
- 同步应用版本、四语内置更新日志、README、官网、About、产品文档与音乐人使用说明。

### English

- Grouped Model Management by the six product workflows: music, voice and cloning, singing conversion, stem separation, MIDI transcription, and video subtitles.
- GitHub-backed models such as ACE-Step and Seed-VC now prefer stable Releases. When no stable Release exists, Aurora presents the latest default-branch commit date and compares the exact commit.
- Hugging Face models display the official `lastModified` date and use the exact snapshot SHA for update decisions.
- Added optional management entries for HeartMuLa, IndexTTS 2.5, SoulX-Singer SVC, Qwen3-ASR 0.6B / 1.7B, and Qwen3-ForcedAligner. They are never downloaded automatically and require a user-initiated installation.
- Synchronized application metadata, four-language in-app notes, README, website, About, product documentation, and the musician guide.

## 1.5.1 — 2026-09-01

### 中文

- 任务工作台选择未安装模型时，改为显示独立的“下载安装模型”按钮；安装完成后才显示“进入工作台”，切换模型会立即刷新状态。
- 修复组件包已经完整下载却因断点续传收到 HTTP 416 而被误判为失败的问题；恢复流程会核对 GitHub Release 官方文件大小，再继续执行 SHA-256 完整性校验。
- 增加工作台安装入口、断点文件大小、HTTP 416 恢复路径和发布版本同步回归检查。
- 同步应用版本、四语内置更新日志、README、官网、About、产品文档与音乐人使用说明。

### English

- Uninstalled workbench models now expose a dedicated Download and install model action. Enter workbench appears only after installation, and model changes refresh state immediately.
- Fixed completed component packages being reported as failed when a resume request receives HTTP 416. Aurora checks the official GitHub Release asset size before continuing through SHA-256 integrity validation.
- Added regression coverage for the workbench install action, partial-file sizing, HTTP 416 recovery, and release-version synchronization.
- Synchronized application metadata, four-language in-app notes, README, website, About, product documentation, and the musician guide.
## 1.5.0 — 2026-09-01

### 中文

- 模型中心重构为更直观的分层卡片，集中展示用途、功能、语言、版本、许可、状态和本地路径；过长路径可通过提示查看完整内容。
- 检查模型更新后，存在新版的组件会直接显示“更新”，并提供带数量的“更新全部”；批量更新逐项执行，失败项保留为可更新状态供重试。
- 更新前检测正在运行的组件。Aurora 不会强制关闭 Subtitle Edit 等工具，而会提示先保存工作、关闭组件后重试，避免未保存内容丢失。
- 文件占用竞态改为明确的可重试提示，并加入真实进程路径、更新按钮、批量更新和无障碍模型卡片的回归检查。
- 同步应用版本、四语内置更新日志、README、官网、About、问题模板、产品文档与音乐人使用说明。

### English

- Rebuilt Model Management with clearer layered cards for purpose, workflow, languages, version, license, status, and local path; full paths remain available through tooltips.
- Detected updates now expose direct Update actions and a counted Update all flow. Batch updates run sequentially and failed items remain retryable.
- Aurora detects running components before replacement. It never force-closes tools such as Subtitle Edit, protecting unsaved work and asking users to close the component before retrying.
- File-lock races now return actionable retry guidance, backed by regression checks for real process detection, update actions, batch updates, and accessible model cards.
- Synchronized application metadata, four-language in-app notes, README, website, About, issue template, product documentation, and the musician guide.
## 1.4.1 — 2026-09-01

### 中文

- 为 BS-RoFormer、YourMT3+、ByteDance Piano、Faster-Whisper XXL 与 Subtitle Edit 增加可验证的自动检查、安装、修复和更新通道；所有替换仍在暂存目录完成校验后再切换。
- 任务工作台选择未安装模型时会直接提供安装按钮，并沿用模型位置、磁盘空间和明确确认流程。
- 去人声 / AI 分轨新增二轨与多轨选择；二轨使用专用 BS-RoFormer Vocals Revive V3e 输出纯人声和纯伴奏，多轨继续提供质量与速度方案。
- 字幕预设明确对应 Faster-Whisper Small、Large v3 Turbo 与 Large v3。
- 新增自动更新适配器 ADR、组件来源与完整性回归检查，并同步应用内更新日志、README、官网、About 与音乐人指南。

### English

- Added verified automatic check, install, repair, and update paths for BS-RoFormer, YourMT3+, ByteDance Piano, Faster-Whisper XXL, and Subtitle Edit. Replacements still stage and verify before activation.
- Task workbenches now expose the install action immediately when an uninstalled model is selected, using the existing location, disk-space, and explicit-confirmation flow.
- Added two-stem and multi-stem separation. The dedicated BS-RoFormer Vocals Revive V3e model produces clean vocals and instrumental output, while multi-stem retains quality and speed choices.
- Mapped subtitle presets explicitly to Faster-Whisper Small, Large v3 Turbo, and Large v3.
- Added an updater ADR and regression coverage for component sources and integrity, and synchronized in-app notes, README, website, About, and the musician guide.
## 1.4.0 — 2026-08-30

### 中文

- 模型管理新增 MiniMax-Music3 按需安装入口；确认后自动创建独立 Python/CUDA 环境、下载所需官方 Diffusers 权重并在音乐创作中启用，不会随安装包预装或未经确认下载。
- TransKun V2 加入模型管理并成为默认钢琴扒谱引擎；YourMT3+、ByteDance Piano 与 Spotify Basic Pitch 继续保留为可选模型。
- Hugging Face、Git 与 PyPI 模型现在会比较真实上游版本；固定运行包不再误报“最新”，而会明确提示随 Aurora 或上游安装器升级。
- 关于页新增“反馈问题 / 建议”，GitHub 新增结构化问题与功能建议模板。
- README、官方网站、关于页、音乐人使用说明、产品与架构文档同步至 1.4.0；界面布局未改变，因此沿用现有高清截图。

### English

- Added on-demand MiniMax-Music3 installation to Model Management. After confirmation, Aurora creates an isolated Python/CUDA environment, downloads only the required official Diffusers weights, and enables the Music workbench; it is never bundled or downloaded silently.
- Added TransKun V2 to Model Management and made it the default piano transcription engine, while retaining YourMT3+, ByteDance Piano, and Spotify Basic Pitch as options.
- Hugging Face, Git, and PyPI models now compare real upstream versions. Fixed runtime bundles no longer claim to be current and instead state whether Aurora or the upstream installer owns upgrades.
- Added a feedback action to About and structured GitHub forms for bugs and feature requests.
- Synchronized the README, official website, About page, musician guide, product, and architecture documentation for 1.4.0. Existing high-resolution screenshots remain because the layout is unchanged.

## 1.3.0 — 2026-08-12

### 中文

- CI 现在会在构建安装包前执行更新、模型事务、单实例与处理记录兼容回归检查。
- Aurora 改为单实例运行，避免多个进程同时写入任务、设置和模型状态。
- 模型安装与更新改为暂存、完整性检查和目录切换；上一可用版本保留在本机，可直接回退，失败不会覆盖正式模型目录。
- 动态任务状态、恢复提示和主要运行文案补齐简体中文、繁體中文、English 与日本語。
- `.arr` 处理记录开始显式检查格式版本；旧记录自动迁移，损坏或过新的记录保留 `.recovery` 恢复副本并写入诊断日志。
- 诊断导出新增内容预览并自动隐藏用户目录、用户名、模型、成品和处理记录路径。
- 六个首页入口新增访问键，主要导航、工作台和进度状态补充屏幕阅读器名称与实时状态提示；高对比度主题继续使用 Windows 系统颜色。
- README、官方网站、关于页、音乐人使用说明和版本信息同步至 1.3.0；界面布局未改变，因此沿用现有高清产品截图。

### English

- CI now runs update, model transaction, single-instance, and processing-record compatibility regression checks before packaging.
- Aurora now runs as a single instance to prevent concurrent writes to tasks, settings, and model state.
- Model installs and updates now use staging, integrity verification, and directory switching. The previous working version remains locally recoverable, and failures do not overwrite the active model.
- Dynamic task states, recovery messages, and primary runtime copy now cover Simplified Chinese, Traditional Chinese, English, and Japanese.
- `.arr` processing records now enforce schema compatibility: legacy records migrate, while damaged or newer records receive `.recovery` copies and diagnostic log entries.
- Diagnostics export now previews the included log count and redacts user, profile, model, output, and processing-record paths.
- The six Home actions now have access keys, while navigation, workbench, and progress states expose screen-reader names and live status; high contrast continues to use Windows system colors.
- Updated the README, official website, About page, musician guide, and version metadata for 1.3.0. Existing high-resolution screenshots remain because the visual layout is unchanged.

## 1.2.5 — 2026-08-12

### 中文

- 修复首页首次使用引导中“设置保存位置”和“按需安装模型”按钮无响应的问题；统一支持主导航与底部导航跳转。
- 首页改为六个独立功能直接进入，不再要求用户先创建并不存在的统一工程。
- 将 `.arr` 的用户可见定位从“项目文件”纠正为分轨、扒谱和字幕任务的轻量处理记录，并同步调整最近记录、设置与恢复提示。
- README、官方网站、关于页、音乐人使用说明、版本信息与产品截图全部同步至 1.2.5。

### English

- Fixed unresponsive first-use actions for storage and model setup by resolving both main and footer navigation destinations.
- Rebuilt Home around six independent feature entry points, with no fictional unified-project setup step.
- Clarified `.arr` as a lightweight processing record for separation, transcription, and subtitle tasks, and updated related history, settings, and recovery labels.
- Synchronized the README, official website, About page, musician guide, version metadata, and product screenshots for 1.2.5.

## 1.2.0 — 2026-08-11

### 中文

- 首页新增三步首次使用引导，可直接设置保存位置、按需安装模型并开始第一个字幕任务。
- README、官方网站与音乐人使用说明同步补充低门槛首次体验流程。
- README 与官方网站的音乐、声音和字幕三张产品截图全部重新实拍为 1.2.0 当前界面。
- 修正更新回归测试命令，明确 `model-manifest.json` 仅用于带固定地址与 SHA-256 的下载包。

### English

- Added a three-step first-use guide on Home for storage setup, on-demand model installation, and a first subtitle task.
- Synchronized the README, official website, and musician guide with a lower-friction first-run path.
- Recaptured all Music, Voice, and Subtitle product screenshots for the current 1.2.0 interface across the README and website.
- Fixed the update regression command and clarified that `model-manifest.json` is reserved for fixed packages with stable URLs and SHA-256 values.

## 1.1.0 — 2026-08-09

### 中文

Aurora 1.1 将原本分散的本地音频工具进一步整合为可持续使用的专业工作流，重点完善素材进入、任务执行、模型部署和结果回收。

#### 创作与批处理

- 支持一次选择多个音频或视频，也可把素材直接拖入处理区。
- 新增内置媒体预览，在提交任务前确认素材内容、格式与文件大小。
- 新增快速草稿、推荐质量和高质量三档预设，并为分轨、扒谱和字幕匹配对应引擎。
- 批量任务按顺序使用本地 GPU，每个任务独立保存状态与结果。

#### 任务中心与成品库

- 接入引擎输出的实时百分比和状态信息，替代固定的占位进度。
- 显示当前阶段、已用时间、最近一条引擎信息和持久任务日志。
- 支持暂停和继续等待中的队列，当前运行任务不会被强行中断。
- 新增成品库，按项目与时间集中展示音轨、MIDI、字幕及其他输出。

#### 模型部署

- 安装前同时显示预计下载量、建议空间与目标磁盘当前可用空间。
- 支持下载进度、传输速度、取消和断点续传。
- 模型包继续执行 SHA-256 校验；新安装先在临时位置完成完整性检查，再进入正式目录。
- Hugging Face 与 Python 环境部署过程可以安全取消，未完成下载保留用于下次继续。

#### 官网与产品表达

- 全面重构官方网站的排版、信息层级和响应式布局。
- 三张真实工作台截图使用 1672 × 941 原始比例展示，不再裁切或透视拉伸。
- 新增原尺寸灯箱预览、键盘可操作标签页、语言适配和低动态模式。
- README、软件介绍和中英双语发布说明与 1.1 功能同步更新。

### English

Aurora 1.1 turns the local audio toolkit into a more continuous professional workflow, strengthening media intake, task execution, model deployment, and result management.

#### Creation and batches

- Select multiple audio or video files at once, or drop them directly into the processing workspace.
- Preview media before submission with format and file-size details.
- Choose Fast, Recommended, or Quality presets mapped to the appropriate separation, transcription, and subtitle engines.
- Batch tasks use the local GPU in sequence and preserve each status and result independently.

#### Task Center and Results

- Replaced fixed placeholder percentages with live progress and state reported by local engines.
- Added current stage, elapsed time, latest engine message, and persistent task logs.
- Pause and resume pending work without forcing the active process to stop.
- Added a Results library for stems, MIDI, subtitles, and other output, grouped by project and time.

#### Model deployment

- Review estimated download, recommended capacity, and currently available disk space before installation.
- Added progress, transfer speed, cancellation, and resumable downloads.
- Model packages retain SHA-256 verification; new packages complete integrity checks in staging before entering the final directory.
- Hugging Face and Python environment deployment can stop safely and continue from retained partial downloads.

#### Website and product presentation

- Rebuilt the official site with a new visual hierarchy and responsive system.
- All three real product screenshots display at their full 1672 × 941 ratio without cropping or perspective distortion.
- Added full-resolution viewing, keyboard-accessible tabs, language adaptation, and reduced-motion support.
- Updated the README, product description, and bilingual release material for version 1.1.

## 1.0.1 — 2026-08-08

### 中文

#### 按需安装模型

- 选择未安装的创作模型时，“进入工作台”会自动改为“自动安装模型”，不再以禁用按钮阻断操作。
- 安装确认窗口会显示精确目标目录、预计下载量与建议预留空间，并允许改选 Aurora 模型目录。
- 更改模型目录前会明确说明：它会更新 Aurora 的全局模型目录，现有模型不会自动移动。
- 模型部署完成后执行完整性检测；检测通过即继续进入对应工作台，失败则保留明确错误，不会假装安装成功。

#### 更清晰的自动更新

- 移除与 Inno Setup 同时出现的 Aurora 自制安装进度窗口。
- Aurora 继续负责 GitHub 检查、断点续传、自动重试、SHA-256 校验与安全交接；开始覆盖安装后只显示 Windows 标准安装进度界面。
- 安装成功后仍会自动打开新版，个人设置、任务、模型、项目、素材、成品与安装目录保持不变。

### English

#### On-demand model installation

- Selecting an uninstalled creative model now changes Open workbench to Install model instead of disabling the action.
- The confirmation dialog shows the exact target path, estimated download, and recommended free space, and lets the user change Aurora's model folder.
- Aurora clearly explains that changing this location updates the global model folder and does not move existing models.
- After deployment, Aurora verifies the expected model files and enters the workbench only when that check passes.

#### Clearer automatic updates

- Removed the custom Aurora installation-progress window that appeared alongside Inno Setup.
- Aurora still owns GitHub checks, resumable downloads, retry, SHA-256 verification, and safe handoff; only the standard Windows installer progress UI remains visible during replacement.
- Successful installation still reopens the new version while preserving settings, tasks, models, projects, media, outputs, and the chosen install directory.

## 1.0.0 — 2026-08-08

### 中文

#### 首个正式版本

- Aurora Audio Studio 进入 1.0 正式版，集中提供本地音乐生成、AI 配音与声音克隆、歌声转换、去人声与 AI 分轨、AI 扒谱以及视频字幕工作流。
- 保留可迁移 `.arr` 项目、持久任务中心、最近项目、模板、模型中心、维护诊断与四语言界面。

#### 可靠自动更新

- 更新下载支持断点续传和最多八次自动重试，网络中断后从已完成位置继续，不再每次从零开始。
- 更新请求固定使用 HTTP/1.1，改善部分代理、CDN 与 Windows TLS 环境下的长连接稳定性。
- 新增 Aurora 专属更新进度窗口；Inno 安装向导在后台静默完成覆盖，只有安装成功后才重新启动新版。
- 安装器采用同一 AppId 原位升级并保持单实例，保留设置、任务、模型、项目、素材、成品和用户选择的安装目录。
- 更新日志记录下载偏移、续传次数、校验结果、安装参数与失败堆栈，便于准确定位问题。

#### 图标与桌面体验

- 重新优化 A-wave 图标：保持清晰的 A 形轮廓，使用更克制、间距明确的压缩柱状波形。
- 桌面、开始菜单、任务栏、标题栏、安装器和卸载列表统一使用同一套多分辨率图标。
- 图标文件采用版本化路径，避免 Windows Shell 在覆盖升级后继续显示旧图标缓存。

#### 代码质量

- 按最小完整实现原则审计正式版代码，删除无效事件处理、重复条件、重复目录操作和未启用的 MSIX 模板脚手架。
- 保留更新恢复、完整性校验、任务串行化、旧项目兼容和安装交接等有明确现实用途的保护机制；功能、界面、交互逻辑与输出保持不变。

### English

#### First stable release

- Aurora Audio Studio reaches 1.0 with local music generation, AI voice and cloning, singing conversion, vocal removal and stem separation, transcription, and video subtitle workflows.
- Retains portable `.arr` projects, a persistent Task Center, recent projects, templates, Model Center, maintenance diagnostics, and a four-language interface.

#### Reliable automatic updates

- Update downloads now resume from partial files and retry automatically up to eight times instead of restarting from zero after a network interruption.
- Update requests use HTTP/1.1 to improve long-transfer reliability across some proxies, CDNs, and Windows TLS environments.
- Added a dedicated Aurora Updater progress window while Inno Setup performs the replacement silently in the background; the new version launches only after success.
- In-place, single-instance upgrades preserve settings, tasks, models, projects, media, outputs, and the selected installation directory.
- Update logs now record byte offsets, retry attempts, digest verification, installer arguments, and failure stacks.

#### Icon and desktop experience

- Refined the A-wave icon with a clearer A silhouette and a restrained, well-spaced compact column waveform.
- Unified desktop, Start menu, taskbar, title bar, installer, and uninstall-list icons across the same multi-resolution asset set.
- Versioned icon paths prevent Windows Shell from retaining stale icons after an in-place update.

#### Code quality

- Audited the stable codebase for the smallest complete implementation, removing inert event handlers, duplicate conditions, redundant directory operations, and disabled MSIX template scaffolding.
- Retained protections with active responsibilities, including resumable updates, integrity verification, serialized tasks, legacy project compatibility, and installer handoff; features, UI, interaction logic, and outputs remain unchanged.

## 0.9.9 — 2026-08-08

### 中文

#### 自动更新

- 修复启动自动检查与手动检查重叠时同时打开两个确认窗口、导致 WinUI 未处理异常并闪退的问题。
- 应用更新调整为每天首次启动时自动检查一次，同时保留“关于”页面的手动检查入口。
- 所有更新确认、模型安装、模型回退与模型卸载窗口统一进入同一弹窗队列，避免界面竞争。
- 新增跨页面全局更新进度，连续显示连接 GitHub、下载安装包、SHA-256 校验与安装程序交接状态。
- 下载和校验完成后由可见的安装进度窗口接管；只有安装成功后才以当前 Windows 用户身份自动启动新版。
- 自动更新继续保留个人设置、任务记录、模型、项目、源素材、成品与用户选择的安装目录。
- 新增客户端更新日志，记录目标版本、下载大小、校验摘要、安装参数和安装程序进程，便于诊断失败位置。
- 安装器改用同一 AppId 的原位覆盖升级，不再预先调用旧版卸载程序；并新增安装器单实例保护，避免重复启动造成升级冲突。

#### 界面与版本记录

- “检查更新”旁新增“更新日志”按钮，以可滚动窗口显示当前版本与最近四个版本的更新内容。
- 软件内版本记录完整支持简体中文、繁体中文、英语与日语，并随当前程序版本自动选择显示范围。
- 加粗应用图标的 A 形主笔画与柱状波形，扩大透明圆角，并同步更新桌面、任务栏、标题栏与安装器图标资源。

### English

#### Automatic updates

- Fixed an unhandled WinUI exception and crash caused by automatic and manual update checks opening two confirmation dialogs at the same time.
- App updates now run automatically on the first launch each day while retaining the manual check in About.
- Update, model-install, rollback, and uninstall confirmations now share one serialized dialog queue.
- Added global update progress across GitHub connection, installer download, SHA-256 verification, and installer handoff.
- After download and verification, a visible installer progress window takes over. Aurora relaunches as the signed-in Windows user only after installation succeeds.
- Automatic updates preserve settings, task history, models, projects, source media, outputs, and the user's chosen installation directory.
- Added client-side update logs for target version, download size, digest verification, installer arguments, and process handoff.
- Switched upgrades to an in-place install under the same AppId instead of invoking the previous uninstaller, and added a single-instance installer mutex to prevent duplicate upgrade conflicts.

#### Interface and release history

- Added a Release notes button beside Check for updates, showing the current release and four preceding releases in a scrollable dialog.
- In-app release notes support Simplified Chinese, Traditional Chinese, English, and Japanese and select their range from the running app version.
- Increased the weight and clarity of the A mark and column waveform, enlarged the transparent corner radius, and synchronized desktop, taskbar, title-bar, and installer icon assets.

## 0.9.8 — 2026-08-08

### 中文

#### 新增

- 模型中心新增 Faster-Whisper Small、Large v3 Turbo 与 Large v3 三档多语言字幕模型，均由用户确认后从 Hugging Face 按需下载。
- 模型列表新增用途、语言、预计下载量、显存建议、来源、许可、版本和本地路径，并支持按全部、已安装、默认及可选模型筛选。
- 全面启用新的深色圆角 A-wave 应用图标，并为 Windows 提供 16 至 256 像素的标准多分辨率 ICO。
- 安装向导的简体中文界面现显示 GPLv3 非正式中文译文，并明确保留英文原文的法律效力。

#### 改进与修复

- 修复“关于”页面检查更新结果始终显示英文的问题；成功、失败、安装包不完整、校验失败和安装启动提示现均适配简体中文、繁体中文、英语与日语。
- 更新检查失败时改为错误状态，不再误显示为成功提示。
- 新建项目文件扩展名由 `.aurora` 缩短为 `.arr`；旧 `.aurora` 项目仍可继续读取和使用。
- 保持现有默认模型套件不变，新增字幕模型不会自动下载，也不会替用户修改本地模型环境。

### English

#### Added

- Added optional Faster-Whisper Small, Large v3 Turbo, and Large v3 multilingual subtitle models, downloaded from Hugging Face only after explicit confirmation.
- Expanded Model Center with purpose, language coverage, estimated download size, VRAM guidance, source, license, version, local path, and focused filters.
- Adopted the new dark rounded A-wave application icon, including a standard multi-resolution Windows ICO from 16 to 256 pixels.
- Added an unofficial Simplified Chinese GPLv3 reading copy to the Chinese installer while retaining the original English license as the legally authoritative text.

#### Improved and fixed

- Localized About-page update results across Simplified Chinese, Traditional Chinese, English, and Japanese, including success, network failure, incomplete assets, checksum failure, and installer-start states.
- Update-check failures now use an error state instead of appearing as successful checks.
- New projects now use the shorter `.arr` extension; existing `.aurora` projects remain readable.
- Kept the default model suite unchanged. New subtitle models never download automatically or alter the user's local model environment.

## 0.9.7 — 2026-08-04

### 中文

#### 新增

- 模型中心新增五项可选引擎：Qwen3-TTS 0.6B Base、Qwen3-TTS 0.6B CustomVoice、F5-TTS、Demucs 4 与 Spotify Basic Pitch。
- 新增按需部署流程。Qwen3-TTS 权重通过 Hugging Face 获取；F5-TTS、Demucs 与 Basic Pitch 使用 uv 创建独立 Python 3.11 环境，避免污染系统 Python。
- 新增可选模型状态标识，明确区分默认配置与用户主动安装的扩展能力。

#### 改进

- 首页创作入口改为图标在前、文字在后的横向布局，提升扫读效率与卡片一致性。
- 左侧导航底部重新排序为“模型中心、维护与恢复、设置、关于”，“关于”固定为最后一项。
- 默认模型套件保持不变；缺少可选模型不会触发维护警告，也不会影响既有工作流的健康状态。
- 模型安装、运行与更新状态继续集中在 Aurora 内管理，安装前保留明确确认。

#### 安装与兼容性

- Aurora 不捆绑或预装新增模型。所有可选引擎均由用户在模型中心主动选择后下载和部署。
- 继续提供 Windows x64 标准安装版，默认安装到 Program Files，并保留现有安全升级、SHA-256 校验与个人配置保护机制。

### English

#### Added

- Added five optional engines to Model Center: Qwen3-TTS 0.6B Base, Qwen3-TTS 0.6B CustomVoice, F5-TTS, Demucs 4, and Spotify Basic Pitch.
- Added on-demand deployment. Qwen3-TTS weights are retrieved from Hugging Face, while F5-TTS, Demucs, and Basic Pitch use isolated Python 3.11 environments created with uv.
- Added explicit optional-model states so the default suite and user-selected extensions remain clearly separated.

#### Improved

- Reworked home workflow cards into an icon-first horizontal layout for faster scanning and more consistent alignment.
- Reordered the lower navigation to Model Center, Maintenance and Recovery, Settings, then About, with About fixed as the final item.
- Kept the existing default model suite unchanged. Missing optional engines no longer create maintenance warnings or affect the health of existing workflows.
- Kept model installation, runtime state, and updates inside Aurora, with explicit confirmation before installation.

#### Installation and compatibility

- Aurora does not bundle or preinstall the new engines. Optional models are downloaded and deployed only after the user selects them in Model Center.
- Distribution remains a standard Windows x64 installer with a Program Files default, verified updates, and settings-safe upgrades.

## 0.9.6 — 2026-08-04

### 中文

#### 安装与升级

- 默认安装位置调整为 `C:\Program Files\Aurora Audio Studio`，采用 Windows 标准的管理员授权流程。
- 从旧版本升级时，安装程序会先安全卸载旧版应用文件，再安装新版，避免残留文件与版本混用。
- 升级过程默认保留个人设置、任务记录、模型目录、项目、源素材和生成成品；若旧版卸载失败，安装会立即中止并保留原安装。
- 主动卸载时新增个人配置清理选项。用户可以保留配置以便后续重装，也可以删除设置、日志、任务记录、模型元数据和更新缓存。
- AI 模型、项目文件、源素材与生成成品不属于应用卸载范围，无论是否清理个人配置都不会被删除。

#### 改进

- 应用内更新继续对安装包执行 SHA-256 校验，并在启动安装前明确提示 Windows 管理员授权。
- 统一应用、安装程序、模型更新请求、关于页面及网站中的版本标识。

### English

#### Installation and upgrades

- The default installation directory is now `C:\Program Files\Aurora Audio Studio`, using the standard Windows administrator-consent flow.
- When upgrading from an older release, Setup safely removes the previous application files before installing the new version, preventing mixed or stale binaries.
- Upgrades preserve personal settings, task history, model locations, projects, source media, and generated outputs. If the previous version cannot be removed cleanly, Setup stops and leaves the existing installation intact.
- The uninstaller now offers a clear personal-data choice: keep settings for a future reinstall, or remove Aurora settings, logs, task history, model metadata, and update cache.
- AI models, project files, source media, and generated outputs are outside the application uninstall scope and are never deleted by this option.

#### Improved

- In-app updates continue to verify the installer with SHA-256 and now explain the Windows administrator prompt before installation begins.
- Version information is synchronized across the application, installer, model-update requests, About page, documentation, and website.

## 0.9.5 — 2026-08-04

### 中文

#### 新增

- 新增可迁移的 `.aurora` 项目文件，记录素材 SHA-256、模型选择、任务历史、参数与成品关系。
- 新增首页，集中展示创作模板、最近项目与正在执行的任务。
- 保留音乐生成、AI 配音与声音克隆、歌声转换、AI 分轨、MIDI 扒谱和视频字幕等既有工作流。

#### 稳定性与恢复

- 新增持久任务中心。任务按顺序使用本地 GPU，并支持安全取消、失败重试、结果打开与重启恢复。
- 设置、任务状态和项目文件改为原子写入，降低异常中断造成的数据损坏风险。
- 新增维护与恢复中心，集中检查 GPU、磁盘、模型与任务恢复状态，并提供安全模式、显存释放和诊断导出。

#### 改进

- 模型中心升级为完整生命周期管理，支持安装与修复、版本和健康状态、更新快照、回退及回收站卸载。
- 扩展简体中文、繁体中文、English 与日本語的本地化覆盖范围，并保留系统语言自动识别。

### English

#### Added

- Added portable `.aurora` project files that preserve source SHA-256 values, model choices, task history, parameters, and output lineage.
- Added a home surface for creative templates, recent projects, and active tasks.
- Preserved all existing music generation, AI speech and voice cloning, singing conversion, stem separation, MIDI transcription, and subtitle workflows.

#### Reliability and recovery

- Added a persistent Task Center with serialized local-GPU execution, safe cancellation, retry, output access, and restart recovery.
- Switched settings, task state, and project files to atomic writes to reduce corruption after unexpected interruptions.
- Added Maintenance and Recovery checks for GPU, storage, models, and task state, plus safe mode, VRAM release, and diagnostic export.

#### Improved

- Expanded Model Center into complete lifecycle management with install and repair, version and health status, update snapshots, rollback, and recycle-bin uninstall.
- Expanded Simplified Chinese, Traditional Chinese, English, and Japanese localization while retaining automatic system-language detection.

## 0.7.0 — 2026-08-03

### 中文

#### 新增

- 使用 .NET 10、WinUI 3、Windows App SDK 与 WebView2 重构为原生 Windows 桌面工作台。
- 采用全新的白色与薄荷绿视觉系统、紧凑 A 字波形图标和更大的默认窗口。
- 将音乐生成、配音、声音克隆与歌声转换的本地 Web 工作台直接嵌入 Aurora，不再依赖独立启动器窗口。

#### 创作与本地化

- 集中提供音乐创作、AI 配音与声音克隆、歌声克隆、AI 分轨、MIDI 扒谱、视频字幕和模型管理入口。
- 设置与关于固定在左栏底部；关于页包含作者名片、更新日志、版权信息、检查更新和诊断导出。
- 支持简体中文、繁体中文、English、日本語跟随系统语言，也可手动切换。

#### 安装与维护

- 新增 GitHub Release 自动更新：下载正式安装包和校验文件，通过 SHA-256 验证后执行安装。
- 模型管理器支持逐项与批量检查更新；Git 模型仅允许 fast-forward 更新，大型权重下载保留明确确认。
- 发布方式统一为标准 Windows x64 安装版，包含 GPL v3.0 协议、安装位置、进度、日志、桌面快捷方式与标准卸载流程。
- 官网和 README 使用统一的 Aurora 品牌系统重新设计；停止提供旧版 WinForms、旧视觉素材和便携版。

### English

#### Added

- Rebuilt Aurora as a native Windows desktop workbench with .NET 10, WinUI 3, Windows App SDK, and WebView2.
- Introduced a white-and-mint visual system, a compact A-wave icon, and a larger default window.
- Embedded local music, speech, voice-cloning, and singing-conversion web workbenches directly inside Aurora.

#### Workflows and localization

- Consolidated music, AI speech and voice cloning, singing conversion, stem separation, MIDI transcription, subtitles, and model management in one shell.
- Anchored Settings and About at the bottom of the navigation pane, with author details, release notes, copyright, update checks, and diagnostic export.
- Added system-aware Simplified Chinese, Traditional Chinese, English, and Japanese with manual language switching.

#### Installation and maintenance

- Added GitHub Release updates with installer and checksum downloads followed by mandatory SHA-256 verification.
- Added individual and batch model-update checks, fast-forward-only Git updates, and explicit confirmation for large weight downloads.
- Standardized distribution on a formal Windows x64 installer with GPL v3.0 acceptance, directory selection, progress, logs, desktop-shortcut choice, and a standard uninstall flow.
- Redesigned the website and README around one Aurora brand system and retired the legacy WinForms, visual assets, and portable distribution path.
