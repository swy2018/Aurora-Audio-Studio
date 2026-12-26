import { chooseDownload } from './release-policy.mjs';
import { loadReleaseData } from './release-data.mjs';

const $ = selector => document.querySelector(selector);

const featureData = {
  music: {
    title: ['从文字到完整歌曲', 'From words to a complete song'],
    desc: ['输入创作描述、歌词与风格，在统一配色的本地模型工作台中直接生成完整歌曲与编曲。', 'Describe the track, lyrics, and style to compose full songs inside a unified local studio workbench.'],
    input: ['文字描述、歌词与风格', 'Prompt, lyrics, and style'],
    engine: 'ACE Music V1 Flash',
    optional: ['ACE-Step 1.5 XL Turbo · MiniMax-Music3', 'ACE-Step 1.5 XL Turbo · MiniMax-Music3'],
    output: ['本地音频文件（成品库统一试听与导出）', 'Local audio masters ready to audition and export']
  },
  voice: {
    title: ['给文字一个真实声音', 'Give your words a voice'],
    desc: ['使用专业预设音色、自然语言设计新声音，或借助有授权的参考音频完成本地声音克隆。', 'Pick a studio preset, design a new timbre from text, or clone from an authorized reference recording locally.'],
    input: ['文稿与可选参考音频', 'Script and optional reference audio'],
    engine: 'Qwen3-TTS 1.7B',
    optional: ['Qwen3-TTS 0.6B · F5-TTS · IndexTTS-2.5', 'Qwen3-TTS 0.6B · F5-TTS · IndexTTS-2.5'],
    output: ['高质量配音与克隆音频', 'Clean speech and cloned vocal tracks']
  },
  singing: {
    title: ['保留演唱，转换音色', 'Keep the performance. Change the voice.'],
    desc: ['保留源演唱的旋律、节奏与情绪表达，在本地工作台中转换为有授权的目标人声音色。', 'Preserve pitch, timing, and phrasing from a vocal take while converting to an authorized target timbre.'],
    input: ['源歌曲与参考人声', 'Source vocal and reference voice'],
    engine: 'Seed-VC 44.1k',
    optional: ['按模型中心持续扩展', 'Expandable via Model Center'],
    output: ['转换后的高采样率人声音轨', 'Converted 44.1 kHz vocal audio']
  },
  separation: {
    title: ['把混音拆开，继续创作', 'Separate the mix. Keep creating.'],
    desc: ['支持二轨人声伴奏到多乐器分轨，批量队列置顶操作，完成后可一键送去混音试听或 AI 扒谱。', 'Split vocals/accompaniment or full multi-instrument stems in batches, then audition in the stem mixer or hand off to MIDI transcription.'],
    input: ['音频或视频素材（支持批处理）', 'Audio or video files (batch ready)'],
    engine: 'BS-RoFormer Vocals Revive V3e',
    optional: ['BS-RoFormer-SW 六轨 · Demucs 4', 'BS-RoFormer-SW 6-Stem · Demucs 4'],
    output: ['独立多格式音轨 + 离线多轨混音 WAV 导出', 'Separate multi-format stems + offline stem mixer WAV export']
  },
  transcription: {
    title: ['从演奏到 MIDI 与乐谱', 'From performance to MIDI and notation'],
    desc: ['按独奏钢琴或多乐器场景匹配扒谱模型；支持声部整理、MusicXML 导出与合成音色校对回放。', 'Match piano or multi-instrument models to your recording, arrange parts, export MusicXML, and audit with synthesized playback.'],
    input: ['演奏录音或分轨音频', 'Recorded performance or separated stems'],
    engine: 'TransKun V2',
    optional: ['YourMT3+ · ByteDance Piano · Basic Pitch', 'YourMT3+ · ByteDance Piano · Basic Pitch'],
    output: ['标准 MIDI · MusicXML 乐谱整理', 'Standard MIDI · MusicXML score preparation']
  },
  subtitles: {
    title: ['把语音变成精准时间轴', 'Turn speech into a clean timeline'],
    desc: ['本地识别音视频语音并批量生成 SRT 字幕，支持直接预览编辑保存副本，或交给 Subtitle Edit 精校。', 'Transcribe audio or video into SRT timelines in batches, edit copies in Results, or open directly in Subtitle Edit.'],
    input: ['音视频素材（支持批处理）', 'Audio or video files (batch ready)'],
    engine: 'Faster-Whisper Large v3 Turbo',
    optional: ['Faster-Whisper Small / Large v3 · Qwen3-ASR 0.6B/1.7B · Subtitle Edit', 'Faster-Whisper Small / Large v3 · Qwen3-ASR 0.6B/1.7B · Subtitle Edit'],
    output: ['标准 SRT 字幕与转写记录', 'Standard SRT subtitles and transcript data']
  }
};

let language = 'zh';
let feature = 'music';
let releases = null;
let releaseError = false;
let releaseSource = '';
let models = [];

try {
  language = localStorage.getItem('aurora-language') === 'en' ? 'en' : 'zh';
} catch { /* Browser storage is optional. */ }

const t = (zh, en) => (language === 'en' ? en : zh);

function renderFeature(scrollTab = false) {
  const row = featureData[feature];
  const idx = language === 'en' ? 1 : 0;
  $('#workflow-title').textContent = row.title[idx];
  $('#workflow-description').textContent = row.desc[idx];
  $('#workflow-input').textContent = row.input[idx];
  $('#workflow-engine').textContent = row.engine;
  $('#workflow-optional').textContent = row.optional[idx];
  $('#workflow-output').textContent = row.output[idx];

  const img = $('#workflow-image');
  const webpSource = $('#workflow-source-webp');
  const nextSrc = `assets/win-2.3.0-${feature}.png`;
  const nextSrcset = `assets/win-2.3.0-${feature}-800w.webp 800w, assets/win-2.3.0-${feature}.webp 1600w`;
  if (webpSource && webpSource.getAttribute('srcset') !== nextSrcset) {
    webpSource.srcset = nextSrcset;
  }
  if (img.getAttribute('src') !== nextSrc) {
    img.src = nextSrc;
  }
  const activeTab = $(`#tab-${feature}`);
  img.alt = t('Aurora Windows 2.3.0 实机界面：', 'Real Aurora Windows 2.3.0 screen: ') + activeTab.textContent;
  $('#workflow-image-link').href = nextSrc;
  $('#workflow-panel').setAttribute('aria-labelledby', `tab-${feature}`);

  document.querySelectorAll('[role=tab]').forEach(tab => {
    const selected = tab.dataset.feature === feature;
    tab.setAttribute('aria-selected', String(selected));
    tab.tabIndex = selected ? 0 : -1;
    if (selected && scrollTab) {
      tab.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    }
  });
}

function renderDownloads() {
  const channel = $('#download-channel').value;
  for (const platform of ['windows', 'mac']) {
    const link = $(`#download-${platform}`);
    const checksum = $(`#checksum-${platform}`);
    const status = $(`#${platform}-version`);
    link.href = 'https://github.com/swy2018/Aurora-Audio-Studio/releases';
    checksum.hidden = true;
    link.textContent = t(
      `查看 ${platform === 'mac' ? 'macOS' : 'Windows'} 发布包`,
      `View ${platform === 'mac' ? 'macOS' : 'Windows'} releases`
    );
    if (!releases) {
      status.textContent = releaseError
        ? t('暂时无法读取发布信息，请打开 GitHub 查看。', 'Release metadata unavailable. Open GitHub to download.')
        : t('正在读取 GitHub 发布信息…', 'Loading GitHub releases…');
      continue;
    }
    const selected = chooseDownload(releases, platform, channel);
    if (!selected) {
      status.textContent = t('此通道暂未提供完整的平台安装包。', 'No complete package is available for this platform and channel.');
      continue;
    }
    link.href = selected.url;
    link.textContent = t('下载 ', 'Download ') + selected.version;
    checksum.href = selected.checksum;
    checksum.hidden = false;
    status.textContent = (selected.beta ? 'Beta · ' : t('正式版 · ', 'Stable · '))
      + selected.name
      + (platform === 'mac' && channel === 'beta' ? t(' · macOS 仅随正式版发布', ' · macOS ships on Stable only') : '')
      + (releaseSource === 'snapshot' ? t(' · 官网已核验清单', ' · Verified snapshot') : '');
  }
}

function renderModels() {
  const body = $('#models-body');
  body.replaceChildren();
  const mode = value => ({
    'embedded-workbench': t('内嵌工作台', 'Embedded workbench'),
    'native-task': t('内置处理工具', 'Native tool'),
    'download-only': t('仅模型管理', 'Management only'),
    'shared-runtime': t('共享组件', 'Shared runtime'),
    'external-editor': t('外部编辑器', 'External editor')
  })[value] || value;

  for (const model of models) {
    const row = document.createElement('tr');
    const macMode = ['minimax-music3', 'faster-whisper'].includes(model.id)
      ? t('暂不支持 macOS', 'Not on macOS')
      : mode(model.mode);
    for (const text of [language === 'en' ? model.nameEn : model.name, mode(model.mode), macMode, model.license]) {
      const cell = document.createElement('td');
      cell.textContent = text;
      row.append(cell);
    }
    body.append(row);
  }
}

function setLanguage(value) {
  language = value;
  document.documentElement.lang = value === 'en' ? 'en' : 'zh-CN';
  document.querySelectorAll('[data-zh]').forEach(el => {
    el.textContent = el.dataset[value];
  });
  document.querySelectorAll('[data-alt-zh]').forEach(el => {
    el.alt = value === 'en' ? el.dataset.altEn : el.dataset.altZh;
  });
  $('#language').textContent = value === 'en' ? '中文' : 'EN';
  try {
    localStorage.setItem('aurora-language', value);
  } catch { /* No persistent storage required. */ }
  renderFeature(false);
  renderDownloads();
  renderModels();
}

$('#language').addEventListener('click', () => setLanguage(language === 'zh' ? 'en' : 'zh'));

const tabs = [...document.querySelectorAll('[role=tab]')];
tabs.forEach((tab, index) => {
  tab.addEventListener('click', () => {
    feature = tab.dataset.feature;
    renderFeature(true);
  });
  tab.addEventListener('keydown', event => {
    let next;
    if (event.key === 'ArrowRight') next = (index + 1) % tabs.length;
    if (event.key === 'ArrowLeft') next = (index - 1 + tabs.length) % tabs.length;
    if (event.key === 'Home') next = 0;
    if (event.key === 'End') next = tabs.length - 1;
    if (next !== undefined) {
      event.preventDefault();
      feature = tabs[next].dataset.feature;
      renderFeature(true);
      tabs[next].focus();
    }
  });
});

$('#download-channel').addEventListener('change', renderDownloads);

setLanguage(language);

loadReleaseData(fetch, (data, source) => {
  releases = data;
  releaseSource = source;
  renderDownloads();
}).then(available => {
  releaseError = !available;
  renderDownloads();
});

fetch('capabilities.json')
  .then(response => {
    if (!response.ok) throw new Error('Catalog request failed');
    return response.json();
  })
  .then(data => {
    models = data.models;
    renderModels();
  })
  .catch(() => {
    $('#model-status').append(
      document.createTextNode(t(' · 读取失败，可直接打开模型数据。', ' · Could not load; open the data link directly.'))
    );
  });
