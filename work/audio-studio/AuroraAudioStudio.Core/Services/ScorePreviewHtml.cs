using System.Net;
using System.Text.Json;

namespace AuroraAudioStudio.Services;

public static class ScorePreviewHtml
{
    public static string Render(ScoreArrangement arrangement, Uri? reviewAudioUri, bool darkTheme, string language)
    {
        var isEn = language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var isJa = language.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
        var isTw = language.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) || language.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase);
        var title = isEn ? "Interactive Score & Piano-Roll Preview" : isJa ? "スコア・ピアノロールプレビュー" : isTw ? "互動式樂譜與鋼琴捲簾預覽" : "交互式乐谱与钢琴卷帘预览";
        var playLabel = isEn ? "Audition" : isJa ? "試聴" : isTw ? "試聽" : "试听";
        var pauseLabel = isEn ? "Pause" : isJa ? "一時停止" : isTw ? "暫停" : "暂停";
        var zoomLabel = isEn ? "Zoom" : isJa ? "拡大" : isTw ? "縮放" : "缩放";
        var fullRangeLabel = isEn ? "Full 0–127" : isJa ? "全音域 0–127" : isTw ? "全音域 0–127" : "全音域 0–127";
        var loopLabel = isEn ? "Loop A-B" : isJa ? "A-B ループ" : isTw ? "循環 A-B" : "循环 A-B";
        var clearLoopLabel = isEn ? "Clear Loop" : isJa ? "ループ解除" : isTw ? "清除循環" : "清除循环";
        var sourceAudioLabel = isEn ? "Source: Review WAV" : isJa ? "音源: 確認音声" : isTw ? "音源：校對音訊" : "音源：校对音频";
        var sourceSynthLabel = isEn ? "Source: Built-in Synth" : isJa ? "音源: 内蔵シンセ" : isTw ? "音源：內建合成音" : "音源：内置合成音";
        var outOfRangeLabel = isEn ? "Out-of-range highlight" : isJa ? "音域外ハイライト" : isTw ? "超音域高亮" : "超音域高亮";
        var seekHintLabel = isEn ? "Click roll to seek · Drag top measure ruler to loop · Space to play" : isJa ? "クリックでシーク · 上部小節バーをドラッグでループ · Spaceで再生" : isTw ? "點擊捲簾跳轉 · 拖曳頂部小節尺設定循環 · 空白鍵播放" : "点击卷帘跳转 · 拖拽顶部小节尺设循环 · 空格键播放";

        var bg = darkTheme ? "#0F1614" : "#F7FAF8";
        var surface = darkTheme ? "#1B2723" : "#FFFFFF";
        var border = darkTheme ? "#2A3B35" : "#D5E1DA";
        var ink = darkTheme ? "#EDF6F2" : "#131E1A";
        var muted = darkTheme ? "#93A9A0" : "#50635A";
        var accent = darkTheme ? "#4CC9A1" : "#145B47";
        var onAccent = darkTheme ? "#0D201A" : "#FFFFFF";
        var loopFill = darkTheme ? "rgba(76, 201, 161, 0.14)" : "rgba(20, 91, 71, 0.11)";
        var paletteJson = darkTheme
            ? "['#4CC9A1', '#7ADCB9', '#7AA2F7', '#F0B058', '#68D0E8', '#A5C4B7']"
            : "['#145B47', '#2D7D65', '#4F6CD8', '#8A4B06', '#2D8CA8', '#526B62']";

        var bpm = arrangement.Options.Tempo ?? (arrangement.Tempos.Count > 0 ? 60_000_000d / Math.Max(1, arrangement.Tempos[0].Microseconds) : 120d);
        var measureTicks = Math.Max(1, arrangement.Options.Beats * (MidiScore.Division * 4 / Math.Max(1, arrangement.Options.BeatType)));
        var maxTick = arrangement.Parts.SelectMany(p => p.Notes).Select(n => n.End).DefaultIfEmpty(measureTicks * 4).Max();
        var tempos = arrangement.Tempos.Count > 0 ? arrangement.Tempos : [new ScoreTempo(0, (int)Math.Round(60_000_000d / Math.Max(20d, bpm)))];
        var totalSeconds = MidiScore.ToSeconds((double)maxTick / MidiScore.Division, tempos);

        var data = new
        {
            division = MidiScore.Division,
            beats = arrangement.Options.Beats,
            beatType = arrangement.Options.BeatType,
            measureTicks,
            maxTick,
            bpm = Math.Round(bpm, 1),
            totalSeconds,
            audioUrl = reviewAudioUri?.AbsoluteUri,
            tempos = tempos.Select(t => new { tick = t.Beat * MidiScore.Division, us = Math.Max(1, t.Microseconds) }).ToArray(),
            parts = arrangement.Parts.Select(p => new
            {
                name = p.Name,
                low = p.Instrument.Low,
                high = p.Instrument.High,
                percussion = p.Instrument.Percussion,
                notes = p.Notes.Select(n => new[] { n.Start, n.End, n.Pitch, n.Velocity }).ToArray()
            }).ToArray()
        };

        var payload = JsonSerializer.Serialize(data).Replace("</", "<\\/", StringComparison.Ordinal);

        return $$"""
<!doctype html>
<html lang="{{(isEn ? "en" : isJa ? "ja" : isTw ? "zh-TW" : "zh-CN")}}">
<head>
<meta charset="utf-8">
<title>{{WebUtility.HtmlEncode(title)}}</title>
<style>
  * { box-sizing: border-box; }
  body { margin: 0; padding: 12px; background: {{bg}}; color: {{ink}}; font: 12px/1.4 system-ui, -apple-system, "Segoe UI", sans-serif; user-select: none; }
  .bar { display: flex; align-items: center; gap: 8px; padding: 8px 12px; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; margin-bottom: 10px; flex-wrap: wrap; }
  .title { font-weight: 600; font-size: 13px; margin-right: auto; }
  button { border: 1px solid {{border}}; background: {{surface}}; color: {{ink}}; border-radius: 7px; padding: 5px 10px; cursor: pointer; font: 600 12px inherit; transition: transform 150ms cubic-bezier(0.23,1,0.32,1), background 160ms ease, border-color 160ms ease; }
  button:active { transform: scale(0.97); }
  @media (prefers-reduced-motion: reduce) { button { transition: none; } button:active { transform: none; } }
  button.primary, button.active { background: {{accent}}; color: {{onAccent}}; border-color: {{accent}}; }
  .parts { display: flex; gap: 6px; flex-wrap: wrap; margin-bottom: 8px; }
  .chip { display: inline-flex; align-items: center; gap: 5px; padding: 3px 9px; border-radius: 99px; border: 1px solid {{border}}; background: {{surface}}; cursor: pointer; font-size: 11px; }
  .chip.off { opacity: .45; }
  .dot { width: 8px; height: 8px; border-radius: 50%; }
  .viewport { overflow-x: auto; overflow-y: hidden; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; height: 320px; position: relative; cursor: crosshair; }
  .spacer { height: 100%; position: relative; }
  canvas { position: sticky; left: 0; top: 0; display: block; height: 100%; }
  .meta { color: {{muted}}; font-size: 11px; margin-top: 6px; display: flex; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
  .clock { font-variant-numeric: tabular-nums; font-weight: 600; }
</style>
</head>
<body>
  <div class="bar">
    <div class="title">{{WebUtility.HtmlEncode(title)}} · {{arrangement.Options.Beats}}/{{arrangement.Options.BeatType}} · {{Math.Round(bpm, 1)}} BPM</div>
    <button id="playBtn" class="primary">{{WebUtility.HtmlEncode(playLabel)}}</button>
    <button id="sourceBtn" style="display:none">{{WebUtility.HtmlEncode(sourceAudioLabel)}}</button>
    <button id="rangeBtn">{{WebUtility.HtmlEncode(fullRangeLabel)}}</button>
    <button id="loopBtn">{{WebUtility.HtmlEncode(loopLabel)}}</button>
    <button id="clearLoopBtn" style="display:none">{{WebUtility.HtmlEncode(clearLoopLabel)}}</button>
    <label>{{WebUtility.HtmlEncode(zoomLabel)}} <input id="zoom" type="range" min="1" max="4" step="0.5" value="1.5"></label>
  </div>
  <div id="parts" class="parts"></div>
  <div id="viewport" class="viewport"><div id="spacer" class="spacer"><canvas id="roll"></canvas></div></div>
  <div class="meta">
    <span>{{WebUtility.HtmlEncode(outOfRangeLabel)}}: <strong style="color:#E5484D">■</strong> · {{WebUtility.HtmlEncode(seekHintLabel)}}</span>
    <span id="clock" class="clock">00:00.0</span>
  </div>
  <audio id="audio" preload="metadata"></audio>
<script>
const DATA = {{payload}};
const COLORS = {{paletteJson}};
const PLAY_LABEL = {{JsonSerializer.Serialize(playLabel)}};
const PAUSE_LABEL = {{JsonSerializer.Serialize(pauseLabel)}};
const SOURCE_AUDIO_LABEL = {{JsonSerializer.Serialize(sourceAudioLabel)}};
const SOURCE_SYNTH_LABEL = {{JsonSerializer.Serialize(sourceSynthLabel)}};
const enabled = DATA.parts.map(() => true);
const canvas = document.getElementById('roll');
const spacer = document.getElementById('spacer');
const viewport = document.getElementById('viewport');
const zoomEl = document.getElementById('zoom');
const playBtn = document.getElementById('playBtn');
const sourceBtn = document.getElementById('sourceBtn');
const rangeBtn = document.getElementById('rangeBtn');
const loopBtn = document.getElementById('loopBtn');
const clearLoopBtn = document.getElementById('clearLoopBtn');
const clockEl = document.getElementById('clock');
const audioEl = document.getElementById('audio');
const partsEl = document.getElementById('parts');

let autoMinPitch = 127, autoMaxPitch = 0;
for (const p of DATA.parts) {
  for (const n of p.notes) {
    if (n[2] < autoMinPitch) autoMinPitch = n[2];
    if (n[2] > autoMaxPitch) autoMaxPitch = n[2];
  }
}
if (autoMinPitch > autoMaxPitch) { autoMinPitch = 48; autoMaxPitch = 72; }
autoMinPitch = Math.max(0, autoMinPitch - 3);
autoMaxPitch = Math.min(127, autoMaxPitch + 3);

let fullRange = false;
let useSynth = !DATA.audioUrl;
let loopEnabled = false;
let loopStartTick = 0;
let loopEndTick = 0;

function activePitchBounds() {
  return fullRange ? [0, 127] : [autoMinPitch, autoMaxPitch];
}

// Precompute piecewise tempo segments for accurate multi-tempo tick <-> seconds mapping.
const segments = [];
{
  const list = (DATA.tempos && DATA.tempos.length > 0 ? DATA.tempos : [{ tick: 0, us: 500000 }]).slice().sort((a, b) => a.tick - b.tick);
  let curSec = 0;
  for (let i = 0; i < list.length; i++) {
    const startTick = list[i].tick;
    const endTick = i + 1 < list.length ? list[i + 1].tick : Infinity;
    const secPerTick = (list[i].us / 1_000_000) / DATA.division;
    const endSec = isFinite(endTick) ? curSec + (endTick - startTick) * secPerTick : Infinity;
    segments.push({ startTick, endTick, startSec: curSec, endSec, secPerTick });
    curSec = endSec;
  }
}

function tickToSec(tick) {
  for (let i = segments.length - 1; i >= 0; i--) {
    const s = segments[i];
    if (tick >= s.startTick) return s.startSec + (tick - s.startTick) * s.secPerTick;
  }
  return 0;
}

function secToTick(sec) {
  if (sec <= 0) return 0;
  for (let i = segments.length - 1; i >= 0; i--) {
    const s = segments[i];
    if (sec >= s.startSec) return Math.min(DATA.maxTick, s.startTick + (sec - s.startSec) / s.secPerTick);
  }
  return 0;
}

DATA.parts.forEach((p, idx) => {
  const chip = document.createElement('span');
  chip.className = 'chip';
  const dot = document.createElement('span');
  dot.className = 'dot';
  dot.style.background = COLORS[idx % COLORS.length];
  chip.append(dot, document.createTextNode(p.name));
  chip.onclick = () => {
    enabled[idx] = !enabled[idx];
    chip.classList.toggle('off', !enabled[idx]);
    invalidateStaticLayer();
    if (playing && (useSynth || !DATA.audioUrl)) startSynthAt(currentSec);
    draw(currentSec);
  };
  partsEl.append(chip);
});

let currentSec = 0;
let playing = false;
let rafId = 0;
let synthCtx = null;
let synthStartWall = 0;
let synthStartOffset = 0;
let synthWindowCursor = 0;
let synthActiveNodes = [];

if (DATA.audioUrl) {
  audioEl.src = DATA.audioUrl;
  sourceBtn.style.display = '';
  audioEl.onerror = () => {
    if (!useSynth && playing) {
      useSynth = true;
      sourceBtn.textContent = SOURCE_SYNTH_LABEL;
      sourceBtn.classList.add('active');
      startSynthAt(currentSec);
    }
  };
  audioEl.onended = () => {
    if (loopEnabled && loopEndTick > loopStartTick) {
      seekTo(tickToSec(loopStartTick), true);
      return;
    }
    playing = false; currentSec = 0; if (rafId) { cancelAnimationFrame(rafId); rafId = 0; } playBtn.textContent = PLAY_LABEL; draw(0);
  };
}

function fmt(s) {
  const safe = Math.max(0, s);
  const m = Math.floor(safe / 60);
  return String(m).padStart(2, '0') + ':' + (safe % 60).toFixed(1).padStart(4, '0');
}

function stopSynth() {
  for (const node of synthActiveNodes) {
    try { node.stop(); } catch {}
    try { node.disconnect(); } catch {}
  }
  synthActiveNodes = [];
}

function startSynthAt(sec) {
  const AudioCtx = window.AudioContext || window.webkitAudioContext;
  if (!synthCtx && AudioCtx) synthCtx = new AudioCtx();
  if (synthCtx && synthCtx.state === 'suspended') synthCtx.resume();
  stopSynth();
  synthStartOffset = sec;
  synthStartWall = performance.now();
  synthWindowCursor = sec;
  const maxEnd = loopEnabled && loopEndTick > loopStartTick ? tickToSec(loopEndTick) : DATA.totalSeconds + 0.1;
  const initialEnd = Math.min(maxEnd, sec + 1.5);
  scheduleSynthWindow(sec, initialEnd, true);
  synthWindowCursor = initialEnd;
}

function scheduleSynthWindow(fromSec, toSec, includeActive = false) {
  if (!synthCtx || toSec <= fromSec) return;
  const now = synthCtx.currentTime;
  for (let pIdx = 0; pIdx < DATA.parts.length; pIdx++) {
    if (!enabled[pIdx]) continue;
    const part = DATA.parts[pIdx];
    for (const n of part.notes) {
      const nStart = tickToSec(n[0]);
      const realEnd = part.percussion ? nStart + 0.08 : Math.max(nStart + 0.05, tickToSec(n[1]));
      const isOngoing = includeActive && nStart < fromSec && realEnd > fromSec;
      if (!isOngoing && (nStart < fromSec || nStart >= toSec)) continue;
      const startAt = isOngoing ? now : now + Math.max(0, nStart - currentSec);
      const dur = Math.max(0.04, Math.min(8.0, isOngoing ? (realEnd - currentSec) : (realEnd - nStart)));
      const osc = synthCtx.createOscillator();
      const gain = synthCtx.createGain();
      const vel = Math.max(0.04, Math.min(0.18, ((n[3] || 80) / 127) * 0.14));
      osc.type = part.percussion ? 'square' : 'triangle';
      osc.frequency.value = part.percussion ? 140 + (n[2] % 12) * 28 : 440 * Math.pow(2, (n[2] - 69) / 12);
      gain.gain.setValueAtTime(0.0001, startAt);
      gain.gain.linearRampToValueAtTime(vel, startAt + 0.01);
      gain.gain.exponentialRampToValueAtTime(0.0001, startAt + (part.percussion ? Math.min(0.08, dur) : dur));
      osc.connect(gain);
      gain.connect(synthCtx.destination);
      osc.start(startAt);
      osc.stop(startAt + (part.percussion ? Math.min(0.09, dur) : dur) + 0.02);
      synthActiveNodes.push(osc);
      osc.onended = () => { const i = synthActiveNodes.indexOf(osc); if (i >= 0) synthActiveNodes.splice(i, 1); };
    }
  }
}

// Layered offscreen cache for static piano-roll grid & notes so 60fps playhead draws stay instant.
const staticLayer = document.createElement('canvas');
let staticKey = '';
let cachedW = 0, cachedH = 0, cachedDpr = 0;

function invalidateStaticLayer() { staticKey = ''; }

function layoutMetrics() {
  const zoom = parseFloat(zoomEl.value);
  const pxPerTick = 0.08 * zoom;
  const labelW = 40;
  const viewW = Math.max(320, viewport.clientWidth);
  const contentW = Math.max(viewW, Math.ceil(labelW + DATA.maxTick * pxPerTick + 40));
  const h = Math.max(260, viewport.clientHeight);
  const dpr = window.devicePixelRatio || 1;
  return { zoom, pxPerTick, labelW, viewW, contentW, h, dpr, scrollX: viewport.scrollLeft };
}

function renderStaticLayer(m) {
  const [minPitch, maxPitch] = activePitchBounds();
  const key = `${m.viewW}|${m.h}|${m.dpr}|${m.zoom}|${Math.round(m.scrollX)}|${minPitch}|${maxPitch}|${enabled.join('')}`;
  if (staticKey === key) return;
  staticKey = key;
  staticLayer.width = Math.round(m.viewW * m.dpr);
  staticLayer.height = Math.round(m.h * m.dpr);
  const g = staticLayer.getContext('2d');
  g.save();
  g.scale(m.dpr, m.dpr);
  g.clearRect(0, 0, m.viewW, m.h);

  const pitchSpan = Math.max(12, maxPitch - minPitch + 1);
  const rowH = (m.h - 24) / pitchSpan;

  for (let p = minPitch; p <= maxPitch; p++) {
    const y = 22 + (maxPitch - p) * rowH;
    const pc = p % 12;
    if (pc === 1 || pc === 3 || pc === 6 || pc === 8 || pc === 10) {
      g.fillStyle = '{{(darkTheme ? "rgba(255,255,255,0.03)" : "rgba(0,0,0,0.03)")}}';
      g.fillRect(m.labelW, y, m.viewW - m.labelW, rowH);
    }
    if (pc === 0) {
      g.strokeStyle = '{{border}}';
      g.beginPath(); g.moveTo(m.labelW, y + rowH); g.lineTo(m.viewW, y + rowH); g.stroke();
    }
  }

  // Ruler header strip
  g.fillStyle = '{{bg}}';
  g.fillRect(m.labelW, 0, m.viewW - m.labelW, 22);
  g.strokeStyle = '{{border}}';
  g.beginPath(); g.moveTo(m.labelW, 22); g.lineTo(m.viewW, 22); g.stroke();

  const minVisTick = Math.max(0, (m.scrollX - m.labelW) / m.pxPerTick);
  const maxVisTick = (m.scrollX + m.viewW - m.labelW) / m.pxPerTick;
  const firstMeasure = Math.max(0, Math.floor(minVisTick / DATA.measureTicks));
  const lastMeasure = Math.min(Math.ceil(DATA.maxTick / DATA.measureTicks) + 1, Math.ceil(maxVisTick / DATA.measureTicks) + 1);
  for (let idx = firstMeasure; idx <= lastMeasure; idx++) {
    const x = m.labelW + idx * DATA.measureTicks * m.pxPerTick - m.scrollX;
    if (x < m.labelW - 2 || x > m.viewW + 2) continue;
    g.strokeStyle = '{{border}}';
    g.beginPath(); g.moveTo(x, 0); g.lineTo(x, m.h); g.stroke();
    g.fillStyle = '{{muted}}';
    g.font = '10px system-ui';
    g.fillText(String(idx + 1), x + 4, 14);
  }

  DATA.parts.forEach((part, idx) => {
    if (!enabled[idx]) return;
    const baseColor = COLORS[idx % COLORS.length];
    for (const n of part.notes) {
      const [start, end, pitch] = n;
      if (end < minVisTick || start > maxVisTick || pitch < minPitch || pitch > maxPitch) continue;
      const x0 = m.labelW + start * m.pxPerTick - m.scrollX;
      const x1 = Math.max(x0 + 3, m.labelW + end * m.pxPerTick - m.scrollX);
      const visX0 = Math.max(m.labelW, x0);
      const visX1 = Math.min(m.viewW, x1);
      if (visX1 <= visX0) continue;
      const y = 22 + (maxPitch - pitch) * rowH;
      const out = !part.percussion && (pitch < part.low || pitch > part.high);
      g.fillStyle = out ? '#E5484D' : baseColor;
      g.fillRect(visX0, y + 0.5, Math.max(1, visX1 - visX0), Math.max(2, rowH - 1));
    }
  });

  // Left pinned pitch gutter
  g.fillStyle = '{{surface}}';
  g.fillRect(0, 0, m.labelW, m.h);
  g.strokeStyle = '{{border}}';
  g.beginPath(); g.moveTo(m.labelW, 0); g.lineTo(m.labelW, m.h); g.stroke();
  g.fillStyle = '{{muted}}';
  g.font = '10px system-ui';
  for (let p = minPitch; p <= maxPitch; p++) {
    if (p % 12 === 0) {
      const y = 22 + (maxPitch - p) * rowH;
      g.fillText('C' + (Math.floor(p / 12) - 1), 6, y + Math.max(9, rowH - 1));
    }
  }
  g.restore();
}

function draw(sec) {
  const m = layoutMetrics();
  spacer.style.width = m.contentW + 'px';
  if (cachedW !== m.viewW || cachedH !== m.h || cachedDpr !== m.dpr) {
    canvas.style.width = m.viewW + 'px';
    canvas.width = Math.round(m.viewW * m.dpr);
    canvas.height = Math.round(m.h * m.dpr);
    cachedW = m.viewW; cachedH = m.h; cachedDpr = m.dpr;
    invalidateStaticLayer();
  }
  renderStaticLayer(m);
  const g = canvas.getContext('2d');
  g.save();
  g.clearRect(0, 0, canvas.width, canvas.height);
  g.drawImage(staticLayer, 0, 0);
  g.scale(m.dpr, m.dpr);

  // Draw loop region overlay (distinct styling when disabled; only draw boundary edges actually in viewport)
  if (loopEndTick > loopStartTick) {
    const rawX0 = m.labelW + loopStartTick * m.pxPerTick - m.scrollX;
    const rawX1 = m.labelW + loopEndTick * m.pxPerTick - m.scrollX;
    const lx0 = Math.max(m.labelW, rawX0);
    const lx1 = Math.min(m.viewW, rawX1);
    if (lx1 > lx0) {
      g.save();
      if (!loopEnabled) g.globalAlpha = 0.35;
      g.fillStyle = '{{loopFill}}';
      g.fillRect(lx0, 0, lx1 - lx0, m.h);
      g.fillStyle = '{{accent}}';
      if (loopEnabled) {
        g.fillRect(lx0, 0, lx1 - lx0, 3);
      } else {
        g.strokeStyle = '{{accent}}';
        g.setLineDash([4, 4]);
        g.beginPath();
        g.moveTo(lx0, 1.5);
        g.lineTo(lx1, 1.5);
        g.stroke();
      }
      if (rawX0 >= m.labelW && rawX0 <= m.viewW) g.fillRect(rawX0, 0, 2, m.h);
      if (rawX1 >= m.labelW && rawX1 <= m.viewW) g.fillRect(rawX1 - 2, 0, 2, m.h);
      g.restore();
    }
  }

  const playTick = secToTick(sec);
  const playX = m.labelW + playTick * m.pxPerTick - m.scrollX;
  if (playX >= m.labelW && playX <= m.viewW) {
    g.fillStyle = '#E5484D';
    g.fillRect(playX, 0, 2, m.h);
  }
  clockEl.textContent = fmt(sec) + ' / ' + fmt(DATA.totalSeconds);
  g.restore();
}

function playAudioElementSafe() {
  try {
    const p = audioEl.play();
    if (p && typeof p.catch === 'function') {
      p.catch(() => {
        if (!playing || useSynth) return;
        useSynth = true;
        sourceBtn.textContent = SOURCE_SYNTH_LABEL;
        sourceBtn.classList.add('active');
        startSynthAt(currentSec);
      });
    }
  } catch {
    stopPlayback();
  }
}

function seekTo(sec, keepPlaying = playing) {
  let clamped = Math.max(0, Math.min(DATA.totalSeconds, sec));
  if (keepPlaying && !draggingLoop && loopEnabled && loopEndTick > loopStartTick) {
    const loopA = tickToSec(loopStartTick);
    const loopB = tickToSec(loopEndTick);
    if (clamped < loopA || clamped >= loopB) clamped = loopA;
  }
  currentSec = clamped;
  if (keepPlaying) {
    if (!useSynth && DATA.audioUrl) {
      audioEl.currentTime = currentSec;
      if (audioEl.paused) playAudioElementSafe();
    } else {
      startSynthAt(currentSec);
    }
  }
  draw(currentSec);
}

function tick() {
  rafId = 0;
  if (!playing) return;
  const loopActive = !draggingLoop && loopEnabled && loopEndTick > loopStartTick;
  const loopA = loopActive ? tickToSec(loopStartTick) : 0;
  const loopB = loopActive ? tickToSec(loopEndTick) : DATA.totalSeconds;
  if (!useSynth && DATA.audioUrl) {
    currentSec = audioEl.currentTime;
    if (loopActive && currentSec >= loopB) {
      audioEl.currentTime = loopA;
      currentSec = loopA;
    }
  } else {
    currentSec = synthStartOffset + (performance.now() - synthStartWall) / 1000;
    if (loopActive && currentSec >= loopB) {
      currentSec = loopA;
      startSynthAt(loopA);
    } else if (currentSec + 0.6 > synthWindowCursor && synthWindowCursor < loopB) {
      const limitEnd = loopActive ? loopB : DATA.totalSeconds + 0.1;
      const nextEnd = Math.min(limitEnd, currentSec + 1.5);
      scheduleSynthWindow(synthWindowCursor, nextEnd);
      synthWindowCursor = nextEnd;
    }
    if (!loopActive && currentSec >= DATA.totalSeconds) {
      playing = false; currentSec = 0; stopSynth(); playBtn.textContent = PLAY_LABEL; draw(0); return;
    }
  }
  draw(currentSec);
  rafId = requestAnimationFrame(tick);
}

function stopPlayback() {
  playing = false;
  if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
  if (DATA.audioUrl) audioEl.pause();
  stopSynth();
  playBtn.textContent = PLAY_LABEL;
  draw(currentSec);
}

function startPlayback() {
  if (loopEnabled && loopEndTick > loopStartTick) {
    const a = tickToSec(loopStartTick), b = tickToSec(loopEndTick);
    if (currentSec < a || currentSec >= b) currentSec = a;
  }
  playing = true;
  playBtn.textContent = PAUSE_LABEL;
  if (!useSynth && DATA.audioUrl) {
    audioEl.currentTime = currentSec;
    playAudioElementSafe();
  } else {
    startSynthAt(currentSec);
  }
  tick();
}

playBtn.onclick = () => { if (playing) stopPlayback(); else startPlayback(); };

sourceBtn.onclick = () => {
  const wasPlaying = playing;
  if (wasPlaying) stopPlayback();
  useSynth = !useSynth;
  sourceBtn.textContent = useSynth ? SOURCE_SYNTH_LABEL : SOURCE_AUDIO_LABEL;
  sourceBtn.classList.toggle('active', useSynth);
  if (wasPlaying) startPlayback();
};

rangeBtn.onclick = () => {
  fullRange = !fullRange;
  rangeBtn.classList.toggle('active', fullRange);
  invalidateStaticLayer();
  draw(currentSec);
};

function updateLoopUi() {
  loopBtn.classList.toggle('active', loopEnabled);
  clearLoopBtn.style.display = loopEndTick > loopStartTick ? '' : 'none';
}

function snapPlayheadIntoLoopIfPlaying() {
  if (!playing || !loopEnabled || loopEndTick <= loopStartTick) return;
  const a = tickToSec(loopStartTick), b = tickToSec(loopEndTick);
  if (currentSec < a || currentSec >= b) seekTo(a, true);
}

loopBtn.onclick = () => {
  if (loopEndTick <= loopStartTick) {
    loopStartTick = 0;
    loopEndTick = Math.min(DATA.maxTick, DATA.measureTicks * 4);
  }
  loopEnabled = !loopEnabled;
  updateLoopUi();
  snapPlayheadIntoLoopIfPlaying();
  draw(currentSec);
};

clearLoopBtn.onclick = () => {
  loopEnabled = false;
  loopStartTick = 0;
  loopEndTick = 0;
  updateLoopUi();
  draw(currentSec);
};

// Ruler drag sets A-B loop; clicking below ruler seeks playhead directly.
let draggingLoop = false;
let dragAnchorTick = 0;
function clientXToTick(clientX) {
  const rect = viewport.getBoundingClientRect();
  const m = layoutMetrics();
  const localX = clientX - rect.left;
  return Math.max(0, Math.min(DATA.maxTick, (localX + m.scrollX - m.labelW) / m.pxPerTick));
}
function finishLoopDrag() {
  if (!draggingLoop) return;
  draggingLoop = false;
  if (loopEndTick - loopStartTick < DATA.division) {
    loopEnabled = false; loopStartTick = 0; loopEndTick = 0;
  } else {
    loopEnabled = true;
  }
  updateLoopUi();
  snapPlayheadIntoLoopIfPlaying();
  draw(currentSec);
}
function quantizeTick(rawTick) {
  return Math.max(0, Math.min(DATA.maxTick, Math.round(rawTick / DATA.division) * DATA.division));
}
viewport.addEventListener('pointerdown', (ev) => {
  if (ev.button !== 0) return;
  const rect = viewport.getBoundingClientRect();
  const localX = ev.clientX - rect.left;
  const localY = ev.clientY - rect.top;
  if (localX < 40 || localY < 0 || localY > viewport.clientHeight) return;
  const tickVal = clientXToTick(ev.clientX);
  if (localY <= 22) {
    draggingLoop = true;
    dragAnchorTick = quantizeTick(tickVal);
    loopStartTick = dragAnchorTick;
    loopEndTick = dragAnchorTick;
    viewport.setPointerCapture(ev.pointerId);
    updateLoopUi();
    draw(currentSec);
  } else {
    seekTo(tickToSec(tickVal));
  }
});
viewport.addEventListener('pointermove', (ev) => {
  if (!draggingLoop) return;
  const t = quantizeTick(clientXToTick(ev.clientX));
  loopStartTick = Math.min(dragAnchorTick, t);
  loopEndTick = Math.max(dragAnchorTick, t);
  updateLoopUi();
  draw(currentSec);
});
viewport.addEventListener('pointerup', finishLoopDrag);
viewport.addEventListener('pointercancel', finishLoopDrag);
viewport.addEventListener('lostpointercapture', finishLoopDrag);

window.addEventListener('keydown', (e) => {
  if (e.code === 'Space') { e.preventDefault(); playBtn.click(); }
});
viewport.addEventListener('scroll', () => draw(currentSec), { passive: true });
zoomEl.oninput = () => { invalidateStaticLayer(); draw(currentSec); };
window.addEventListener('resize', () => { invalidateStaticLayer(); draw(currentSec); });
draw(0);
</script>
</body>
</html>
""";
    }
}
