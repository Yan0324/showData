# -*- coding: utf-8 -*-
"""按袋装调料场景（100 g、约 2 s 节拍）重绘曲线图与详情原型。"""
import math
import os

from PIL import Image, ImageDraw

from make_diagrams import (S, NAVY, INK, GRAY, ORANGE_B, BLUE_B, font, new_canvas,
                           finish, rbox, shadow_box, text, line, arrow, label, vtext)

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "docs", "assets")


def bag_weight(t, target=100.0, zeta=0.85, wn=10.0):
    if t < 0.15:
        return 0.0
    if t > 2.0:
        return max(0.0, target * (1 - (t - 2.0) / 0.25))
    tr = t - 0.15
    wd = wn * math.sqrt(1 - zeta * zeta)
    e = math.exp(-zeta * wn * tr)
    v = target * (1 - e * (math.cos(wd * tr) + (zeta * wn / wd) * math.sin(wd * tr)))
    return max(0.0, v)


def fig_bag_curve():
    W, H = 1600, 900
    img = new_canvas(W, H)
    d = ImageDraw.Draw(img)

    x0, x1, y0, y1 = 150, 1530, 90, 760
    xmax, ymax = 2.5, 110.0

    def px(t):
        return x0 + t / xmax * (x1 - x0)

    def py(w):
        return y1 - w / ymax * (y1 - y0)

    d.rectangle([x0 * S, py(102) * S, x1 * S, py(98) * S], fill="#E8F5E9")
    d.rectangle([px(1.4) * S, y0 * S, px(2.0) * S, y1 * S], fill="#F7F9FD")

    for i in range(6):
        t = i * 0.5
        d.line([px(t) * S, y0 * S, px(t) * S, y1 * S], fill="#E5E7EB", width=int(1.2 * S))
        text(d, px(t), y1 + 14, f"{t:.1f}", size=24, color=GRAY, anchor="ma")
    for w in range(0, 111, 20):
        d.line([x0 * S, py(w) * S, x1 * S, py(w) * S], fill="#E5E7EB", width=int(1.2 * S))
        text(d, x0 - 12, py(w), str(w), size=24, color=GRAY, anchor="rm")

    line(d, [(px(0), py(100)), (px(2.0), py(100))], color="#2E7D32", width=2, dash=True)
    text(d, x0 + 12, py(105.5), "标准重量 100.0 g", size=22, color="#2E7D32")

    pts = []
    t = 0.0
    while t <= 2.4:
        pts.append((px(t), py(bag_weight(t) + 0.05 * math.sin(t * 60))))
        t += 0.002
    d.line([(p[0] * S, p[1] * S) for p in pts], fill="#1D4ED8", width=int(3.2 * S), joint="curve")

    peak_t = 0.15 + math.pi / (10 * math.sqrt(1 - 0.85 ** 2))
    peak_w = bag_weight(peak_t)
    t90 = next(tt for tt in [i * 0.002 for i in range(1200)] if bag_weight(tt) >= 90)

    y_arrow = 106
    d.line([px(0.15) * S, py(y_arrow) * S, px(t90) * S, py(y_arrow) * S], fill="#7C3AED", width=int(2 * S))
    for xx, sgn in ((px(0.15), 1), (px(t90), -1)):
        d.polygon([(xx * S, py(y_arrow) * S),
                   ((xx + sgn * 12) * S, (py(y_arrow) + 6) * S),
                   ((xx + sgn * 12) * S, (py(y_arrow) - 6) * S)], fill="#7C3AED")
    label(d, (px(0.15) + px(t90)) / 2 - 90, py(y_arrow) - 40, "上升时间 0.35 s", size=23, color="#6D28D9")

    line(d, [(px(1.4), y0), (px(1.4), y1)], color="#F59E0B", width=2, dash=True)
    text(d, px(1.4) + 10, y0 + 14, "稳定判定 / 记录", size=22, color="#B45309")

    text(d, px(0.15) + 24, py(14), "起称 t₀\n（预触发 500 ms）", size=23, color=NAVY, bold=True)
    arrow(d, [(px(0.15) + 120, py(14) + 6), (px(0.18), py(3))], color=NAVY, width=2, size=9)

    text(d, px(peak_t) + 26, py(peak_w) - 96, f"峰值 {peak_w:.1f} g\n超调 {peak_w - 100:.1f} g",
         size=23, color="#B91C1C", bold=True)
    arrow(d, [(px(peak_t) + 20, py(peak_w) - 42), (px(peak_t) + 2, py(peak_w) - 6)],
          color="#B91C1C", width=2, size=9)

    label(d, px(1.65) - 70, py(96) + 12, "稳定段  σ = 0.08 g", size=22, color="#1D4ED8")
    d.line([px(1.4) * S, py(96) * S, px(2.0) * S, py(96) * S], fill="#1D4ED8", width=int(2 * S))

    text(d, px(1.95), py(8), "下料", size=23, color=GRAY, bold=True)
    arrow(d, [(px(2.0) + 20, py(10)), (px(2.1), py(2))], color=GRAY, width=2, size=9)

    text(d, (x0 + x1) / 2, y1 + 48, "时间（s）", size=26, color=INK, anchor="ma")
    vtext(img, 50, (y0 + y1) / 2 + 40, "重量（g）", size=26, color=INK)

    lx, ly = x0 + 10, 22
    rbox(d, lx - 10, ly - 14, 540, 50, fill="white", outline="#E5E7EB", width=1, r=8)
    d.line([(lx + 8) * S, (ly + 12) * S, (lx + 48) * S, (ly + 12) * S], fill="#1D4ED8", width=int(3 * S))
    text(d, lx + 58, ly + 1, "重量曲线", size=22, color=INK)
    line(d, [(lx + 190, ly + 12), (lx + 230, ly + 12)], color="#2E7D32", width=2, dash=True)
    text(d, lx + 244, ly + 1, "标准重量", size=22, color=INK)
    d.rectangle([(lx + 330) * S, (ly + 2) * S, (lx + 370) * S, (ly + 22) * S], fill="#E8F5E9")
    text(d, lx + 388, ly + 1, "公差带", size=22, color=INK)

    finish(img, W, H, "fig-curve.png")


def fig_bag_detail():
    W, H = 1200, 760
    img = new_canvas(W, H, "#F4F6FA")
    d = ImageDraw.Draw(img)

    d.rectangle([0, 0, W * S, 56 * S], fill=NAVY)
    text(d, 24, 14, "袋装调料称重数据统计系统", size=22, bold=True, color="white")
    text(d, 1176, 18, "2026-12-10 10:20", size=15, color="#C9D6EA", anchor="ra")

    d.rectangle([0, 56 * S, W * S, 100 * S], fill="white")
    tabs = ["看板", "称重记录", "统计分析", "报表", "设置"]
    x = 24
    for i, t in enumerate(tabs):
        w = 20 + len(t) * 15
        if i == 1:
            text(d, x, 68, t, size=17, bold=True, color=NAVY)
            d.rectangle([x * S, 94 * S, (x + w) * S, 97 * S], fill=NAVY)
        else:
            text(d, x, 68, t, size=17, color="#4B5563")
        x += w + 26

    text(d, 24, 112, "称重记录详情", size=20, bold=True, color=NAVY)
    text(d, 160, 118, "#20261210-128604  ·  8# 工位", size=13, color=GRAY)

    for i, (t, v, u) in enumerate([("实际重量", "100.2", "g"), ("峰值", "100.8", "g"),
                                   ("上升时间", "0.35", "s"), ("稳定时间", "0.90", "s")]):
        x = 24 + i * 288
        shadow_box(d, x, 146, 272, 76)
        text(d, x + 16, 158, t, size=13, color=GRAY)
        text(d, x + 16, 180, v, size=26, bold=True, color=NAVY)
        tw = d.textlength(v, font=font(26, True)) / S
        text(d, x + 22 + tw, 192, u, size=13, color=GRAY)

    shadow_box(d, 24, 238, 760, 306)
    text(d, 44, 252, "重量曲线", size=16, bold=True, color=NAVY)
    text(d, 120, 256, "采样间隔 20 ms · 共 96 点 · 时长 1.9 s", size=12, color=GRAY)

    cx0, cx1, cy0, cy1 = 96, 756, 290, 500
    xmax, ymax = 2.5, 110

    def px(t):
        return cx0 + t / xmax * (cx1 - cx0)

    def py(w):
        return cy1 - w / ymax * (cy1 - cy0)

    d.rectangle([cx0 * S, py(102) * S, cx1 * S, py(98) * S], fill="#E8F5E9")
    d.rectangle([px(1.4) * S, cy0 * S, px(2.0) * S, cy1 * S], fill="#F7F9FD")
    for i in range(6):
        t = i * 0.5
        d.line([px(t) * S, cy0 * S, px(t) * S, cy1 * S], fill="#EEF1F6", width=int(1 * S))
        text(d, px(t), cy1 + 8, f"{t:.1f}", size=11, color="#9CA3AF", anchor="ma")
    for w in range(0, 111, 25):
        d.line([cx0 * S, py(w) * S, cx1 * S, py(w) * S], fill="#EEF1F6", width=int(1 * S))
        text(d, cx0 - 8, py(w), str(w), size=11, color="#9CA3AF", anchor="rm")

    line(d, [(px(0), py(100)), (px(2.0), py(100))], color="#2E7D32", width=1.5, dash=True)
    pts = []
    t = 0.0
    while t <= 2.3:
        pts.append((px(t), py(bag_weight(t) + 0.05 * math.sin(t * 60))))
        t += 0.004
    d.line([(p[0] * S, p[1] * S) for p in pts], fill="#1D4ED8", width=int(2.4 * S), joint="curve")
    line(d, [(px(1.4), cy0), (px(1.4), cy1)], color="#F59E0B", width=1.5, dash=True)
    text(d, px(1.4) + 6, cy0 + 8, "记录", size=11, color="#B45309")
    text(d, px(0.55), py(107.0), "峰值 100.8", size=11, color="#B91C1C")
    text(d, px(1.55), py(94.5), "标准 100.0", size=11, color="#2E7D32")
    text(d, (cx0 + cx1) / 2, cy1 + 26, "时间（s）", size=11, color=GRAY, anchor="ma")

    shadow_box(d, 800, 238, 376, 306)
    text(d, 820, 252, "记录信息", size=16, bold=True, color=NAVY)
    info = [("称重时间", "2026-12-10 10:19:52"), ("产品", "调料 A · 100 g"),
            ("工位", "8#"), ("批次", "B20261210-03"), ("操作员", "张伟")]
    for i, (k, v) in enumerate(info):
        y = 286 + i * 30
        text(d, 820, y, k, size=12, color=GRAY)
        text(d, 1060, y, v, size=12, color="#374151")
    d.line([820 * S, 440 * S, 1156 * S, 440 * S], fill="#EEF1F6", width=int(1 * S))
    text(d, 820, 452, "过程指标", size=14, bold=True, color=NAVY)
    metrics = [("超调量", "0.8 g"), ("稳定段标准差", "0.08 g"), ("采样点数", "96")]
    for i, (k, v) in enumerate(metrics):
        y = 482 + i * 24
        text(d, 820, y, k, size=12, color=GRAY)
        text(d, 1156, y, v, size=12, color="#374151", anchor="ra")

    shadow_box(d, 24, 556, 760, 180)
    text(d, 44, 570, "同工位最近 5 袋曲线对比", size=16, bold=True, color=NAVY)
    ox0, ox1, oy0, oy1 = 64, 740, 600, 706

    def opx(t):
        return ox0 + t / 2.5 * (ox1 - ox0)

    def opy(w):
        return oy1 - w / 110 * (oy1 - oy0)

    for t in (0, 0.5, 1.0, 1.5, 2.0):
        d.line([opx(t) * S, oy0 * S, opx(t) * S, oy1 * S], fill="#EEF1F6", width=int(1 * S))
        text(d, opx(t), oy1 + 4, f"{t:.1f}", size=9, color="#9CA3AF", anchor="ma")
    for zeta, wn, color_ in [(0.85, 10.0, "#93C5FD"), (0.80, 9.5, "#60A5FA"),
                             (0.90, 10.5, "#BFDBFE"), (0.82, 9.8, "#3B82F6"),
                             (0.88, 10.2, "#2563EB")]:
        pp = []
        t = 0.0
        while t <= 2.0:
            pp.append((opx(t), opy(bag_weight(t, zeta=zeta, wn=wn))))
            t += 0.01
        d.line([(p[0] * S, p[1] * S) for p in pp], fill=color_, width=int(1.4 * S))
    line(d, [(ox0, opy(100)), (ox1, opy(100))], color="#2E7D32", width=1.2, dash=True)
    text(d, ox0, oy1 + 16, "时间（s）", size=9, color="#9CA3AF")

    shadow_box(d, 800, 556, 376, 180)
    text(d, 820, 570, "质量标记与操作", size=16, bold=True, color=NAVY)
    for i, (label_, fill, fg) in enumerate([("有效", "#DCFCE7", "#166534"),
                                            ("曲线完整", "#DBEAFE", "#1E40AF")]):
        x = 820 + i * 96
        d.rounded_rectangle([x * S, 598 * S, (x + 84) * S, 620 * S], radius=10 * S, fill=fill)
        text(d, x + 42, 609, label_, size=11, color=fg, anchor="mm")
    for i, (t, primary) in enumerate([("导出 CSV", False), ("打印", False), ("作废", True)]):
        x = 820 + i * 118
        rbox(d, x, 650, 106, 34, fill="white", outline="#EF4444" if primary else "#D1D5DB", r=6, width=1)
        text(d, x + 53, 667, t, size=12, color="#B91C1C" if primary else "#374151", anchor="mm")
    text(d, 820, 700, "备注：曲线用于过程追溯，不可编辑。", size=10, color="#9CA3AF")

    finish(img, W, H, "fig-detail.png")


if __name__ == "__main__":
    fig_bag_curve()
    fig_bag_detail()
