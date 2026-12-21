## 2.2.3 — 2026-12-22

- 修复 macOS 内置 Git 缺少 git-submodule 及辅助脚本，导致 BS-RoFormer / YourMT3+ 等 git+https:// 源码更新报错失败的问题，并在 macOS 打包流程增加隔离环境 git submodule status 自检与 uv pip install 有限重试。
- 全面补齐 macOS 更新检查（source_updates.py 与 subtitle_edit.py）在 GitHub API 403/429 限流下的自动降级（git ls-remote + 版本比较 + Token 支持 + 5 分钟元数据缓存），不再因匿名限流中断批量更新。
- 增强 macOS ACE Music V1 Flash 自动探测（支持 ~/.local/share/acemusic/models）与 APFS COW 零拷贝导入复用本机已有权重（避免重复下载 10 GB），并补齐虚拟环境失败回收、旧环境清理与同族共享环境更新去重。
- 提供未签名 Windows x64 安装包、已通过 Apple 开发者签名并公证的 Apple Silicon macOS 安装包及各自对应纯净源码包；缺 VC++/WebView2 的 Windows 裸机首装仍待验收。

- Fixed macOS bundled Git missing git-submodule and helper scripts, which caused git+https:// source updates (BS-RoFormer, YourMT3+) to fail; added an isolated git submodule status self-check to the macOS packaging pipeline and bounded retries for uv pip install.
- Hardened macOS update checks (source_updates.py and subtitle_edit.py) against GitHub API 403/429 rate limits across compare, HEAD, and release endpoints with git ls-remote fallbacks, optional GITHUB_TOKEN/GH_TOKEN support, and 5-minute metadata caching.
- Added macOS ACE Music V1 Flash detection for ~/.local/share/acemusic/models with APFS copy-on-write (cp -cR) zero-copy import of existing local weights, plus failed venv cleanup, stale venv pruning, and shared-family batch update deduplication.
- Ships an unsigned Windows x64 installer, a Developer ID signed and notarized Apple Silicon macOS installer, and matching clean source archives; bare-metal Windows first-install without VC++/WebView2 remains untested.
