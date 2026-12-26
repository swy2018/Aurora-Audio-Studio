using System.Net;
using System.Text.Json;

namespace AuroraAudioStudio.Services;

public sealed record StemTrack(string Name, Uri AudioUri);

public static class StemMixerHtml
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase) { ".wav", ".mp3", ".flac", ".m4a", ".ogg" };

    public static IReadOnlyList<string> DiscoverSiblingStems(string audioPath)
    {
        if (string.IsNullOrWhiteSpace(audioPath)) return [];
        var full = Path.GetFullPath(audioPath);
        var directory = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return [];
        var files = Directory.EnumerateFiles(directory)
            .Where(path => AudioExtensions.Contains(Path.GetExtension(path)))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
        return FilterPlaybackStems(files);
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
        var readyLabel = isEn ? "Click any waveform to seek · Space to play/pause" : isJa ? "波形クリックでシーク · Spaceで再生/一時停止" : isTw ? "點擊任意波形跳轉 · 空白鍵播放/暫停" : "点击任意波形跳转 · 空格键播放/暂停";
        var resetLabel = isEn ? "Reset Mix" : isJa ? "ミックス初期化" : isTw ? "重置混音" : "重置混音";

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

        return $$"""
<!doctype html>
<html lang="{{(isEn ? "en" : isJa ? "ja" : isTw ? "zh-TW" : "zh-CN")}}">
<head>
<meta charset="utf-8">
<title>{{WebUtility.HtmlEncode(title)}}</title>
<style>
  * { box-sizing: border-box; }
  body { margin: 0; padding: 14px; background: {{bg}}; color: {{ink}}; font: 13px/1.4 system-ui, -apple-system, "Segoe UI", sans-serif; user-select: none; }
  .bar { display: flex; align-items: center; gap: 10px; padding: 10px 14px; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; margin-bottom: 12px; flex-wrap: wrap; }
  .title { font-weight: 600; font-size: 14px; margin-right: auto; }
  button { border: 1px solid {{border}}; background: {{surface}}; color: {{ink}}; border-radius: 8px; padding: 6px 12px; cursor: pointer; font: 600 12px inherit; transition: transform 150ms cubic-bezier(0.23,1,0.32,1), background 160ms ease, border-color 160ms ease; }
  button:active:not(:disabled) { transform: scale(0.97); }
  @media (prefers-reduced-motion: reduce) { button { transition: none; } button:active:not(:disabled) { transform: none; } }
  button:hover:not(:disabled) { border-color: {{accent}}; }
  button:disabled { opacity: .45; cursor: not-allowed; }
  button.primary { background: {{accent}}; color: {{onAccent}}; border-color: {{accent}}; }
  .time { font-variant-numeric: tabular-nums; font-weight: 600; color: {{muted}}; min-width: 112px; text-align: right; }
  .status { font-size: 12px; color: {{muted}}; margin-bottom: 10px; }
  .tracks { display: flex; flex-direction: column; gap: 8px; }
  .track { display: grid; grid-template-columns: 185px 1fr; gap: 12px; align-items: center; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; padding: 10px 12px; }
  .meta { display: flex; flex-direction: column; gap: 6px; }
  .name { font-weight: 600; font-size: 13px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .ctrl { display: flex; align-items: center; gap: 6px; }
  .pill { padding: 3px 8px; font-size: 11px; min-width: 28px; }
  .pill.mute.on { background: #8A4B06; color: #fff; border-color: #8A4B06; }
  .pill.solo.on { background: {{accent}}; color: {{onAccent}}; border-color: {{accent}}; }
  input[type=range] { width: 88px; accent-color: {{accent}}; }
  .wave-wrap { position: relative; height: 58px; cursor: pointer; border-radius: 6px; overflow: hidden; background: {{bg}}; }
  canvas { width: 100%; height: 100%; display: block; }
</style>
</head>
<body>
  <div class="bar">
    <div class="title">{{WebUtility.HtmlEncode(title)}}</div>
    <button id="playBtn" class="primary" disabled>{{WebUtility.HtmlEncode(playLabel)}}</button>
    <button id="stopBtn" disabled>{{WebUtility.HtmlEncode(stopLabel)}}</button>
    <button id="resetBtn" disabled>{{WebUtility.HtmlEncode(resetLabel)}}</button>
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

const AudioCtx = window.AudioContext || window.webkitAudioContext;
let ctx = null;
let duration = 0;
let playing = false;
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
  slider: null
}));

const playBtn = document.getElementById('playBtn');
const stopBtn = document.getElementById('stopBtn');
const resetBtn = document.getElementById('resetBtn');
const timeEl = document.getElementById('time');
const statusEl = document.getElementById('status');
const tracksEl = document.getElementById('tracks');

function fmt(sec) {
  const s = Math.max(0, sec);
  const m = Math.floor(s / 60);
  const r = (s % 60).toFixed(1).padStart(4, '0');
  return String(m).padStart(2, '0') + ':' + r;
}

function currentPos() {
  if (!playing || !ctx) return offset;
  return Math.min(duration, offset + (ctx.currentTime - startCtxTime));
}

function effectiveGain(track) {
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
  muteBtn.onclick = () => { t.muted = !t.muted; muteBtn.classList.toggle('on', t.muted); updateGains(); drawAll(); };
  soloBtn.onclick = () => { t.solo = !t.solo; soloBtn.classList.toggle('on', t.solo); updateGains(); drawAll(); };
  slider.oninput = () => { t.gain = parseFloat(slider.value); updateGains(); };
  ctrl.append(muteBtn, soloBtn, slider);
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
  t.canvas = canvas; t.muteBtn = muteBtn; t.soloBtn = soloBtn; t.slider = slider;
}

playBtn.onclick = () => { if (playing) pausePlayback(); else startPlayback(offset); };
stopBtn.onclick = () => stopPlayback(0);
resetBtn.onclick = () => {
  for (const t of state) {
    t.muted = false; t.solo = false; t.gain = 1.0;
    t.muteBtn.classList.remove('on'); t.soloBtn.classList.remove('on'); t.slider.value = '1';
  }
  updateGains(); drawAll();
};
window.addEventListener('keydown', (e) => {
  if (e.code === 'Space' && !playBtn.disabled) { e.preventDefault(); playBtn.click(); }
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
    playBtn.disabled = false; stopBtn.disabled = false; resetBtn.disabled = false;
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
