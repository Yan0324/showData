#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
I4 口触发波动分析脚本

背景：
    I4 输入口默认高电平（HIGH），每次外部触发时被拉低并产生 input_trigger 事件，
    随后自动恢复高电平，形成一次完整的跳变波动：
        高电平 → 下降沿(FALL) → 低电平(TRIG) → 上升沿(RISE) → 高电平

本脚本只分析 I4 口（默认 line 51），把每次触发的完整波动对齐到触发时刻
（t=0）可视化，输出为自包含 HTML 报告（内嵌 SVG，无任何外部依赖，可离线打开）。

用法：
    python3 analyze_signals.py <jsonl文件>                          # 生成 HTML 报告
    python3 analyze_signals.py <jsonl文件> --out r.html             # 指定输出路径
    python3 analyze_signals.py <jsonl文件> --csv i4_trigger.csv     # 同时导出触发明细 CSV
    python3 analyze_signals.py <jsonl文件> --pre-ms 1500 --post-ms 1500  # 自定义窗口
"""

from __future__ import annotations

import argparse
import csv
import json
import statistics
import sys
from pathlib import Path

# ---------------------------------------------------------------------------
# 常量
# ---------------------------------------------------------------------------
I4_NAME = "I4"
I4_LINE = 51
DEFAULT_PRE_MS = 1200     # 触发前默认窗口（ms）
DEFAULT_POST_MS = 2000    # 触发后默认窗口（ms）
MIN_BUFFER_MS = 400       # 完整脉冲前后保留的高电平缓冲（ms），保证波动完整可见
MAX_WINDOW_MS = 12000     # 窗口最大跨度（ms），防止极端数据把图拉得过长

BG = "#0d1117"
FG = "#c9d1d9"
MUT = "#8b949e"
GRID = "#21262d"
CARD = "#161b22"
C_HIGH = "#3fb950"
C_LOW = "#f85149"
C_WAVE = "#58a6ff"
C_FALL = "#f85149"
C_TRIG = "#d29922"
C_RISE = "#3fb950"


# ---------------------------------------------------------------------------
# 数据加载
# ---------------------------------------------------------------------------
def load_events(path: Path) -> list:
    events = []
    with open(path, encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                events.append(json.loads(line))
            except json.JSONDecodeError:
                print(f"[WARN] 无法解析行: {line[:80]}...", file=sys.stderr)
    return events


def is_i4(e: dict) -> bool:
    return e.get("name") == I4_NAME or e.get("line") == I4_LINE


def collect(events: list) -> tuple:
    """返回 (I4 全部事件按时间排序, I4 触发事件列表)。"""
    i4 = [e for e in events if is_i4(e) and e.get("ts_mono_ns") is not None]
    i4.sort(key=lambda x: x["ts_mono_ns"])
    triggers = [e for e in i4 if e.get("ev") == "input_trigger"]
    return i4, triggers


def monitoring_duration_s(events: list) -> float | None:
    start = stop = None
    for e in events:
        if e.get("ev") == "monitor_start":
            start = e.get("ts_mono_ns")
        elif e.get("ev") == "monitor_stop":
            stop = e.get("ts_mono_ns")
    if start and stop:
        return (stop - start) / 1e9
    return None


# ---------------------------------------------------------------------------
# 触发脉冲构建
# ---------------------------------------------------------------------------
def build_pulses(i4: list, triggers: list, pre_ms: float, post_ms: float) -> list:
    """为每次触发构建完整波动窗口。
    返回列表，每项:
        {idx, ts_wall, rid, fall, fall_ms, rise, rise_ms, prev_rise_ms,
         delay_ms, low_dur_ms, prev_high_ms, win_start, win_end,
         samples, complete}
    时间基准: 触发时刻 = 0（ms）。
    """
    pulses = []
    for i, t in enumerate(triggers):
        tm = t["ts_mono_ns"]

        # 触发前最近的下降沿（触发起因）与更早的上升沿（脉冲起点）
        fall = prev_rise = None
        for e in reversed(i4):
            em = e["ts_mono_ns"]
            if em >= tm:
                continue
            if e.get("edge") == "falling" and fall is None:
                fall = e
            elif e.get("edge") == "rising" and prev_rise is None:
                prev_rise = e
            if fall and prev_rise:
                break

        # 触发后最近的上升沿（脉冲恢复点）
        rise = None
        for e in i4:
            if e["ts_mono_ns"] > tm and e.get("edge") == "rising":
                rise = e
                break

        fall_ms = (fall["ts_mono_ns"] - tm) / 1e6 if fall else None
        rise_ms = (rise["ts_mono_ns"] - tm) / 1e6 if rise else None
        prev_rise_ms = (prev_rise["ts_mono_ns"] - tm) / 1e6 if prev_rise else None

        # 窗口: 默认 ± 窗口，必要时扩展以保证完整脉冲可见
        win_start = -pre_ms
        win_end = post_ms
        if fall_ms is not None:
            win_start = min(win_start, fall_ms - MIN_BUFFER_MS)
        if rise_ms is not None:
            win_end = max(win_end, rise_ms + MIN_BUFFER_MS)
        span = win_end - win_start
        if span > MAX_WINDOW_MS:  # 极端情况压缩为最大跨度（偏向触发前）
            win_start = -min(MAX_WINDOW_MS * 0.4, -win_start)
            win_end = win_start + MAX_WINDOW_MS

        # 窗口内采样点（含触发事件本身），并补齐窗口左右缘电平
        rel = lambda e: (e["ts_mono_ns"] - tm) / 1e6
        prev_val = None
        for e in i4:
            if rel(e) < win_start:
                if e.get("value") is not None:
                    prev_val = e["value"]
            else:
                break
        samples = []
        if prev_val is not None:
            samples.append((win_start, prev_val))
        for e in i4:
            tt = rel(e)
            if win_start <= tt <= win_end and e.get("value") is not None:
                samples.append((tt, e["value"]))
        if samples and samples[-1][0] < win_end:
            samples.append((win_end, samples[-1][1]))

        pulses.append({
            "idx": i + 1,
            "ts_wall": t.get("ts_wall", ""),
            "rid": t.get("request_id", ""),
            "fall": fall,
            "fall_ms": fall_ms,
            "rise": rise,
            "rise_ms": rise_ms,
            "prev_rise_ms": prev_rise_ms,
            "delay_ms": -fall_ms if fall_ms is not None else None,       # falling→触发
            "low_dur_ms": rise_ms - fall_ms if (fall_ms is not None and rise_ms is not None) else None,
            "prev_high_ms": fall_ms - prev_rise_ms if (fall_ms is not None and prev_rise_ms is not None) else None,
            "win_start": win_start,
            "win_end": win_end,
            "samples": samples,
            "complete": fall is not None and rise is not None,
        })
    return pulses


def summarize(pulses: list) -> dict:
    lows = [p["low_dur_ms"] for p in pulses if p["low_dur_ms"] is not None]
    highs = [p["prev_high_ms"] for p in pulses if p["prev_high_ms"] is not None]
    delays = [p["delay_ms"] for p in pulses if p["delay_ms"] is not None]

    def med(x):
        return round(statistics.median(x), 1) if x else None

    def rng(x):
        return (round(min(x), 1), round(max(x), 1)) if x else None

    return {
        "trigger_count": len(pulses),
        "complete_count": sum(1 for p in pulses if p["complete"]),
        "low_median": med(lows),
        "low_range": rng(lows),
        "high_median": med(highs),
        "delay_median": med(delays),
    }


# ---------------------------------------------------------------------------
# SVG 渲染
# ---------------------------------------------------------------------------
def _step_points(samples: list) -> list:
    """采样点 → 阶梯折线点（每个采样点与前值形成水平段）。"""
    pts = []
    prev_v = None
    for t, v in samples:
        if prev_v is None:
            pts.append((t, v))
        else:
            pts.append((t, prev_v))
            pts.append((t, v))
        prev_v = v
    return pts


def render_wave_svg(p: dict, w: int = 780, h: int = 150) -> str:
    pl, pr, pt, pb = 64, 12, 34, 28
    span = p["win_end"] - p["win_start"]
    plot_w, plot_h = w - pl - pr, h - pt - pb

    def X(t):
        return pl + (t - p["win_start"]) / span * plot_w

    def Y(v):
        return pt + (1 - v) * plot_h

    s = [f'<svg viewBox="0 0 {w} {h}" preserveAspectRatio="xMidYMid meet" '
         f'xmlns="http://www.w3.org/2000/svg" style="max-width:100%;height:auto">']
    s.append(f'<rect x="{pl:.1f}" y="{pt:.1f}" width="{plot_w:.1f}" height="{plot_h:.1f}" '
             f'fill="{CARD}" stroke="{GRID}"/>')

    # 高/低参考线
    for v, c, lab in ((1, C_HIGH, "HIGH"), (0, C_LOW, "LOW")):
        y = Y(v)
        s.append(f'<line x1="{pl:.1f}" y1="{y:.1f}" x2="{w - pr:.1f}" y2="{y:.1f}" '
                 f'stroke="{c}" stroke-width="1" stroke-dasharray="4,4" opacity="0.45"/>')
        s.append(f'<text x="{pl - 6:.1f}" y="{y + 4:.1f}" text-anchor="end" fill="{c}" '
                 f'font-size="10" font-weight="600" font-family="monospace">{lab}</text>')

    # 阶梯波形
    pts = _step_points(p["samples"])
    if len(pts) >= 2:
        poly = " ".join(f"{X(t):.1f},{Y(v):.1f}" for t, v in pts)
        s.append(f'<polyline points="{poly}" fill="none" stroke="{C_WAVE}" stroke-width="2" '
                 f'stroke-linejoin="round"/>')

    # 关键边沿标注（触发 TRIG 标签置顶，FALL/RISE 用颜色线 + 底部时间）
    marks = []
    if p["fall_ms"] is not None:
        marks.append((p["fall_ms"], C_FALL, "FALL"))
    marks.append((0.0, C_TRIG, "TRIG"))
    if p["rise_ms"] is not None:
        marks.append((p["rise_ms"], C_RISE, "RISE"))
    for t, c, lab in marks:
        x = X(t)
        s.append(f'<line x1="{x:.1f}" y1="{pt - 8:.1f}" x2="{x:.1f}" y2="{pt + plot_h + 8:.1f}" '
                 f'stroke="{c}" stroke-width="1.3" stroke-dasharray="6,3" opacity="0.9"/>')
        if lab == "TRIG":
            s.append(f'<text x="{x:.1f}" y="{pt - 11:.1f}" text-anchor="middle" fill="{c}" '
                     f'font-size="11" font-weight="700" font-family="monospace">{lab}</text>')
        s.append(f'<text x="{x:.1f}" y="{pt + plot_h + 18:.1f}" text-anchor="middle" fill="{c}" '
                 f'font-size="9" font-family="monospace">{t:+.0f}ms</text>')

    # X 轴刻度（7 个）
    for k in range(7):
        t = p["win_start"] + span * k / 6
        x = X(t)
        s.append(f'<line x1="{x:.1f}" y1="{pt + plot_h:.1f}" x2="{x:.1f}" y2="{pt + plot_h + 4:.1f}" '
                 f'stroke="{GRID}"/>')
        s.append(f'<text x="{x:.1f}" y="{pt + plot_h + 14:.1f}" text-anchor="middle" fill="{MUT}" '
                 f'font-size="9" font-family="monospace">{t:+.0f}</text>')

    s.append("</svg>")
    return "".join(s)


def render_overview_svg(i4: list, triggers: list, w: int = 1200, h: int = 110) -> str:
    """全时段 I4 波形 + 触发点分布。"""
    t_first = i4[0]["ts_mono_ns"]
    t_last = i4[-1]["ts_mono_ns"]
    dur_ms = (t_last - t_first) / 1e6
    if dur_ms <= 0:
        return ""
    pl, pr, pt, pb = 70, 16, 24, 30
    plot_w, plot_h = w - pl - pr, h - pt - pb

    def X(ms):
        return pl + ms / dur_ms * plot_w

    def Y(v):
        return pt + (1 - v) * plot_h

    s = [f'<svg viewBox="0 0 {w} {h}" preserveAspectRatio="xMidYMid meet" '
         f'xmlns="http://www.w3.org/2000/svg" style="max-width:100%;height:auto">']
    s.append(f'<rect x="{pl:.1f}" y="{pt:.1f}" width="{plot_w:.1f}" height="{plot_h:.1f}" '
             f'fill="{CARD}" stroke="{GRID}"/>')

    # 触发竖线
    for t in triggers:
        x = X((t["ts_mono_ns"] - t_first) / 1e6)
        s.append(f'<line x1="{x:.1f}" y1="{pt:.1f}" x2="{x:.1f}" y2="{pt + plot_h:.1f}" '
                 f'stroke="{C_TRIG}" stroke-width="1" opacity="0.45"/>')

    # 阶梯波形
    samples = [(e["ts_mono_ns"] - t_first) / 1e6 for e in i4 if e.get("value") is not None]
    vals = [e["value"] for e in i4 if e.get("value") is not None]
    if len(samples) >= 2:
        pts = []
        for k in range(len(samples)):
            if k == 0:
                pts.append((X(samples[k]), Y(vals[k])))
            else:
                pts.append((X(samples[k]), Y(vals[k - 1])))
                pts.append((X(samples[k]), Y(vals[k])))
        poly = " ".join(f"{x:.1f},{y:.1f}" for x, y in pts)
        s.append(f'<polyline points="{poly}" fill="none" stroke="{C_WAVE}" stroke-width="1.5"/>')

    # 参考线 + X 刻度（秒）
    for v, c, lab in ((1, C_HIGH, "HIGH"), (0, C_LOW, "LOW")):
        y = Y(v)
        s.append(f'<line x1="{pl:.1f}" y1="{y:.1f}" x2="{w - pr:.1f}" y2="{y:.1f}" '
                 f'stroke="{c}" stroke-width="1" stroke-dasharray="4,4" opacity="0.35"/>')
        s.append(f'<text x="{pl - 6:.1f}" y="{y + 4:.1f}" text-anchor="end" fill="{c}" '
                 f'font-size="10" font-family="monospace">{lab}</text>')
    for k in range(9):
        t_s = dur_ms / 1000 * k / 8
        x = X(t_s * 1000)
        s.append(f'<text x="{x:.1f}" y="{pt + plot_h + 16:.1f}" text-anchor="middle" fill="{MUT}" '
                 f'font-size="9" font-family="monospace">{t_s:.0f}s</text>')
    s.append("</svg>")
    return "".join(s)


# ---------------------------------------------------------------------------
# HTML 报告
# ---------------------------------------------------------------------------
CSS = r"""
*{margin:0;padding:0;box-sizing:border-box}
body{font-family:'Segoe UI',system-ui,sans-serif;background:#0d1117;color:#c9d1d9;padding:20px;max-width:1100px;margin:0 auto}
h1{font-size:20px;margin-bottom:4px}
h2{font-size:15px;margin:22px 0 8px;color:#58a6ff}
.sub{font-size:12px;color:#8b949e;margin-bottom:14px}
.cards{display:flex;gap:10px;flex-wrap:wrap;margin-bottom:16px}
.card{background:#161b22;border:1px solid #30363d;border-radius:8px;padding:10px 14px;min-width:110px}
.card .label{font-size:11px;color:#8b949e}
.card .value{font-size:20px;font-weight:600}
.card .extra{font-size:10px;color:#8b949e;margin-top:2px}
.overview{background:#161b22;border:1px solid #30363d;border-radius:8px;padding:10px;margin-bottom:16px}
.legend{display:flex;gap:14px;font-size:11px;color:#8b949e;margin:6px 0 8px;flex-wrap:wrap}
.legend span{display:flex;align-items:center;gap:5px}
.legend .bar{width:16px;height:0;border-top:2px dashed}
.controls{margin-bottom:12px}
.controls input{background:#21262d;color:#c9d1d9;border:1px solid #30363d;border-radius:4px;padding:5px 8px;font-size:12px;width:280px}
.controls button{background:#21262d;color:#c9d1d9;border:1px solid #30363d;border-radius:4px;padding:5px 12px;font-size:12px;cursor:pointer;margin-left:6px}
.controls button:hover{background:#30363d}
.pulse{background:#161b22;border:1px solid #30363d;border-radius:8px;padding:10px 12px;margin-bottom:10px}
.pulse-head{display:flex;justify-content:space-between;gap:8px;flex-wrap:wrap;margin-bottom:6px;font-size:12px;align-items:center}
.pulse-head .no{color:#58a6ff;font-weight:600;font-size:13px}
.pulse-head .meta{color:#8b949e;font-family:Consolas,monospace;font-size:11px;display:flex;gap:12px;flex-wrap:wrap}
.pulse-head .meta b{color:#c9d1d9;font-weight:600}
.badge{font-size:10px;padding:1px 7px;border-radius:3px;font-weight:600;white-space:nowrap}
.b-ok{background:#3fb95022;color:#3fb950}
.b-cut{background:#d2992222;color:#d29922}
.scroll{max-height:480px;overflow:auto;border:1px solid #30363d;border-radius:8px}
table.tbl{width:100%;border-collapse:collapse;font-size:12px}
.tbl th,.tbl td{padding:4px 8px;text-align:left;border-bottom:1px solid #21262d;white-space:nowrap}
.tbl th{background:#161b22;color:#8b949e;position:sticky;top:0}
.tbl tr:hover{background:#1c2128}
.num{text-align:right;font-family:Consolas,monospace}
"""

JS = r"""
function applyFilter(){
  var q=document.getElementById('filter').value.trim();
  var items=document.querySelectorAll('.pulse');
  var n=0;
  items.forEach(function(el){
    var idx=parseInt(el.dataset.idx), ts=el.dataset.ts, show=true;
    if(q){
      if(q.indexOf('-')>=0 && /^\d+-\d+$/.test(q)){
        var a=q.split('-').map(Number); show=idx>=a[0]&&idx<=a[1];
      }else if(/^\d+$/.test(q)){ show=(idx===Number(q));
      }else{ show=ts.indexOf(q)>=0; }
    }
    el.style.display=show?'':'none';
    if(show) n++;
  });
  document.getElementById('countLabel').textContent='显示 '+n+' / '+items.length+' 次触发';
}
"""


def _fmt(v, suffix="ms"):
    return f"{v:.0f}{suffix}" if v is not None else "-"


def render_pulse_card(p: dict) -> str:
    badge = '<span class="badge b-ok">完整脉冲</span>' if p["complete"] else '<span class="badge b-cut">窗口截断</span>'
    meta = []
    meta.append(f"触发 <b>{p['ts_wall'][:23]}</b>")
    if p["prev_high_ms"] is not None:
        meta.append(f"前高电平 <b>{_fmt(p['prev_high_ms'])}</b>")
    if p["low_dur_ms"] is not None:
        meta.append(f"低电平 <b>{_fmt(p['low_dur_ms'])}</b>")
    if p["delay_ms"] is not None:
        meta.append(f"FALL→触发 <b>{_fmt(p['delay_ms'])}</b>")
    rid = p["rid"] or "-"
    return (
        f'<div class="pulse" data-idx="{p["idx"]}" data-ts="{p["ts_wall"]}">'
        f'<div class="pulse-head">'
        f'<span class="no">#{p["idx"]:03d}</span> {badge}'
        f'<span class="meta">{" | ".join(meta)} | request_id <b>{rid}</b></span>'
        f'</div>{render_wave_svg(p)}</div>'
    )


def render_table_row(p: dict) -> str:
    fall_ts = p["fall"]["ts_wall"][:23] if p["fall"] else "-"
    rise_ts = p["rise"]["ts_wall"][:23] if p["rise"] else "-"
    return (
        f"<tr>"
        f"<td>{p['idx']}</td>"
        f"<td>{p['ts_wall'][:23]}</td>"
        f"<td>{fall_ts}</td><td>{rise_ts}</td>"
        f'<td class="num">{_fmt(p["delay_ms"])}</td>'
        f'<td class="num">{_fmt(p["low_dur_ms"])}</td>'
        f'<td class="num">{_fmt(p["prev_high_ms"])}</td>'
        f'<td class="num">{len(p["samples"])}</td>'
        f'<td class="num">{"是" if p["complete"] else "否"}</td>'
        f"</tr>"
    )


def build_html(logfile: str, duration_s: float | None, stats: dict,
               overview_svg: str, pulses: list, i4_count: int) -> str:
    dur = f"{duration_s:.1f}s" if duration_s is not None else "-"
    lr = stats["low_range"]
    low_extra = f"{lr[0]:.0f} ~ {lr[1]:.0f} ms" if lr else "-"
    cards = f"""
<div class="cards">
  <div class="card"><div class="label">监听时长</div><div class="value">{dur}</div></div>
  <div class="card"><div class="label">触发次数</div><div class="value">{stats['trigger_count']}</div></div>
  <div class="card"><div class="label">完整脉冲</div><div class="value">{stats['complete_count']}</div></div>
  <div class="card"><div class="label">低电平(中位)</div><div class="value">{_fmt(stats['low_median'])}</div><div class="extra">{low_extra}</div></div>
  <div class="card"><div class="label">前高电平(中位)</div><div class="value">{_fmt(stats['high_median'])}</div></div>
  <div class="card"><div class="label">FALL→触发(中位)</div><div class="value">{_fmt(stats['delay_median'])}</div></div>
  <div class="card"><div class="label">I4 采样点</div><div class="value">{i4_count}</div></div>
</div>"""

    pulse_html = "".join(render_pulse_card(p) for p in pulses)
    table_rows = "".join(render_table_row(p) for p in pulses)
    legend = (
        '<div class="legend">'
        '<span><span class="bar" style="border-color:#f85149"></span>FALL 下降沿</span>'
        '<span><span class="bar" style="border-color:#d29922"></span>TRIG 触发时刻 (t=0)</span>'
        '<span><span class="bar" style="border-color:#3fb950"></span>RISE 上升沿</span>'
        '<span><span class="bar" style="border-color:#58a6ff"></span>I4 电平波形</span>'
        "</div>"
    )

    return f"""<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="UTF-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<title>I4 触发波动分析 - {logfile}</title>
<style>{CSS}</style>
</head>
<body>
<h1>I4 口触发波动分析</h1>
<div class="sub">数据源: {logfile} · 每次触发对齐 t=0 · 默认 HIGH，触发时拉低后自动恢复</div>
{cards}
<h2>全时段波形概览</h2>
<div class="overview">{overview_svg}</div>
<h2>每次触发的完整跳变波动 ({len(pulses)} 次)</h2>
{legend}
<div class="controls">
  <input id="filter" placeholder="筛选：序号(5)、区间(10-20) 或时间(14:53:16)" onkeydown="if(event.key==='Enter')applyFilter()">
  <button onclick="applyFilter()">筛选</button>
  <span id="countLabel" style="font-size:12px;color:#8b949e;margin-left:8px"></span>
</div>
<div id="pulses">{pulse_html}</div>
<h2>触发明细表</h2>
<div class="scroll">
<table class="tbl">
<thead><tr><th>#</th><th>触发时刻</th><th>FALL 时刻</th><th>RISE 时刻</th><th>FALL→触发</th><th>低电平</th><th>前高电平</th><th>窗口采样</th><th>完整</th></tr></thead>
<tbody>{table_rows}</tbody>
</table>
</div>
<script>{JS}
applyFilter();
</script>
</body>
</html>"""


# ---------------------------------------------------------------------------
# CSV 导出
# ---------------------------------------------------------------------------
def export_csv(pulses: list, out_path: Path):
    with open(out_path, "w", newline="", encoding="utf-8-sig") as f:
        writer = csv.writer(f)
        writer.writerow(["#", "触发时刻", "FALL时刻", "RISE时刻", "FALL→触发ms",
                         "低电平ms", "前高电平ms", "窗口采样点数", "完整脉冲", "request_id"])
        for p in pulses:
            writer.writerow([
                p["idx"], p["ts_wall"][:23],
                p["fall"]["ts_wall"][:23] if p["fall"] else "",
                p["rise"]["ts_wall"][:23] if p["rise"] else "",
                _fmt(p["delay_ms"], ""), _fmt(p["low_dur_ms"], ""), _fmt(p["prev_high_ms"], ""),
                len(p["samples"]), "是" if p["complete"] else "否", p["rid"],
            ])
    print(f"已导出 CSV: {out_path}")


# ---------------------------------------------------------------------------
def main() -> int:
    parser = argparse.ArgumentParser(description="I4 口触发波动分析")
    parser.add_argument("log_file", type=Path, help="JSONL 日志文件路径")
    parser.add_argument("--pre-ms", type=float, default=DEFAULT_PRE_MS,
                        help=f"触发前窗口毫秒（默认 {DEFAULT_PRE_MS}）")
    parser.add_argument("--post-ms", type=float, default=DEFAULT_POST_MS,
                        help=f"触发后窗口毫秒（默认 {DEFAULT_POST_MS}）")
    parser.add_argument("--out", type=Path, default=None, help="HTML 输出路径（默认与日志同名）")
    parser.add_argument("--csv", type=Path, default=None, help="同时导出触发明细 CSV")
    args = parser.parse_args()

    if not args.log_file.exists():
        print(f"错误: 文件不存在 {args.log_file}", file=sys.stderr)
        return 1

    events = load_events(args.log_file)
    i4, triggers = collect(events)
    if not triggers:
        print("未找到 I4 触发事件。", file=sys.stderr)
        return 1

    pulses = build_pulses(i4, triggers, args.pre_ms, args.post_ms)
    stats = summarize(pulses)
    duration_s = monitoring_duration_s(events)
    overview_svg = render_overview_svg(i4, triggers)

    out = args.out or args.log_file.with_suffix(".html")
    html = build_html(args.log_file.name, duration_s, stats, overview_svg,
                      pulses, len(i4))
    out.write_text(html, encoding="utf-8")

    print(f"I4 触发 {stats['trigger_count']} 次，完整脉冲 {stats['complete_count']} 次")
    print(f"低电平中位 {_fmt(stats['low_median'])}，前高电平中位 {_fmt(stats['high_median'])}，"
          f"FALL→触发中位 {_fmt(stats['delay_median'])}")
    print(f"已生成 HTML 报告: {out}")

    if args.csv:
        export_csv(pulses, args.csv)
    return 0


if __name__ == "__main__":
    sys.exit(main())
