using System.Net;
using System.Text.Json;

namespace AuroraAudioStudio.Services;

public sealed record StemTrack(string Name, Uri AudioUri);

public static class StemMixerHtml
{
    public static IReadOnlyList<string> DiscoverSiblingStems(string audioPath, IReadOnlyList<string>? knownStems = null)
    {
        if (string.IsNullOrWhiteSpace(audioPath)) return [];
        var full = Path.GetFullPath(audioPath);
        if (knownStems is { Count: > 0 })
        {
            var authoritative = knownStems
                .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p) && ArtifactValidator.IsSupportedAudioExtension(p))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .ToArray();
            if (authoritative.Length > 0 && authoritative.Contains(full, StringComparer.OrdinalIgnoreCase))
                return FilterPlaybackStems(authoritative);
        }
        var directory = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return [];
        var files = Directory.EnumerateFiles(directory)
            .Where(path => ArtifactValidator.IsSupportedAudioExtension(path) && !IsDerivedMixExport(path))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
        return FilterPlaybackStems(files);
    }

    public static bool IsDerivedMixExport(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        return stem.EndsWith("-stem-mix", StringComparison.OrdinalIgnoreCase)
            || stem.EndsWith("_stem_mix", StringComparison.OrdinalIgnoreCase)
            || stem.EndsWith("-mix", StringComparison.OrdinalIgnoreCase)
            || stem.EndsWith("_mix", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> FilterPlaybackStems(IReadOnlyList<string> paths)
    {
        static bool IsAggregateMix(string path) =>
            Path.GetFileNameWithoutExtension(path).EndsWith("_instrumental", StringComparison.OrdinalIgnoreCase);
        // Six-stem separation emits an extra _instrumental aggregate mix alongside drums/bass/guitar/piano/other.
        // Keep both files in two-stem mode, but exclude the aggregate mix when multiple independent stems exist.
        var nonMix = paths.Where(p => !IsAggregateMix(p)).ToArray();
        return nonMix.Length > 1 ? nonMix : paths;
    }

    public static string MimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wav" => "audio/wav",
        ".mp3" => "audio/mpeg",
        ".flac" => "audio/flac",
        ".m4a" => "audio/mp4",
        ".ogg" => "audio/ogg",
        _ => "application/octet-stream"
    };

    public static string Render(string title, IReadOnlyList<StemTrack> tracks, bool darkTheme, string language)
    {
        var isEn = language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var isJa = language.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
        var isTw = language.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) || language.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase);
        var playLabel = isEn ? "Play" : isJa ? "再生" : isTw ? "播放" : "播放";
        var pauseLabel = isEn ? "Pause" : isJa ? "一時停止" : isTw ? "暫停" : "暂停";
        var stopLabel = isEn ? "Stop" : isJa ? "停止" : isTw ? "停止" : "停止";
        var loadingLabel = isEn ? "Decoding stems..." : isJa ? "ステムを読み込み中..." : isTw ? "正在解碼音軌波形…" : "正在解码音轨波形…";
        var readyLabel = isEn ? "Click waveform to seek · Space play/pause · A for Original A/B" : isJa ? "波形クリックでシーク · Space再生 · Aで原音比較" : isTw ? "點擊波形跳轉 · 空白鍵播放/暫停 · A 鍵原混音 A/B 比較" : "点击波形跳转 · 空格键播放/暂停 · A 键原混音 A/B 对比";
        var resetLabel = isEn ? "Reset Mix" : isJa ? "ミックス初期化" : isTw ? "重置混音" : "重置混音";
        var abLabel = isEn ? "Original A/B" : isJa ? "原音 A/B" : isTw ? "原混音 A/B" : "原混音 A/B";
        var exportLabel = isEn ? "Export Mix WAV" : isJa ? "ミックス WAV 書出" : isTw ? "匯出混音 WAV" : "导出混音 WAV";
        var renderingLabel = isEn ? "Rendering mix WAV..." : isJa ? "ミックス WAV を書き出し中..." : isTw ? "正在算圖混音 WAV…" : "正在渲染混音 WAV…";
        var exportedLabel = isEn ? "Mix WAV exported." : isJa ? "ミックス WAV を書き出しました。" : isTw ? "已匯出混音 WAV。" : "已导出混音 WAV。";
        var mutedExportLabel = isEn ? "All stems are muted or at 0% gain. Unmute at least one stem to export." : isJa ? "すべてのステムが無音です。1 つ以上のステムを有効にして書き出してください。" : isTw ? "所有音軌已靜音或增益為 0%，請至少啟用一條音軌再匯出。" : "所有音轨已静音或增益为 0%，请至少启用一条音轨再导出。";
        var tooLargeLabel = isEn ? "Mix exceeds the 256 MB WAV export limit. Trim or export shorter sections." : isJa ? "ミックス WAV の書き出し上限（256 MB）を超えています。" : isTw ? "混音長度超過 256 MB WAV 匯出上限。" : "混音长度超过 256 MB WAV 导出上限。";
        var canceledLabel = isEn ? "Export canceled." : isJa ? "書き出しをキャンセルしました。" : isTw ? "已取消匯出。" : "已取消导出。";
        var exportFailLabel = isEn ? "Export failed: " : isJa ? "書き出しに失敗しました: " : isTw ? "匯出失敗：" : "导出失败：";

        var bg = darkTheme ? "#0F1614" : "#F7FAF8";
        var surface = darkTheme ? "#1B2723" : "#FFFFFF";
        var border = darkTheme ? "#2A3B35" : "#D5E1DA";
        var ink = darkTheme ? "#EDF6F2" : "#131E1A";
        var muted = darkTheme ? "#93A9A0" : "#50635A";
        var accent = darkTheme ? "#4CC9A1" : "#145B47";
        var onAccent = darkTheme ? "#0D201A" : "#FFFFFF";
        var paletteJson = darkTheme
            ? "['#4CC9A1', '#7ADCB9', '#7AA2F7', '#F0B058', '#68D0E8', '#A5C4B7']"
            : "['#145B47', '#2D7D65', '#4F6CD8', '#8A4B06', '#2D8CA8', '#526B62']";

        var payload = JsonSerializer.Serialize(tracks.Select(t => new { name = t.Name, url = t.AudioUri.AbsoluteUri }))
            .Replace("</", "<\\/", StringComparison.Ordinal);
        var safeFileBase = string.Concat((title ?? "aurora-mix").Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        if (string.IsNullOrWhiteSpace(safeFileBase)) safeFileBase = "aurora-mix";

        return $$"""
<!doctype html>
<html lang="{{(isEn ? "en" : isJa ? "ja" : isTw ? "zh-TW" : "zh-CN")}}">
<head>
<meta charset="utf-8">
<title>{{WebUtility.HtmlEncode(title)}}</title>
<style>
  * { box-sizing: border-box; }
  body { margin: 0; padding: 14px; background: {{bg}}; color: {{ink}}; font: 13px/1.4 system-ui, -apple-system, "Segoe UI", sans-serif; user-select: none; }
  .bar { display: flex; align-items: center; gap: 8px; padding: 10px 14px; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; margin-bottom: 12px; flex-wrap: wrap; }
  .title { font-weight: 600; font-size: 14px; margin-right: auto; }
  button { border: 1px solid {{border}}; background: {{surface}}; color: {{ink}}; border-radius: 8px; padding: 6px 11px; cursor: pointer; font: 600 12px inherit; transition: transform 150ms cubic-bezier(0.23,1,0.32,1), background 160ms ease, border-color 160ms ease; }
  button:active:not(:disabled) { transform: scale(0.97); }
  @media (prefers-reduced-motion: reduce) { button { transition: none; } button:active:not(:disabled) { transform: none; } }
  button:hover:not(:disabled) { border-color: {{accent}}; }
  button:disabled { opacity: .45; cursor: not-allowed; }
  button.primary, button.active { background: {{accent}}; color: {{onAccent}}; border-color: {{accent}}; }
  .time { font-variant-numeric: tabular-nums; font-weight: 600; color: {{muted}}; min-width: 112px; text-align: right; }
  .status { font-size: 12px; color: {{muted}}; margin-bottom: 10px; }
  .tracks { display: flex; flex-direction: column; gap: 8px; }
  .track { display: grid; grid-template-columns: 230px 1fr; gap: 12px; align-items: center; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; padding: 10px 12px; }
  .meta { display: flex; flex-direction: column; gap: 6px; }
  .name { font-weight: 600; font-size: 13px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .ctrl { display: flex; align-items: center; gap: 6px; }
  .pill { padding: 3px 8px; font-size: 11px; min-width: 28px; }
  .pill.mute.on { background: #8A4B06; color: #fff; border-color: #8A4B06; }
  .pill.solo.on { background: {{accent}}; color: {{onAccent}}; border-color: {{accent}}; }
  input[type=range] { width: 84px; accent-color: {{accent}}; }
  .db { font-family: ui-monospace, Consolas, monospace; font-size: 11px; color: {{muted}}; min-width: 48px; text-align: right; font-variant-numeric: tabular-nums; }
  .wave-wrap { position: relative; height: 58px; cursor: pointer; border-radius: 6px; overflow: hidden; background: {{bg}}; }
  canvas { width: 100%; height: 100%; display: block; }
</style>
</head>
<body>
  <div class="bar">
    <div class="title">{{WebUtility.HtmlEncode(title)}}</div>
    <button id="playBtn" class="primary" disabled>{{WebUtility.HtmlEncode(playLabel)}}</button>
    <button id="stopBtn" disabled>{{WebUtility.HtmlEncode(stopLabel)}}</button>
    <button id="abBtn" disabled>{{WebUtility.HtmlEncode(abLabel)}}</button>
    <button id="resetBtn" disabled>{{WebUtility.HtmlEncode(resetLabel)}}</button>
    <button id="exportBtn" disabled>{{WebUtility.HtmlEncode(exportLabel)}}</button>
    <div id="time" class="time">00:00.0 / 00:00.0</div>
  </div>
  <div id="status" class="status">{{WebUtility.HtmlEncode(loadingLabel)}}</div>
  <div id="tracks" class="tracks"></div>
<script>
const TRACKS = {{payload}};
const COLORS = {{paletteJson}};
const PLAY_LABEL = {{JsonSerializer.Serialize(playLabel)}};
const PAUSE_LABEL = {{JsonSerializer.Serialize(pauseLabel)}};
const READY_LABEL = {{JsonSerializer.Serialize(readyLabel)}};
const RENDERING_LABEL = {{JsonSerializer.Serialize(renderingLabel)}};
const EXPORTED_LABEL = {{JsonSerializer.Serialize(exportedLabel)}};
const MUTED_EXPORT_LABEL = {{JsonSerializer.Serialize(mutedExportLabel)}};
const TOO_LARGE_LABEL = {{JsonSerializer.Serialize(tooLargeLabel)}};
const CANCELED_LABEL = {{JsonSerializer.Serialize(canceledLabel)}};
const EXPORT_FAIL_LABEL = {{JsonSerializer.Serialize(exportFailLabel)}};
const MAX_EXPORT_BYTES = {{StemMixExportSession.MaxExportBytes}};
const FILE_BASE = {{JsonSerializer.Serialize(safeFileBase)}};

const AudioCtx = window.AudioContext || window.webkitAudioContext;
const OfflineCtx = window.OfflineAudioContext || window.webkitOfflineAudioContext;
let ctx = null;
let duration = 0;
let playing = false;
let bypassOriginal = false;
let startCtxTime = 0;
let offset = 0;
let rafId = 0;

const state = TRACKS.map((t, i) => ({
  name: t.name,
  url: t.url,
  color: COLORS[i % COLORS.length],
  buffer: null,
  peaks: null,
  gain: 1.0,
  muted: false,
  solo: false,
  source: null,
  gainNode: null,
  canvas: null,
  muteBtn: null,
  soloBtn: null,
  slider: null,
  dbEl: null
}));

const playBtn = document.getElementById('playBtn');
const stopBtn = document.getElementById('stopBtn');
const abBtn = document.getElementById('abBtn');
const resetBtn = document.getElementById('resetBtn');
const exportBtn = document.getElementById('exportBtn');
const timeEl = document.getElementById('time');
const statusEl = document.getElementById('status');
const tracksEl = document.getElementById('tracks');

function fmt(sec) {
  const s = Math.max(0, sec);
  const m = Math.floor(s / 60);
  const r = (s % 60).toFixed(1).padStart(4, '0');
  return String(m).padStart(2, '0') + ':' + r;
}

function fmtDb(gain) {
  if (gain <= 0.001) return '-∞ dB';
  const db = 20 * Math.log10(gain);
  return (db >= 0 ? '+' : '') + db.toFixed(1) + ' dB';
}

function currentPos() {
  if (!playing || !ctx) return offset;
  return Math.min(duration, offset + (ctx.currentTime - startCtxTime));
}

function effectiveGain(track, ignoreBypass = false) {
  if (bypassOriginal && !ignoreBypass) return 1.0;
  const anySolo = state.some(s => s.solo);
  if (track.muted) return 0;
  if (anySolo && !track.solo) return 0;
  return track.gain;
}

function updateGains() {
  if (!ctx) return;
  const now = ctx.currentTime;
  for (const t of state) {
    if (t.gainNode) t.gainNode.gain.setTargetAtTime(effectiveGain(t), now, 0.015);
  }
}

function computePeaks(buffer, bins) {
  const ch0 = buffer.getChannelData(0);
  const ch1 = buffer.numberOfChannels > 1 ? buffer.getChannelData(1) : ch0;
  const step = Math.max(1, Math.floor(ch0.length / bins));
  const peaks = new Float32Array(bins);
  for (let i = 0; i < bins; i++) {
    let max = 0;
    const start = i * step;
    const end = Math.min(ch0.length, start + step);
    for (let j = start; j < end; j += 4) {
      const v = Math.max(Math.abs(ch0[j]), Math.abs(ch1[j]));
      if (v > max) max = v;
    }
    peaks[i] = max;
  }
  return peaks;
}

function drawTrack(t, posRatio) {
  const canvas = t.canvas;
  if (!canvas) return;
  const dpr = window.devicePixelRatio || 1;
  const w = Math.max(120, canvas.clientWidth);
  const h = Math.max(40, canvas.clientHeight);
  if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
  }
  const g = canvas.getContext('2d');
  g.save();
  g.scale(dpr, dpr);
  g.clearRect(0, 0, w, h);
  const active = effectiveGain(t) > 0;
  if (t.peaks) {
    const mid = h / 2;
    const n = t.peaks.length;
    const barW = w / n;
    for (let i = 0; i < n; i++) {
      const amp = Math.max(1, t.peaks[i] * (h * 0.44));
      const x = i * barW;
      const played = (i / n) <= posRatio;
      g.fillStyle = !active ? 'rgba(130,145,140,0.28)' : played ? t.color : t.color + '66';
      g.fillRect(x, mid - amp, Math.max(1, barW - 0.6), amp * 2);
    }
  }
  const px = Math.max(0, Math.min(w - 1, posRatio * w));
  g.fillStyle = '#E5484D';
  g.fillRect(px, 0, 2, h);
  g.restore();
}

function drawAll() {
  const pos = currentPos();
  const ratio = duration > 0 ? pos / duration : 0;
  timeEl.textContent = fmt(pos) + ' / ' + fmt(duration);
  for (const t of state) drawTrack(t, ratio);
  return pos;
}

function tick() {
  rafId = 0;
  if (!playing) return;
  const pos = drawAll();
  if (pos >= duration) {
    stopPlayback(0);
    return;
  }
  rafId = requestAnimationFrame(tick);
}

function stopSources() {
  if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
  for (const t of state) {
    if (t.source) {
      try { t.source.stop(); } catch {}
      try { t.source.disconnect(); } catch {}
      t.source = null;
    }
    if (t.gainNode) {
      try { t.gainNode.disconnect(); } catch {}
      t.gainNode = null;
    }
  }
}

function startPlayback(fromSec) {
  if (!ctx || duration <= 0) return;
  if (ctx.state === 'suspended') ctx.resume();
  stopSources();
  offset = Math.max(0, Math.min(duration - 0.01, fromSec));
  startCtxTime = ctx.currentTime;
  for (const t of state) {
    if (!t.buffer || offset >= t.buffer.duration) continue;
    const src = ctx.createBufferSource();
    src.buffer = t.buffer;
    const gain = ctx.createGain();
    gain.gain.value = effectiveGain(t);
    src.connect(gain);
    gain.connect(ctx.destination);
    src.start(0, offset);
    t.source = src;
    t.gainNode = gain;
  }
  playing = true;
  playBtn.textContent = PAUSE_LABEL;
  tick();
}

function pausePlayback() {
  offset = currentPos();
  playing = false;
  stopSources();
  playBtn.textContent = PLAY_LABEL;
  drawAll();
}

function stopPlayback(pos = 0) {
  playing = false;
  offset = pos;
  stopSources();
  playBtn.textContent = PLAY_LABEL;
  drawAll();
}

function encodePcm16Wav(audioBuffer) {
  const channels = Math.min(2, audioBuffer.numberOfChannels);
  const sampleRate = audioBuffer.sampleRate;
  const frames = audioBuffer.length;
  const chData = [];
  let peak = 0;
  for (let c = 0; c < channels; c++) {
    const d = audioBuffer.getChannelData(c);
    chData.push(d);
    for (let i = 0; i < frames; i++) {
      const a = Math.abs(d[i]);
      if (a > peak) peak = a;
    }
  }
  // Gentle peak limiter ceiling so boosted mixes never clip on export.
  const norm = peak > 0.99 ? 0.99 / peak : 1.0;
  const dataBytes = frames * channels * 2;
  const buf = new ArrayBuffer(44 + dataBytes);
  const view = new DataView(buf);
  const writeStr = (off, str) => { for (let i = 0; i < str.length; i++) view.setUint8(off + i, str.charCodeAt(i)); };
  writeStr(0, 'RIFF');
  view.setUint32(4, 36 + dataBytes, true);
  writeStr(8, 'WAVE');
  writeStr(12, 'fmt ');
  view.setUint32(16, 16, true);
  view.setUint16(20, 1, true);
  view.setUint16(22, channels, true);
  view.setUint32(24, sampleRate, true);
  view.setUint32(28, sampleRate * channels * 2, true);
  view.setUint16(32, channels * 2, true);
  view.setUint16(34, 16, true);
  writeStr(36, 'data');
  view.setUint32(40, dataBytes, true);
  let pos = 44;
  for (let i = 0; i < frames; i++) {
    for (let c = 0; c < channels; c++) {
      const s = Math.max(-1, Math.min(1, chData[c][i] * norm));
      view.setInt16(pos, s < 0 ? s * 32768 : s * 32767, true);
      pos += 2;
    }
  }
  return buf;
}

function bytesToBase64(bytes) {
  let binary = '';
  const step = 0x8000;
  for (let i = 0; i < bytes.length; i += step) {
    binary += String.fromCharCode.apply(null, bytes.subarray(i, i + step));
  }
  return btoa(binary);
}

function hasHostExportBridge() {
  return !!(
    (window.chrome && window.chrome.webview && typeof window.chrome.webview.postMessage === 'function')
    || typeof window.invokeCSharpAction === 'function'
  );
}

function postHostMessage(payload) {
  const json = JSON.stringify(payload);
  if (window.chrome && window.chrome.webview && typeof window.chrome.webview.postMessage === 'function') {
    window.chrome.webview.postMessage(json);
    return true;
  }
  if (typeof window.invokeCSharpAction === 'function') {
    window.invokeCSharpAction(json);
    return true;
  }
  return false;
}

let activeExport = null;

window.__auroraExportAck = function(id, nextIndex) {
  if (!activeExport || activeExport.id !== id) return;
  if (nextIndex >= activeExport.totalChunks) {
    postHostMessage({ kind: 'export-mix-commit', id });
    return;
  }
  const start = nextIndex * activeExport.chunkSize;
  const end = Math.min(activeExport.bytes.length, start + activeExport.chunkSize);
  const b64 = bytesToBase64(activeExport.bytes.subarray(start, end));
  postHostMessage({ kind: 'export-mix-chunk', id, index: nextIndex, data: b64 });
};

window.__auroraExportResult = function(id, outcome, detail) {
  if (!activeExport || activeExport.id !== id) return;
  activeExport = null;
  exportBtn.disabled = false;
  if (outcome === 'saved') {
    statusEl.textContent = detail ? (EXPORTED_LABEL + ' ' + detail) : EXPORTED_LABEL;
  } else if (outcome === 'canceled') {
    statusEl.textContent = CANCELED_LABEL;
  } else {
    statusEl.textContent = EXPORT_FAIL_LABEL + (detail || '');
  }
};

async function exportMixWav() {
  if (!OfflineCtx || duration <= 0 || activeExport) return;
  const loaded = state.filter(t => t.buffer);
  if (loaded.length === 0) return;
  const audible = loaded.filter(t => effectiveGain(t, true) > 0);
  if (audible.length === 0) {
    statusEl.textContent = MUTED_EXPORT_LABEL;
    return;
  }
  const sampleRate = loaded[0].buffer.sampleRate || 44100;
  const totalFrames = Math.max(1, Math.ceil(duration * sampleRate));
  const estimatedBytes = 44 + totalFrames * 2 * 2;
  if (hasHostExportBridge() && estimatedBytes > MAX_EXPORT_BYTES) {
    statusEl.textContent = TOO_LARGE_LABEL;
    return;
  }
  exportBtn.disabled = true;
  statusEl.textContent = RENDERING_LABEL;
  let handedToHost = false;
  try {
    const offline = new OfflineCtx(2, totalFrames, sampleRate);
    for (const t of audible) {
      const gVal = effectiveGain(t, true);
      const src = offline.createBufferSource();
      src.buffer = t.buffer;
      const g = offline.createGain();
      g.gain.value = gVal;
      src.connect(g);
      g.connect(offline.destination);
      src.start(0);
    }
    const rendered = await offline.startRendering();
    const wavBuf = encodePcm16Wav(rendered);
    const filename = FILE_BASE + '-stem-mix.wav';
    if (hasHostExportBridge()) {
      const bytes = new Uint8Array(wavBuf);
      if (bytes.length > MAX_EXPORT_BYTES) {
        statusEl.textContent = TOO_LARGE_LABEL;
        return;
      }
      const chunkSize = 384 * 1024;
      const totalChunks = Math.ceil(bytes.length / chunkSize);
      const id = 'mix-' + Date.now().toString(36) + '-' + Math.random().toString(36).slice(2, 8);
      activeExport = { id, bytes, chunkSize, totalChunks };
      postHostMessage({ kind: 'export-mix-begin', id, filename, totalBytes: bytes.length, totalChunks });
      handedToHost = true;
      return;
    }
    const blob = new Blob([wavBuf], { type: 'audio/wav' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    statusEl.textContent = EXPORTED_LABEL;
  } catch (err) {
    activeExport = null;
    statusEl.textContent = EXPORT_FAIL_LABEL + String(err);
  } finally {
    if (!handedToHost) exportBtn.disabled = false;
  }
}

for (const t of state) {
  const row = document.createElement('div');
  row.className = 'track';
  const meta = document.createElement('div');
  meta.className = 'meta';
  const name = document.createElement('div');
  name.className = 'name';
  name.textContent = t.name;
  name.title = t.name;
  const ctrl = document.createElement('div');
  ctrl.className = 'ctrl';
  const muteBtn = document.createElement('button');
  muteBtn.className = 'pill mute';
  muteBtn.textContent = 'M';
  const soloBtn = document.createElement('button');
  soloBtn.className = 'pill solo';
  soloBtn.textContent = 'S';
  const slider = document.createElement('input');
  slider.type = 'range'; slider.min = '0'; slider.max = '1.5'; slider.step = '0.05'; slider.value = '1';
  const dbEl = document.createElement('span');
  dbEl.className = 'db';
  dbEl.textContent = fmtDb(1.0);
  muteBtn.onclick = () => { t.muted = !t.muted; muteBtn.classList.toggle('on', t.muted); updateGains(); drawAll(); };
  soloBtn.onclick = () => { t.solo = !t.solo; soloBtn.classList.toggle('on', t.solo); updateGains(); drawAll(); };
  slider.oninput = () => { t.gain = parseFloat(slider.value); dbEl.textContent = fmtDb(t.gain); updateGains(); drawAll(); };
  ctrl.append(muteBtn, soloBtn, slider, dbEl);
  meta.append(name, ctrl);
  const wrap = document.createElement('div');
  wrap.className = 'wave-wrap';
  const canvas = document.createElement('canvas');
  wrap.append(canvas);
  wrap.onclick = (ev) => {
    if (duration <= 0) return;
    const rect = wrap.getBoundingClientRect();
    const target = Math.max(0, Math.min(1, (ev.clientX - rect.left) / rect.width)) * duration;
    if (playing) startPlayback(target); else { offset = target; drawAll(); }
  };
  row.append(meta, wrap);
  tracksEl.append(row);
  t.canvas = canvas; t.muteBtn = muteBtn; t.soloBtn = soloBtn; t.slider = slider; t.dbEl = dbEl;
}

playBtn.onclick = () => { if (playing) pausePlayback(); else startPlayback(offset); };
stopBtn.onclick = () => stopPlayback(0);
abBtn.onclick = () => { bypassOriginal = !bypassOriginal; abBtn.classList.toggle('active', bypassOriginal); updateGains(); drawAll(); };
exportBtn.onclick = () => exportMixWav();
resetBtn.onclick = () => {
  bypassOriginal = false;
  abBtn.classList.remove('active');
  for (const t of state) {
    t.muted = false; t.solo = false; t.gain = 1.0;
    t.muteBtn.classList.remove('on'); t.soloBtn.classList.remove('on'); t.slider.value = '1'; t.dbEl.textContent = fmtDb(1.0);
  }
  updateGains(); drawAll();
};
window.addEventListener('keydown', (e) => {
  if (e.code === 'Space' && !playBtn.disabled) { e.preventDefault(); playBtn.click(); }
  else if (e.code === 'KeyA' && !abBtn.disabled && !e.ctrlKey && !e.metaKey) { e.preventDefault(); abBtn.click(); }
});
window.addEventListener('resize', () => drawAll());

async function init() {
  try {
    ctx = new AudioCtx();
    const results = await Promise.allSettled(state.map(async (t) => {
      const resp = await fetch(t.url);
      if (!resp.ok) throw new Error('HTTP ' + resp.status);
      const arr = await resp.arrayBuffer();
      t.buffer = await ctx.decodeAudioData(arr);
      t.peaks = computePeaks(t.buffer, 240);
      if (t.buffer.duration > duration) duration = t.buffer.duration;
    }));
    const loaded = results.filter(r => r.status === 'fulfilled').length;
    if (loaded === 0) throw new Error(results[0]?.reason || 'No decodable tracks');
    playBtn.disabled = false; stopBtn.disabled = false; abBtn.disabled = false; resetBtn.disabled = false; exportBtn.disabled = !OfflineCtx;
    statusEl.textContent = loaded < state.length ? `${READY_LABEL} (${loaded}/${state.length})` : READY_LABEL;
    drawAll();
  } catch (err) {
    statusEl.textContent = String(err);
  }
}
init();
</script>
</body>
</html>
""";
    }
}
