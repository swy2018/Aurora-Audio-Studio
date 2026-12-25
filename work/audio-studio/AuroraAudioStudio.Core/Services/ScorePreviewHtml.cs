using System.Net;
using System.Text.Json;

namespace AuroraAudioStudio.Services;

public static class ScorePreviewHtml
{
    public static string Render(ScoreArrangement arrangement, Uri? reviewAudioUri, bool darkTheme, string language)
    {
        var isEn = language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var isJa = language.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
        var title = isEn ? "Interactive Score & Piano-Roll Preview" : isJa ? "スコア・ピアノロールプレビュー" : "交互式乐谱与钢琴卷帘预览";
        var playLabel = isEn ? "Audition" : isJa ? "試聴" : "试听";
        var pauseLabel = isEn ? "Pause" : isJa ? "一時停止" : "暂停";
        var zoomLabel = isEn ? "Zoom" : isJa ? "拡大" : "缩放";
        var outOfRangeLabel = isEn ? "Out-of-range highlight" : isJa ? "音域外ハイライト" : "超音域高亮";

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
        var totalSeconds = maxTick / (double)MidiScore.Division * (60d / Math.Max(20d, bpm));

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
            parts = arrangement.Parts.Select(p => new
            {
                name = p.Name,
                low = p.Instrument.Low,
                high = p.Instrument.High,
                percussion = p.Instrument.Percussion,
                notes = p.Notes.Take(6000).Select(n => new[] { n.Start, n.End, n.Pitch, n.Velocity }).ToArray()
            }).ToArray()
        };

        var payload = JsonSerializer.Serialize(data).Replace("</", "<\\/", StringComparison.Ordinal);

        return $$"""
<!doctype html>
<html lang="{{(isEn ? "en" : isJa ? "ja" : "zh-CN")}}">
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
  canvas { display: block; height: 100%; }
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
  <div id="viewport" class="viewport"><canvas id="roll"></canvas></div>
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
minPitch = Math.max(21, minPitch - 3);
maxPitch = Math.min(108, maxPitch + 3);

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
let synthStart = 0;

if (DATA.audioUrl) {
  audioEl.src = DATA.audioUrl;
  audioEl.onended = () => { playing = false; playBtn.textContent = PLAY_LABEL; };
}

function fmt(s) {
  const m = Math.floor(s / 60);
  return String(m).padStart(2, '0') + ':' + (s % 60).toFixed(1).padStart(4, '0');
}

function draw(sec) {
  const zoom = parseFloat(zoomEl.value);
  const pxPerTick = (0.08 * zoom);
  const labelW = 38;
  const contentW = Math.max(viewport.clientWidth, Math.ceil(labelW + DATA.maxTick * pxPerTick + 40));
  const h = Math.max(260, viewport.clientHeight);
  const dpr = window.devicePixelRatio || 1;
  canvas.style.width = contentW + 'px';
  canvas.width = Math.round(contentW * dpr);
  canvas.height = Math.round(h * dpr);
  const g = canvas.getContext('2d');
  g.save();
  g.scale(dpr, dpr);
  g.clearRect(0, 0, contentW, h);

  const pitchSpan = Math.max(12, maxPitch - minPitch + 1);
  const rowH = (h - 22) / pitchSpan;
  const names = ['C','C#','D','D#','E','F','F#','G','G#','A','A#','B'];

  for (let p = minPitch; p <= maxPitch; p++) {
    const y = 20 + (maxPitch - p) * rowH;
    const pc = p % 12;
    if (pc === 1 || pc === 3 || pc === 6 || pc === 8 || pc === 10) {
      g.fillStyle = '{{(darkTheme ? "rgba(255,255,255,0.03)" : "rgba(0,0,0,0.03)")}}';
      g.fillRect(labelW, y, contentW - labelW, rowH);
    }
    if (pc === 0) {
      g.strokeStyle = '{{border}}';
      g.beginPath(); g.moveTo(labelW, y + rowH); g.lineTo(contentW, y + rowH); g.stroke();
      g.fillStyle = '{{muted}}';
      g.font = '10px system-ui';
      g.fillText('C' + (Math.floor(p / 12) - 1), 6, y + rowH - 2);
    }
  }

  const measures = Math.ceil(DATA.maxTick / DATA.measureTicks) + 1;
  for (let m = 0; m <= measures; m++) {
    const x = labelW + m * DATA.measureTicks * pxPerTick;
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
      const x = labelW + start * pxPerTick;
      const w = Math.max(3, (end - start) * pxPerTick);
      const y = 20 + (maxPitch - pitch) * rowH;
      const out = !part.percussion && (pitch < part.low || pitch > part.high);
      g.fillStyle = out ? '#E5484D' : baseColor;
      g.fillRect(x, y + 1, w, Math.max(3, rowH - 2));
    }
  });

  const ratio = DATA.totalSeconds > 0 ? Math.min(1, sec / DATA.totalSeconds) : 0;
  const playX = labelW + ratio * DATA.maxTick * pxPerTick;
  g.fillStyle = '#E5484D';
  g.fillRect(playX, 0, 2, h);
  clockEl.textContent = fmt(sec) + ' / ' + fmt(DATA.totalSeconds);
  g.restore();
}

function tick() {
  if (!playing) return;
  if (DATA.audioUrl) {
    currentSec = audioEl.currentTime;
  } else {
    currentSec = (performance.now() - synthStart) / 1000;
    if (currentSec >= DATA.totalSeconds) {
      playing = false; currentSec = 0; playBtn.textContent = PLAY_LABEL; draw(0); return;
    }
  }
  draw(currentSec);
  rafId = requestAnimationFrame(tick);
}

playBtn.onclick = () => {
  if (playing) {
    playing = false;
    cancelAnimationFrame(rafId);
    if (DATA.audioUrl) audioEl.pause();
    playBtn.textContent = PLAY_LABEL;
    draw(currentSec);
  } else {
    playing = true;
    playBtn.textContent = PAUSE_LABEL;
    if (DATA.audioUrl) { audioEl.currentTime = currentSec; audioEl.play(); }
    else { synthStart = performance.now() - currentSec * 1000; }
    tick();
  }
};

zoomEl.oninput = () => draw(currentSec);
window.addEventListener('resize', () => draw(currentSec));
draw(0);
</script>
</body>
</html>
""";
    }
}
