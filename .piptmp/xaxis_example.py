# -*- coding: utf-8 -*-
"""按采样间隔标注横轴时间的示意稿（与 CurveChart 的绘制口径一致）。"""
import math
from PIL import Image, ImageDraw, ImageFont

S = 2  # 超采样倍率，最后缩回 1200x360
W, H = 1200 * S, 360 * S
BG = (255, 255, 255)
AXIS = (203, 213, 225)      # #CBD5E1
GRID = (241, 245, 249)      # #F1F5F9
TEXT = (148, 163, 184)      # #94A3B8
TEXT2 = (100, 116, 139)     # #64748B
TARGET = (46, 125, 50)      # #2E7D32
CURVE = (29, 78, 216)       # #1D4ED8

FONT = "C:/Windows/Fonts/msyh.ttc"


def font(px):
    return ImageFont.truetype(FONT, px * S, index=0)


img = Image.new("RGB", (W, H), BG)
d = ImageDraw.Draw(img)

left, right = 70 * S, (W - 40 * S)
top, bottom = 55 * S, 270 * S


def X(t_ms):
    return left + t_ms / 1600.0 * (right - left)


def Y(w_g):
    span = 10.001
    return bottom - w_g / span * (bottom - top)


# 坐标轴
d.line([(left, top), (left, bottom)], fill=AXIS, width=1 * S)
d.line([(left, bottom), (right, bottom)], fill=AXIS, width=1 * S)

# 目标线（虚线）
ty = Y(10.000)
x = left
while x < right:
    d.line([(x, ty), (min(x + 8 * S, right), ty)], fill=TARGET, width=1 * S)
    x += 16 * S
d.text((left + 4 * S, ty - 26 * S), "目标 10.000 g", font=font(11), fill=TARGET)

# 数据：20 ms 一个采样点，0→1600 ms
pts = []
t0 = 545.0
for t in range(0, 1601, 20):
    if t < t0:
        w = 0.009 - 0.004 * (t / t0)
    else:
        w = 9.999 * (1.0 - math.exp(-(t - t0) / 72.0))
    pts.append((t, w))
d.line([(X(t), Y(w)) for t, w in pts], fill=CURVE, width=2 * S, joint="curve")

# 主刻度：每 0.2 s（=10 个采样点）
for i in range(9):
    t = i * 200
    gx = X(t)
    d.line([(gx, top), (gx, bottom)], fill=GRID, width=1 * S)
    d.line([(gx, bottom), (gx, bottom + 6 * S)], fill=AXIS, width=1 * S)
    label = f"{t/1000:.1f}" + (" s" if i == 8 else "")
    tb = d.textbbox((0, 0), label, font=font(10))
    # 末位刻度右对齐，避免超出绘图区
    tx = gx - (tb[2] - tb[0]) if i == 8 else gx - (tb[2] - tb[0]) / 2
    d.text((tx, bottom + 10 * S), label, font=font(10), fill=TEXT2)

# 次刻度：每 20 ms（一个采样节拍）
for t in range(0, 1601, 20):
    if t % 200 == 0:
        continue
    gx = X(t)
    d.line([(gx, bottom + 1 * S), (gx, bottom + 5 * S)], fill=(186, 199, 214), width=1 * S)

# 轴标签
d.text((8 * S, top - 12 * S), "10.0", font=font(10), fill=TEXT)
d.text((left - 16 * S, bottom - 8 * S), "0", font=font(10), fill=TEXT)
title = "时间 (s)"
tb = d.textbbox((0, 0), title, font=font(10))
d.text(((left + right) / 2 - (tb[2] - tb[0]) / 2, bottom + 30 * S), title, font=font(10), fill=TEXT2)

caption = "采样间隔 20 ms  ｜  标注刻度 0.2 s（每 10 个采样点一个）  ｜  细刻度 = 一个采样节拍"
d.text((left, bottom + 52 * S), caption, font=font(10), fill=TEXT)

out = "D:/develop/ShowData/showData/.piptmp/xaxis-example.png"
img.resize((W // S, H // S), Image.LANCZOS).save(out)
print("saved", out)
