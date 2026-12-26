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
        var outOfRangeLabel = isEn ? "Out-of-range highlight" : isJa ? "音域外ハイライト" : isTw ? "超音域高亮" : "超音域高亮";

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
  .bar { display: flex; align-items: center; gap: 10px; padding: 8px 12px; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; margin-bottom: 10px; flex-wrap: wrap; }
  .title { font-weight: 600; font-size: 13px; margin-right: auto; }
  button { border: 1px solid {{border}}; background: {{surface}}; color: {{ink}}; border-radius: 7px; padding: 5px 11px; cursor: pointer; font: 600 12px inherit; transition: transform 150ms cubic-bezier(0.23,1,0.32,1), background 160ms ease, border-color 160ms ease; }
  button:active { transform: scale(0.97); }
  @media (prefers-reduced-motion: reduce) { button { transition: none; } button:active { transform: none; } }
  button.primary { background: {{accent}}; color: {{onAccent}}; border-color: {{accent}}; }
  .parts { display: flex; gap: 6px; flex-wrap: wrap; margin-bottom: 8px; }
  .chip { display: inline-flex; align-items: center; gap: 5px; padding: 3px 9px; border-radius: 99px; border: 1px solid {{border}}; background: {{surface}}; cursor: pointer; font-size: 11px; }
  .chip.off { opacity: .45; }
  .dot { width: 8px; height: 8px; border-radius: 50%; }
  .viewport { overflow-x: auto; overflow-y: hidden; background: {{surface}}; border: 1px solid {{border}}; border-radius: 10px; height: 300px; position: relative; }
  .spacer { height: 100%; position: relative; }
  canvas { position: sticky; left: 0; top: 0; display: block; height: 100%; }
  .meta { color: {{muted}}; font-size: 11px; margin-top: 6px; display: flex; justify-content: space-between; }
</style>
</head>
<body>
  <div class="bar">
    <div class="title">{{WebUtility.HtmlEncode(title)}} · {{arrangement.Options.Beats}}/{{arrangement.Options.BeatType}} · {{Math.Round(bpm, 1)}} BPM</div>
    <button id="playBtn" class="primary">{{WebUtility.HtmlEncode(playLabel)}}</button>
    <label>{{WebUtility.HtmlEncode(zoomLabel)}} <input id="zoom" type="range" min="1" max="4" step="0.5" value="1.5"></label>
  </div>
  <div id="parts" class="parts"></div>
  <div id="viewport" class="viewport"><div id="spacer" class="spacer"><canvas id="roll"></canvas></div></div>
  <div class="meta">
    <span>{{WebUtility.HtmlEncode(outOfRangeLabel)}}: <strong style="color:#E5484D">■</strong></span>
    <span id="clock">00:00.0</span>
  </div>
  <audio id="audio" preload="metadata"></audio>
<script>
const DATA = {{payload}};
const COLORS = {{paletteJson}};
const PLAY_LABEL = {{JsonSerializer.Serialize(playLabel)}};
const PAUSE_LABEL = {{JsonSerializer.Serialize(pauseLabel)}};
const enabled = DATA.parts.map(() => true);
const canvas = document.getElementById('roll');
const spacer = document.getElementById('spacer');
const viewport = document.getElementById('viewport');
const zoomEl = document.getElementById('zoom');
const playBtn = document.getElementById('playBtn');
const clockEl = document.getElementById('clock');
const audioEl = document.getElementById('audio');
const partsEl = document.getElementById('parts');

let minPitch = 127, maxPitch = 0;
for (const p of DATA.parts) {
  for (const n of p.notes) {
    if (n[2] < minPitch) minPitch = n[2];
    if (n[2] > maxPitch) maxPitch = n[2];
  }
}
if (minPitch > maxPitch) { minPitch = 48; maxPitch = 72; }
minPitch = Math.max(0, minPitch - 3);
maxPitch = Math.min(127, maxPitch + 3);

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
  chip.onclick = () => { enabled[idx] = !enabled[idx]; chip.classList.toggle('off', !enabled[idx]); draw(currentSec); };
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
  audioEl.onended = () => { playing = false; currentSec = 0; if (rafId) { cancelAnimationFrame(rafId); rafId = 0; } playBtn.textContent = PLAY_LABEL; draw(0); };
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

function scheduleSynthWindow(fromSec, toSec, includeActive = false) {
  if (!synthCtx) return;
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

let cachedW = 0, cachedH = 0, cachedDpr = 0;

function draw(sec) {
  const zoom = parseFloat(zoomEl.value);
  const pxPerTick = 0.08 * zoom;
  const labelW = 38;
  const viewW = Math.max(320, viewport.clientWidth);
  const contentW = Math.max(viewW, Math.ceil(labelW + DATA.maxTick * pxPerTick + 40));
  spacer.style.width = contentW + 'px';
  const h = Math.max(260, viewport.clientHeight);
  const dpr = window.devicePixelRatio || 1;
  if (cachedW !== viewW || cachedH !== h || cachedDpr !== dpr) {
    canvas.style.width = viewW + 'px';
    canvas.width = Math.round(viewW * dpr);
    canvas.height = Math.round(h * dpr);
    cachedW = viewW; cachedH = h; cachedDpr = dpr;
  }
  const scrollX = viewport.scrollLeft;
  const g = canvas.getContext('2d');
  g.save();
  g.scale(dpr, dpr);
  g.clearRect(0, 0, viewW, h);

  const pitchSpan = Math.max(12, maxPitch - minPitch + 1);
  const rowH = (h - 22) / pitchSpan;

  for (let p = minPitch; p <= maxPitch; p++) {
    const y = 20 + (maxPitch - p) * rowH;
    const pc = p % 12;
    if (pc === 1 || pc === 3 || pc === 6 || pc === 8 || pc === 10) {
      g.fillStyle = '{{(darkTheme ? "rgba(255,255,255,0.03)" : "rgba(0,0,0,0.03)")}}';
      g.fillRect(labelW, y, viewW - labelW, rowH);
    }
    if (pc === 0) {
      g.strokeStyle = '{{border}}';
      g.beginPath(); g.moveTo(labelW, y + rowH); g.lineTo(viewW, y + rowH); g.stroke();
    }
  }

  const minVisTick = Math.max(0, (scrollX - labelW) / pxPerTick);
  const maxVisTick = (scrollX + viewW - labelW) / pxPerTick;
  const firstMeasure = Math.max(0, Math.floor(minVisTick / DATA.measureTicks));
  const lastMeasure = Math.min(Math.ceil(DATA.maxTick / DATA.measureTicks) + 1, Math.ceil(maxVisTick / DATA.measureTicks) + 1);
  for (let m = firstMeasure; m <= lastMeasure; m++) {
    const x = labelW + m * DATA.measureTicks * pxPerTick - scrollX;
    if (x < labelW - 2 || x > viewW + 2) continue;
    g.strokeStyle = '{{border}}';
    g.beginPath(); g.moveTo(x, 0); g.lineTo(x, h); g.stroke();
    g.fillStyle = '{{muted}}';
    g.font = '10px system-ui';
    g.fillText(String(m + 1), x + 4, 13);
  }

  DATA.parts.forEach((part, idx) => {
    if (!enabled[idx]) return;
    const baseColor = COLORS[idx % COLORS.length];
    for (const n of part.notes) {
      const [start, end, pitch] = n;
      if (end < minVisTick || start > maxVisTick) continue;
      const x0 = labelW + start * pxPerTick - scrollX;
      const x1 = Math.max(x0 + 3, labelW + end * pxPerTick - scrollX);
      const visX0 = Math.max(labelW, x0);
      const visX1 = Math.min(viewW, x1);
      if (visX1 <= visX0) continue;
      const y = 20 + (maxPitch - pitch) * rowH;
      const out = !part.percussion && (pitch < part.low || pitch > part.high);
      g.fillStyle = out ? '#E5484D' : baseColor;
      g.fillRect(visX0, y + 1, Math.max(1, visX1 - visX0), Math.max(3, rowH - 2));
    }
  });

  // Draw pinned pitch labels on left gutter so they stay crisp during horizontal scroll.
  g.fillStyle = '{{surface}}';
  g.fillRect(0, 0, labelW, h);
  g.strokeStyle = '{{border}}';
  g.beginPath(); g.moveTo(labelW, 0); g.lineTo(labelW, h); g.stroke();
  g.fillStyle = '{{muted}}';
  g.font = '10px system-ui';
  for (let p = minPitch; p <= maxPitch; p++) {
    if (p % 12 === 0) {
      const y = 20 + (maxPitch - p) * rowH;
      g.fillText('C' + (Math.floor(p / 12) - 1), 6, y + rowH - 2);
    }
  }

  const playTick = secToTick(sec);
  const playX = labelW + playTick * pxPerTick - scrollX;
  if (playX >= labelW && playX <= viewW) {
    g.fillStyle = '#E5484D';
    g.fillRect(playX, 0, 2, h);
  }
  clockEl.textContent = fmt(sec) + ' / ' + fmt(DATA.totalSeconds);
  g.restore();
}

function tick() {
  rafId = 0;
  if (!playing) return;
  if (DATA.audioUrl) {
    currentSec = audioEl.currentTime;
  } else {
    currentSec = synthStartOffset + (performance.now() - synthStartWall) / 1000;
    if (currentSec + 0.6 > synthWindowCursor && synthWindowCursor < DATA.totalSeconds) {
      const nextEnd = Math.min(DATA.totalSeconds + 0.1, currentSec + 1.5);
      scheduleSynthWindow(synthWindowCursor, nextEnd);
      synthWindowCursor = nextEnd;
    }
    if (currentSec >= DATA.totalSeconds) {
      playing = false; currentSec = 0; stopSynth(); playBtn.textContent = PLAY_LABEL; draw(0); return;
    }
  }
  draw(currentSec);
  rafId = requestAnimationFrame(tick);
}

playBtn.onclick = () => {
  if (playing) {
    playing = false;
    if (rafId) { cancelAnimationFrame(rafId); rafId = 0; }
    if (DATA.audioUrl) audioEl.pause();
    else stopSynth();
    playBtn.textContent = PLAY_LABEL;
    draw(currentSec);
  } else {
    playing = true;
    playBtn.textContent = PAUSE_LABEL;
    if (DATA.audioUrl) { audioEl.currentTime = currentSec; audioEl.play(); }
    else {
      const AudioCtx = window.AudioContext || window.webkitAudioContext;
      if (!synthCtx && AudioCtx) synthCtx = new AudioCtx();
      if (synthCtx && synthCtx.state === 'suspended') synthCtx.resume();
      stopSynth();
      synthStartOffset = currentSec;
      synthStartWall = performance.now();
      synthWindowCursor = currentSec;
      const initialEnd = Math.min(DATA.totalSeconds + 0.1, currentSec + 1.5);
      scheduleSynthWindow(currentSec, initialEnd, true);
      synthWindowCursor = initialEnd;
    }
    tick();
  }
};

viewport.addEventListener('scroll', () => draw(currentSec), { passive: true });
zoomEl.oninput = () => draw(currentSec);
window.addEventListener('resize', () => draw(currentSec));
draw(0);
</script>
</body>
</html>
""";
    }
}
