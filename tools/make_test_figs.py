# -*- coding: utf-8 -*-
"""传感器验证系统的稳定性对比图与测试运行界面原型。"""
import math
import os

from PIL import ImageDraw

from make_diagrams import (S, NAVY, INK, GRAY, BLUE_B, font, new_canvas, finish,
                           rbox, shadow_box, text, line, arrow, label, vtext)
from make_bag_curve import bag_weight

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "docs", "assets")


def fig_stability():
    W, H = 1600, 900
    img = new_canvas(W, H)
    d = ImageDraw.Draw(img)

    text(d, 60, 26, "稳定性随标准重量的变化（默认判据 σ ≤ 0.02 g）", size=32, bold=True, color=NAVY)

    x0, x1, y0, y1 = 140, 1140, 150, 760
    ymax = 0.060
    cats = ["1 g", "2 g", "5 g", "10 g", "20 g", "50 g", "100 g"]
    sig = [0.048, 0.031, 0.018, 0.012, 0.010, 0.009, 0.011]
    step = (x1 - x0) / len(cats)

    for i in range(7):
        y = y1 - i * (y1 - y0) / 6
        d.line([x0 * S, y * S, x1 * S, y * S], fill="#E5E7EB", width=int(1.2 * S))
        text(d, x0 - 14, y, f"{i * 0.01:.2f}", size=20, color=GRAY, anchor="rm")

    limit_y = y1 - 0.02 / ymax * (y1 - y0)
    line(d, [(x0, limit_y), (x1, limit_y)], color="#DC2626", width=3, dash=True)
    label(d, x1 - 230, limit_y - 38, "σ 阈值 0.02 g", size=21, color="#B91C1C")

    for i, (c, v) in enumerate(zip(cats, sig)):
        cx = x0 + step * i + step / 2
        h = v / ymax * (y1 - y0)
        color = "#DC2626" if v > 0.02 else "#1D4ED8"
        d.rounded_rectangle([(cx - 34) * S, (y1 - h) * S, (cx + 34) * S, y1 * S], radius=6 * S, fill=color)
        text(d, cx, y1 - h + 22, f"{v:.3f}", size=20, color="white", anchor="mm")
        text(d, cx, y1 + 16, c, size=21, color="#374151", anchor="ma")

    # 最小稳定重量标注
    idx = 2
    cx = x0 + step * idx + step / 2
    text(d, cx + 60, y1 - 0.018 / 0.060 * (760 - 150) - 96, "最小稳定重量 = 5 g", size=23, bold=True, color="#065F46")
    arrow(d, [(cx + 62, y1 - 0.018 / ymax * (y1 - y0) - 70), (cx + 40, y1 - 0.018 / ymax * (y1 - y0) - 8)],
          color="#065F46", width=2.5, size=10)

    text(d, (x0 + x1) / 2, y1 + 58, "标准重量", size=24, color=INK, anchor="ma")
    vtext(img, 55, (y0 + y1) / 2 + 40, "标准差 σ（g）", size=24, color=INK)

    # 右侧说明
    rbox(d, 1180, 150, 360, 420, fill="#F8FAFC", outline="#CBD5E1", r=14)
    text(d, 1204, 172, "判定说明", size=24, bold=True, color=NAVY)
    text(d, 1204, 214,
         "1 g、2 g 的 σ 超过阈值，\n判定为不稳定；\n\n5 g 起 σ 进入阈值内，\n且偏差在公差内，\n故最小稳定重量为 5 g。",
         size=20, color="#334155", spacing=8)
    text(d, 1204, 470, "阈值、次数、公差", size=18, bold=True, color=GRAY)
    text(d, 1204, 498, "均在配置文件中修改", size=18, color=GRAY)

    finish(img, W, H, "fig-stability.png")


def fig_test():
    W, H = 1200, 760
    img = new_canvas(W, H, "#F4F6FA")
    d = ImageDraw.Draw(img)

    d.rectangle([0, 0, W * S, 56 * S], fill=NAVY)
    text(d, 24, 14, "称重传感器精度验证系统", size=22, bold=True, color="white")
    text(d, 1176, 18, "2026-12-11 10:20", size=15, color="#C9D6EA", anchor="ra")

    d.rectangle([0, 56 * S, W * S, 100 * S], fill="white")
    tabs = ["测试运行", "测量记录", "稳定性分析", "传感器对比", "设置"]
    x = 24
    for i, t in enumerate(tabs):
        w = 20 + len(t) * 15
        if i == 0:
            text(d, x, 68, t, size=16, bold=True, color=NAVY)
            d.rectangle([x * S, 94 * S, (x + w) * S, 97 * S], fill=NAVY)
        else:
            text(d, x, 68, t, size=16, color="#4B5563")
        x += w + 24

    text(d, 24, 110, "测试运行", size=20, bold=True, color=NAVY)
    text(d, 110, 116, "传感器 A · 量程 500 g · 分度值 0.01 g", size=12, color=GRAY)

    # 控制条
    shadow_box(d, 24, 140, 1152, 64)
    text(d, 44, 152, "标准重量", size=12, color=GRAY)
    rbox(d, 44, 170, 190, 26, fill="white", outline="#D1D5DB", r=5, width=1)
    text(d, 54, 176, "100 g 标准砝码", size=12, color="#374151")
    text(d, 260, 152, "本组进度", size=12, color=GRAY)
    text(d, 260, 172, "18 / 30", size=16, bold=True, color=NAVY)
    d.rectangle([260 * S, 190 * S, 620 * S, 194 * S], fill="#E5E7EB")
    d.rectangle([260 * S, 190 * S, (260 + 360 * 18 / 30) * S, 194 * S], fill="#1D4ED8")

    rbox(d, 880, 154, 90, 34, fill="#1D4ED8", outline="#1D4ED8", r=6)
    text(d, 925, 171, "开始", size=13, color="white", anchor="mm")
    rbox(d, 980, 154, 90, 34, fill="white", outline="#D1D5DB", r=6)
    text(d, 1025, 171, "停止", size=13, color="#374151", anchor="mm")
    rbox(d, 1070, 154, 90, 34, fill="white", outline="#D1D5DB", r=6)
    text(d, 1115, 171, "导出", size=13, color="#374151", anchor="mm")

    # 左：当前值与曲线
    shadow_box(d, 24, 220, 720, 300)
    text(d, 44, 234, "当前重量", size=13, color=GRAY)
    text(d, 44, 252, "100.02", size=44, bold=True, color=NAVY)
    text(d, 200, 274, "g", size=16, color=GRAY)
    d.rounded_rectangle([300 * S, 258 * S, 388 * S, 288 * S], radius=14 * S, fill="#DCFCE7")
    text(d, 344, 273, "稳定", size=14, bold=True, color="#166534", anchor="mm")

    cx0, cx1, cy0, cy1 = 80, 720, 320, 486

    def px(t):
        return cx0 + t / 2.5 * (cx1 - cx0)

    def py(w):
        return cy1 - w / 110 * (cy1 - cy0)

    for t in (0, 0.5, 1.0, 1.5, 2.0, 2.5):
        d.line([px(t) * S, cy0 * S, px(t) * S, cy1 * S], fill="#EEF1F6", width=int(1 * S))
        text(d, px(t), cy1 + 6, f"{t:.1f}", size=10, color="#9CA3AF", anchor="ma")
    for w in range(0, 111, 25):
        d.line([cx0 * S, py(w) * S, cx1 * S, py(w) * S], fill="#EEF1F6", width=int(1 * S))
        text(d, cx0 - 6, py(w), str(w), size=10, color="#9CA3AF", anchor="rm")
    line(d, [(px(0), py(100)), (px(2.0), py(100))], color="#2E7D32", width=1.5, dash=True)
    pts = []
    t = 0.0
    while t <= 2.3:
        pts.append((px(t), py(bag_weight(t) + 0.05 * math.sin(t * 60))))
        t += 0.004
    d.line([(p[0] * S, p[1] * S) for p in pts], fill="#1D4ED8", width=int(2.2 * S), joint="curve")
    line(d, [(px(1.4), cy0), (px(1.4), cy1)], color="#F59E0B", width=1.2, dash=True)
    text(d, px(1.4) + 4, cy0 - 14, "记录", size=10, color="#B45309")
    text(d, cx0, cy1 + 22, "本次曲线（20 ms / 96 点）", size=10, color="#9CA3AF")

    # 右：实时统计
    shadow_box(d, 764, 220, 412, 300)
    text(d, 784, 234, "本组统计", size=15, bold=True, color=NAVY)
    stats = [("均值 μ", "100.01 g"), ("标准差 σ", "0.012 g"), ("极差 R", "0.031 g"),
             ("偏差 e", "+0.01 g"), ("有效次数", "18")]
    for i, (k, v) in enumerate(stats):
        y = 268 + i * 32
        text(d, 784, y, k, size=12, color=GRAY)
        text(d, 1156, y, v, size=12, color="#374151", anchor="ra")
    d.line([784 * S, 434 * S, 1156 * S, 434 * S], fill="#EEF1F6", width=int(1 * S))
    text(d, 784, 446, "本组判定", size=12, color=GRAY)
    d.rounded_rectangle([880 * S, 442 * S, 968 * S, 470 * S], radius=12 * S, fill="#DCFCE7")
    text(d, 924, 456, "通过", size=13, bold=True, color="#166534", anchor="mm")
    text(d, 784, 484, "判据：σ ≤ 0.02 g，R ≤ 0.05 g，|e| ≤ 0.20 g", size=10, color="#9CA3AF")

    # 底部最近记录
    shadow_box(d, 24, 536, 1152, 196)
    text(d, 44, 550, "本组最近记录", size=15, bold=True, color=NAVY)
    cols = [44, 190, 330, 470, 640, 820, 970]
    heads = ["时间", "标准重量", "实际重量", "偏差", "稳定时长", "状态"]
    for i, h in enumerate(heads):
        text(d, cols[i], 580, h, size=11, color="#6B7280")
    rows = [("10:19:52", "100.00 g", "100.02 g", "+0.02 g", "0.92 s", "有效"),
            ("10:19:41", "100.00 g", "99.98 g", "−0.02 g", "0.88 s", "有效"),
            ("10:19:30", "100.00 g", "100.01 g", "+0.01 g", "0.95 s", "有效"),
            ("10:19:19", "100.00 g", "100.03 g", "+0.03 g", "0.90 s", "有效")]
    for i, r in enumerate(rows):
        y = 604 + i * 30
        for j, c in enumerate(r):
            text(d, cols[j], y, c, size=11, color="#374151")

    finish(img, W, H, "fig-test.png")


if __name__ == "__main__":
    fig_stability()
    fig_test()
