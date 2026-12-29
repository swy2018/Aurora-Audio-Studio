<div align="center">
  <img src="docs/assets/aurora-icon.png" width="104" alt="Aurora Audio Studio">
  <h1>Aurora Audio Studio 2.4</h1>
  <p><strong>让声音创作，回到创作本身。</strong></p>
  <p>Windows 与 macOS 的本地 AI 音频创作工作台 · Mineral Studio 设计体系</p>
  <p>
    <a href="https://swy2018.github.io/Aurora-Audio-Studio/"><img width="184" height="36" alt="官方网站" src="docs/assets/readme-button-website.svg"></a>
    <a href="https://swy2018.github.io/Aurora-Audio-Studio/#download"><img width="184" height="36" alt="Windows / macOS 下载" src="docs/assets/readme-button-platforms.svg"></a>
    <a href="https://github.com/swy2018/Aurora-Audio-Studio/releases"><img width="184" height="36" alt="正式版与测试版" src="docs/assets/readme-button-releases.svg"></a>
  </p>
  <p>
    <a href="CHANGELOG.md"><img width="184" height="36" alt="更新日志" src="docs/assets/readme-button-history.svg"></a>
    <a href="#english"><img width="184" height="36" alt="English README" src="docs/assets/readme-button-language.svg"></a>
  </p>
</div>

![Aurora Windows 2.4.0 实机首页](docs/assets/win-2.4.0-home.png)

Aurora 2.4 面向 Windows 与 macOS 的本地音频创作，采用 **Mineral Studio** 统一视觉与专业工作流，原生接入 **IndexTTS-2.5** 与 **Qwen3-ASR 0.6B/1.7B** 并升级乐谱预览 2.0 与多轨混音 WAV 导出。上图为 **Windows 2.4.0 实机首页**；更多功能界面如下：

| 音乐创作（ACE Music V1 Flash） | AI 分轨（批处理与多轨混音 WAV 导出） |
|---|---|
| ![音乐创作](docs/assets/win-2.4.0-music.png) | ![AI 分轨](docs/assets/win-2.4.0-separation.png) |
| **模型中心（28 组件状态与事务回退）** | **设置与更新通道** |
| ![模型中心](docs/assets/win-2.4.0-models.png) | ![设置界面](docs/assets/win-2.4.0-settings.png) |

[官方网站与六大工作流预览](https://swy2018.github.io/Aurora-Audio-Studio/#workflows) · [Windows 2.4.0 关于界面](docs/assets/win-2.4.0-about.png) · [历史 Mac 2.1.0 实机界面参考](docs/assets/mac-2.1.0-home.png)

Aurora 将音乐生成、配音与声音克隆、歌声转换、音轨分离、MIDI 扒谱和字幕制作整合到一个本地工作台。选择所需功能即可开始，素材、任务与成品集中管理。

## 选择你的平台

| | Windows | macOS |
|---|---|---|
| 系统 | Windows 10 / 11 x64 | macOS 26+ · Apple Silicon |
| 安装包 | `Aurora-Audio-Studio-2.3.2-Setup-x64.exe` | `Aurora-Audio-Studio-2.3.2-arm64.dmg` |
| 获取 | [Windows 2.3.2 正式版](https://github.com/swy2018/Aurora-Audio-Studio/releases/tag/v2.3.2) | [Mac 2.3.2 公证正式版](https://github.com/swy2018/Aurora-Audio-Studio/releases/tag/v2.3.2) |
| Beta 通道 | [Windows 2.4.0-beta.1 测试版](https://github.com/swy2018/Aurora-Audio-Studio/releases/tag/v2.4.0-beta.1) | 仅随正式版发布（当前为 2.3.2） |
| 安装 | 运行标准安装程序 | 打开 DMG，拖入 Applications |
| 加速 | NVIDIA RTX 推荐，依模型要求 | Apple Silicon 的 MPS / MLX 或 CPU，依模型实现 |
| 指南 | [Windows 使用说明](work/audio-studio/README-给音乐人的使用说明.md) | [Mac 使用说明](docs/macOS-user-guide.md) |

Mac 对应源码为 Release 中的 `Aurora-Audio-Studio-2.3.2-macOS-Source.zip`；普通 `Source.zip` 对应原始发布标签。

请选择与你的系统匹配的安装包；同名 `.sha256` 文件用于校验下载完整性。Windows 与 macOS 正式版均为 2.3.2（macOS 仅发布经 Developer ID 签名与 Apple 公证的正式版）。模型按需安装，不随安装包捆绑。各平台签名说明见[代码签名政策](CODE_SIGNING_POLICY.md)。

日常使用推荐下载正式版。如需体验预发布功能，可在更新设置中选择 Beta 通道。Beta 通道按平台选择最新可用版本（包括后续正式版）。详见[版本保留说明](docs/release-retention.md)。

Mac 推荐 [2.3.2 正式版](https://github.com/swy2018/Aurora-Audio-Studio/releases/tag/v2.3.2)，适用于 Apple Silicon / macOS 26+，已完成 Developer ID 签名与 Apple 公证。完整版本变更见[更新日志](CHANGELOG.md)，Mac 构建与公证说明见[Mac 发布说明](docs/macOS-release.md)。

### 正式版与测试版更新

在设置中选择“应用更新通道”，保存后生效。默认“正式版”；主动选择“测试版（含正式版）”才会收到 Beta。检查到更新并经你确认后，Aurora 会下载、校验并启动对应平台的安装流程；系统权限确认仍需你处理。

日常使用推荐选择正式版；如需体验预发布版本，可选择 Beta 通道。切换通道不会自动降级。使用“回退到上一个正式版”可确认并安装适用于当前平台的较早正式版，正式版和 Beta 均可使用。回退保留模型与成品，但旧版可能无法读取新版配置或记录，请先备份重要数据。

应用更新成功后不再保留旧应用副本；安装失败时仍保留必要的恢复保护。历史备份不会自动删除，模型自身的备份与回退机制不变。

## 当前版本更新

<!-- current-packages:start -->
当前源码版本 / Source version: `2.4.0`。实际可下载的平台安装包请以[官网](https://swy2018.github.io/Aurora-Audio-Studio/#download)和 [GitHub Releases](https://github.com/swy2018/Aurora-Audio-Studio/releases) 为准。 / See the website or Releases for available platform packages.
<!-- current-packages:end -->

<!-- release-notes-zh:start -->
- 原生接入 Qwen3-ASR 离线字幕与 IndexTTS-2.5 配音工作台：新增双端共享离线字幕执行器 Qwen3-ASR 0.6B/1.7B（自动联动 Qwen3-ForcedAligner 0.6B 词级对齐与无损原文回退）与 IndexTTS-2.5 原生嵌入式配音工作台（含 4 项离线辅助模型预下载与三组件原子回退）；支持 WAV/FLAC（含 32-bit 与 RFC 校验）/MP3/M4A/OGG 严格结构校验、多格式成片自动入库、成品库一键流转（分轨 / MIDI / 全分轨 MIDI / 字幕）及递归文件夹拖拽导入。
- 升级乐谱预览 2.0、多轨混音 WAV 导出与双端成品库交互：乐谱预览新增离屏画布缓存、0–127 全音域切换、试听 WAV/合成器 A/B 切换与安全 A-B 区间循环；多轨混音器新增 OfflineAudioContext 原生分块 WAV 导出（256 MB 校验与全静音保护）、原混音 A/B、实时 dB 读数并排除派生混音叠轨；WinUI 活动/文件列表升级增量刷新并补齐纵向滚动，双端成品库新增实时搜索与分类筛选。
- 强化运行时性能、模型安装事务与回归防护：核心查表与正则迁移至 FrozenDictionary/FrozenSet 与 [GeneratedRegex]；模型安装事务新增可信来源标记、原子提交逆转（兼容只读 .git 对象）与 7 天超期备份清理；完成 6 工程 0 警告构建、60 项 2.4.0 专项回归、6 种真实 FFmpeg 编码音频校验及 7 轮官方 Codex 只读交叉盲审（CLEAN 签收），并在本机 Windows 实测验证 Qwen3-TTS / ACE Music V1 Flash / Faster-Whisper 真实产出。
- 双端正式版同步发布：提供 Windows x64 安装包（未签名，随附 SHA-256 与纯净源码包）及 Apple Silicon macOS 安装包（GitHub Actions macos-15 构建、Developer ID 签名与 Apple 公证，随附 SHA-256 与 macOS 源码包）。macOS 端本地大模型多 GB 实机推理表现仍取决于用户芯片与内存配置。
<!-- release-notes-zh:end -->

模型中心分别显示文件状态和运行记录。成功完成任务后，会记录模型版本、时间及计算设备。“仅模型管理”表示支持下载与维护，但不能在 Aurora 内生成内容。可选模型的兼容性与运行表现取决于具体设备，请先使用短素材确认。

恢复任务时会使用保留的素材与参数重新处理，不会从中断步骤继续计算。模型下载在版本未变且来源支持续传时可继续；模型更新保留原文件与运行环境，以便回退，不自动删除旧模型。

音频可在成品库试听和导出；MIDI 可交给默认音乐软件编辑。Windows 与 Mac 2.1 新增乐谱整理、MusicXML 导出与合成音色校对回放，不替代专业制谱软件。SRT 可编辑后保存副本，已安装 Subtitle Edit 时也可交给它校对。

## 工作流

| 工作流 | 默认引擎 | 可选引擎 | 主要输出 |
|---|---|---|---|
| 音乐创作 | ACE Music V1 Flash | ACE-Step 1.5 XL Turbo、MiniMax-Music3（当前仅 Windows CUDA 后端） | 完整歌曲、纯音乐与草稿 |
| AI 配音与声音克隆 | Qwen3-TTS 1.7B | Qwen3-TTS 0.6B、F5-TTS、IndexTTS-2.5（2.4.0 起原生接入） | 配音与克隆音频 |
| 歌声克隆 | Seed-VC 44.1k | 按模型中心扩展 | 歌声与音色转换 |
| 去人声 / AI 分轨 | BS-RoFormer Vocals Revive V3e（二轨） | BS-RoFormer-SW 六轨、Demucs 4 | 独立音频轨与混音 WAV 导出 |
| AI 扒谱 | TransKun V2 | YourMT3+、ByteDance Piano、Basic Pitch | 标准 MIDI 与 MusicXML |
| 视频 AI 字幕 | Windows：Faster-Whisper XXL；Mac：faster-whisper（CPU int8） | Small、Large v3 Turbo、Large v3、Qwen3-ASR 0.6B/1.7B + ForcedAligner（2.4.0 起原生接入） | SRT 与转写数据 |

模型与第三方工具保留各自上游许可。模型大小、显存建议、语言能力和来源会在模型中心逐项显示。下表是共同模型目录：MiniMax-Music3 的当前 CUDA 后端及 Faster-Whisper XXL 二进制不支持 Mac；标注为“仅下载管理”的模型在 Windows 和 Mac 上均不支持生成内容。

<!-- model-capabilities:start -->
<details>
<summary>全部模型接入状态 / All model interfaces</summary>

| 模型 / Model | 操作入口 / Interface | 上游许可 / License |
|---|---|---|
| ACE Music V1 Flash · 新一代默认引擎 | 嵌入式工作台 / Embedded | Apache-2.0 |
| ACE-Step 1.5 XL Turbo | 嵌入式工作台 / Embedded | Apache-2.0 |
| MiniMax-Music3 | 嵌入式工作台 / Embedded | MiniMax-Music3 Community License |
| HeartMuLa 3B · Happy New Year | 仅下载管理 / Download only | Apache-2.0 |
| Qwen3-TTS 1.7B · 声音克隆 | 嵌入式工作台 / Embedded | Apache-2.0 |
| Qwen3-TTS 1.7B · 专业音色 | 嵌入式工作台 / Embedded | Apache-2.0 |
| Qwen3-TTS 1.7B · 音色设计 | 嵌入式工作台 / Embedded | Apache-2.0 |
| Qwen3-TTS 0.6B · 轻量声音克隆 | 嵌入式工作台 / Embedded | Apache-2.0 |
| Qwen3-TTS 0.6B · 轻量专业音色 | 嵌入式工作台 / Embedded | Apache-2.0 |
| F5-TTS · 多语言声音克隆 | 嵌入式工作台 / Embedded | MIT code / CC-BY-NC-4.0 weights (noncommercial) |
| IndexTTS-2.5 · 可控配音 | 嵌入式工作台 / Embedded | Bilibili Model License |
| Seed-VC 44.1k | 嵌入式工作台 / Embedded | Review upstream license |
| SoulX-Singer-SVC · 零样本歌声转换 | 仅下载管理 / Download only | Apache-2.0 |
| BS-RoFormer-SW · 多轨高质量 | 原生任务 / Native | Review upstream license |
| BS-RoFormer Vocals Revive V3e · 二轨 | 原生任务 / Native | Review upstream license |
| Demucs 4 · 通用四轨分离 | 原生任务 / Native | MIT |
| YourMT3+ Multi-Instrument | 原生任务 / Native | Review upstream license |
| TransKun V2 · 钢琴扒谱 | 原生任务 / Native | MIT |
| ByteDance Piano · 经典模型 | 原生任务 / Native | Review upstream license |
| Spotify Basic Pitch · 轻量扒谱 | 原生任务 / Native | Apache-2.0 |
| Faster-Whisper XXL | 共享组件 / Runtime | MIT |
| Faster-Whisper Small | 原生任务 / Native | MIT |
| Faster-Whisper Large v3 Turbo | 原生任务 / Native | MIT |
| Faster-Whisper Large v3 | 原生任务 / Native | MIT |
| Qwen3-ASR 0.6B · 快速识别 | 原生任务 / Native | Apache-2.0 |
| Qwen3-ASR 1.7B · 高质量识别 | 原生任务 / Native | Apache-2.0 |
| Qwen3 ForcedAligner 0.6B · 精确时间轴 | 共享组件 / Runtime | Apache-2.0 |
| Subtitle Edit | 外部编辑器 / External editor | GPL-3.0 |

</details>
<!-- model-capabilities:end -->

## Windows 安装

### 系统要求

- Windows 10 或 Windows 11 x64
- SoX 的完整 Unicode 路径支持需要 Windows 10 1903 或更新版本；更早的 Windows 10 未在本轮验证。
- 建议使用 NVIDIA RTX 显卡
- 模型根据实际工作流单独下载
- 大型模型安装前请预留模型中心建议的磁盘空间

### 标准安装

1. 打开 [Releases](https://github.com/swy2018/Aurora-Audio-Studio/releases/latest)。
2. 下载该版本的 Windows x64 安装包（文件名以 `-Setup-x64.exe` 结尾）和同名 `.sha256` 文件。
3. 运行安装程序，阅读并接受 GNU GPL v3.0，选择安装位置和桌面快捷方式。
4. 首次打开 Aurora，直接选择需要的功能；需要时再确认模型、处理记录和成品目录。

默认安装位置是 `C:\Program Files\Aurora Audio Studio`。覆盖升级会保留用户设置、任务记录、模型、处理记录和成品；从 Windows 2.1.0-beta.2 起，卸载只移除应用，不删除任何账户的设置或任务记录。

### 第一次使用建议

1. 在首页直接选择音乐、配音、歌声、分轨、扒谱或字幕功能，不需要先新建项目。
2. Aurora 会根据当前功能提示所需模型；下载前会显示体积、目标位置和可用空间。
3. 导入素材的功能会在进入后提示添加文件；音乐、配音和歌声工作台可直接选择引擎进入。
4. 先处理一份 5–10 秒短样本。在成品库检查实际结果；分轨、扒谱和字幕可从原记录恢复参数后再次处理。

## 数据与隐私

Aurora 不提供云端生成服务，素材与结果保存在你指定的本地目录。下载应用更新或安装模型时，会连接 GitHub、Hugging Face、PyPI 或模型列明的来源；指定依赖下载失败时可使用清华大学 PyPI 镜像，仍按官方摘要验证文件。

- [隐私说明](PRIVACY.md)
- [代码签名政策](CODE_SIGNING_POLICY.md)
- [GNU GPL v3.0](LICENSE)
- [反馈问题或提出建议](https://github.com/swy2018/Aurora-Audio-Studio/issues/new/choose)

## 开发

两端均使用 .NET 10。Windows 使用 WinUI 3 / Windows App SDK，Mac 使用 Avalonia，并共享设置、任务和成果等服务。官网使用原生 HTML、CSS 与 ES Modules，部署到 GitHub Pages。Mac 的本地编译、签名和公证见 [Mac 发布说明](docs/macOS-release.md)。

```powershell
.\work\audio-studio\tools\Prepare-WindowsRuntime.ps1
dotnet restore .\work\audio-studio\AuroraAudioStudio\AuroraAudioStudio.csproj --runtime win-x64
dotnet build .\work\audio-studio\AuroraAudioStudio\AuroraAudioStudio.csproj -c Release -p:Platform=x64
dotnet publish .\work\audio-studio\AuroraAudioStudio\AuroraAudioStudio.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o .\publish\Aurora-Audio-Studio
```

运行回归检查：

```powershell
dotnet run --project .\work\audio-studio\AuroraAudioStudio.UpdateFlowTests\AuroraAudioStudio.UpdateFlowTests.csproj -- .\work\audio-studio\AuroraAudioStudio.iss
```

## 项目结构

```text
docs/                                      官方网站
work/audio-studio/AuroraAudioStudio/       WinUI 3 桌面端
work/audio-studio/AuroraAudioStudio.Mac/   Avalonia Mac 桌面端
work/audio-studio/AuroraAudioStudio.Core/  共享服务与 Mac 运行时桥接
work/audio-studio/AuroraAudioStudio.iss    Inno Setup 安装脚本
model-manifest.json                        固定下载包的可验证模型更新清单
CHANGELOG.md                               中英双语更新日志
```

## 许可

Aurora Audio Studio 以 [GNU General Public License v3.0](LICENSE) 开源。模型、运行时和第三方组件遵循各自许可。

日语字体 Noto Sans JP 随附 [OFL-1.1 许可](work/audio-studio/AuroraAudioStudio/Assets/Fonts/NotoSansJP-OFL.txt)。[F5-TTS 官方模型权重](https://huggingface.co/SWivid/F5-TTS) 使用 CC-BY-NC-4.0，不能把代码的 MIT 许可理解为模型允许商用。

---

<a id="english"></a>

## English

Aurora Audio Studio 2.3 brings music, voice, singing, stem separation, MIDI transcription, and subtitles into one local **Mineral Studio** workspace for Windows and macOS. Both Windows Stable and macOS Stable are **2.3.2** (macOS ships on formal Developer ID signed & Apple notarized releases only). Screenshots above show the real Windows 2.3.0 interface. See the platform table above, the [Mac guide](docs/macOS-user-guide.md), and the [Mac build and distribution guide](docs/macOS-release.md).

[Stable 2.3.2](https://github.com/swy2018/Aurora-Audio-Studio/releases/tag/v2.3.2) provides the unsigned Windows x64 installer, the Developer ID signed & notarized Apple Silicon macOS DMG, and matching clean source archives. Early-access Windows testers can try [Windows Beta 2.4.0-beta.1](https://github.com/swy2018/Aurora-Audio-Studio/releases/tag/v2.4.0-beta.1) (macOS ships on notarized formal releases only). See [CHANGELOG.md](CHANGELOG.md) and the [Mac release guide](docs/macOS-release.md) for full details.

Choose Stable or Beta in Settings and save. Stable is the default; Beta includes prereleases and subsequent stable versions. Updates download and verify the package for your platform before installer handoff. Switching from Beta to Stable never silently downgrades. Beta releases are intended for users who want early access; back up important settings before upgrading.

Use “Revert to previous stable release” to review and install the latest stable version older than your current app, for your platform. This is available from both Stable and Beta and does not change your update channel. Models and results are preserved, but older versions may not read newer settings or records. Back up important data first.

Successful app installation no longer retains an old app copy. Replacement failures retain recovery protection. Existing backups and model-specific backup and rollback behavior are unchanged.

### Current release notes

<!-- release-notes-en:start -->
- Added native Qwen3-ASR offline subtitles and IndexTTS-2.5 voice workbench: introduced the shared Qwen3-ASR 0.6B/1.7B offline subtitle runner (with automatic Qwen3-ForcedAligner 0.6B word alignment and lossless transcript fallback) and native IndexTTS-2.5 embedded voice workbench (with 4 offline auxiliary hf_cache pre-downloads and atomic 3-component rollback); added strict WAV/FLAC (including 32-bit & RFC CRC checks)/MP3/M4A/OGG structural validation, multi-format workbench capture, universal Results handoffs (Separation / MIDI / All-Stems MIDI / Subtitles), and recursive folder drag-and-drop.
- Upgraded Score Preview 2.0, Stem Mixer 2.0 WAV export, and dual-platform Results UX: Score Preview adds offscreen static canvas caching, full 0–127 pitch range toggle, Review WAV vs. Synth A/B with fallback, and clamped A-B loop playback; Stem Mixer adds native chunked OfflineAudioContext PCM16 WAV export (256 MB cap & muted-all guard), Original Mix A/B, live dB readout, and authoritative stem discovery excluding exported mixes; WinUI activity/file lists use incremental collection sync with proper scrolling, and Results adds live search & kind filters on both platforms.
- Hardened runtime performance, transactional installs, and automated verification: migrated hot lookups/regexes to FrozenDictionary/FrozenSet and [GeneratedRegex]; added trusted-origin markers, atomic CommitWithReceipt/RevertCommit (safe with read-only .git objects), and 7-day stale backup pruning; verified with zero-warning Release builds across 6 .NET projects, 60 2.4.0 regression checks, 6 real FFmpeg-encoded audio fixtures, 7 rounds of read-only Codex cross-review (CLEAN), and real local Windows runs on Qwen3-TTS, ACE Music V1 Flash, and Faster-Whisper.
- Dual-platform formal release: ships unsigned Windows x64 installer with SHA-256 and clean source archive, alongside Developer ID signed & Apple notarized Apple Silicon macOS DMG (built on GitHub Actions macos-15) with SHA-256 and macOS source archive. Real multi-GB local model inference performance on macOS depends on local Apple Silicon hardware and unified memory.
<!-- release-notes-en:end -->

Read the [capability matrix](docs/capabilities.json) and [Mac release requirements](docs/macOS-release.md) for exact scope. Download-only models are not runnable workbenches. Retrying an interrupted task restarts inference from its saved inputs and parameters. Windows and Mac 2.1 add MusicXML export and synthesized reference playback; professional notation editing still requires a notation application. Audio playback and subtitle-copy editing are available in Results.

### Local by design

Aurora does not operate a cloud generation service. Media and generated output remain in the directories chosen by the user. App updates and model deployment connect to GitHub, Hugging Face, PyPI or the source identified for each model. A specified dependency may resume from Tsinghua University's PyPI mirror if the primary download fails; its official checksum is still required.

### Install

1. Open the latest [Release](https://github.com/swy2018/Aurora-Audio-Studio/releases/latest).
2. Download the Windows x64 installer for that release (ending in `-Setup-x64.exe`) and its `.sha256` file.
3. Run Setup, review GNU GPL v3.0, and choose the destination and shortcut options.
4. Choose a feature on first launch; confirm model, processing-record, and output folders only when needed.

Aurora defaults to `C:\Program Files\Aurora Audio Studio`. In-place upgrades preserve settings, task history, models, processing records, and output. Uninstall removes only the application and preserves settings, logs, task history, models, projects, and outputs.

### Technology

- .NET 10
- WinUI 3
- Windows App SDK
- Inno Setup
- Native HTML, CSS, and ES Modules for the website

Aurora Audio Studio is licensed under the [GNU General Public License v3.0](LICENSE). Models, runtimes, and third-party components retain their own licenses.

Noto Sans JP includes its OFL-1.1 license. [F5-TTS model weights](https://huggingface.co/SWivid/F5-TTS) are CC-BY-NC-4.0; the code's MIT license does not grant commercial rights to the pretrained weights.
