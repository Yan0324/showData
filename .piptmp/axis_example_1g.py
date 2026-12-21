# -*- coding: utf-8 -*-
"""按采样间隔标注横轴 + 每 1 g 一格标注纵轴的示意稿（与 CurveChart 的绘制口径一致）。"""
import math
from PIL import Image, ImageDraw, ImageFont

S = 2  # 超采样倍率，最后缩回 1200x360
W, H = 1200 * S, 360 * S
BG = (255, 255, 255)
AXIS = (203, 213, 225)      # #CBD5E1
GRID = (241, 245, 249)      # #F1F5F9
MINOR = (186, 199, 214)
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

MAX_W = 10.001   # = max(峰值, 目标)，与 CurveChart 口径一致
MAX_T = 1600     # 本次测量跨度（ms）


def X(t_ms):
    return left + t_ms / MAX_T * (right - left)


def Y(w_g):
    return bottom - w_g / MAX_W * (bottom - top)


# 纵轴主刻度：每 1 g 一格
y_ticks = [float(i) for i in range(0, math.floor(MAX_W) + 1)]
for v in y_ticks[1:]:
    gy = Y(v)
    # 与目标线重合的那一格不画灰线，留给绿色虚线
    if abs(gy - Y(10.000)) > 2 * S:
        d.line([(left, gy), (right, gy)], fill=GRID, width=1 * S)
    d.line([(left - 4 * S, gy), (left, gy)], fill=AXIS, width=1 * S)

# 横轴主刻度：每 0.2 s（=10 个采样点）
x_ticks = [i * 200 for i in range(0, 9)]
for t in x_ticks:
    d.line([(X(t), top), (X(t), bottom)], fill=GRID, width=1 * S)
    d.line([(X(t), bottom), (X(t), bottom + 6 * S)], fill=AXIS, width=1 * S)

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
for t in range(0, MAX_T + 1, 20):
    if t < t0:
        w = 0.009 - 0.004 * (t / t0)
    else:
        w = 9.999 * (1.0 - math.exp(-(t - t0) / 72.0))
    pts.append((t, w))
d.line([(X(t), Y(w)) for t, w in pts], fill=CURVE, width=2 * S, joint="curve")

# 横轴次刻度：每 20 ms（一个采样节拍）
for t in range(0, MAX_T + 1, 20):
    if t % 200 == 0:
        continue
    gx = X(t)
    d.line([(gx, bottom + 1 * S), (gx, bottom + 6 * S)], fill=(170, 185, 203), width=1 * S)

# 纵轴数字：右对齐，末位带单位
for i, v in enumerate(y_ticks):
    label = f"{int(v)} g" if i == len(y_ticks) - 1 else f"{int(v)}"
    tb = d.textbbox((0, 0), label, font=font(10))
    d.text((left - 8 * S - (tb[2] - tb[0]), Y(v) - (tb[3] - tb[1]) / 2 - 1 * S),
           label, font=font(10), fill=TEXT2)

# 横轴数字：末位右对齐，其余居中
for i, t in enumerate(x_ticks):
    label = f"{t/1000:.1f}" + (" s" if i == len(x_ticks) - 1 else "")
    tb = d.textbbox((0, 0), label, font=font(10))
    tx = X(t) - (tb[2] - tb[0]) if i == len(x_ticks) - 1 else X(t) - (tb[2] - tb[0]) / 2
    d.text((tx, bottom + 10 * S), label, font=font(10), fill=TEXT2)

title = "时间 (s)"
tb = d.textbbox((0, 0), title, font=font(10))
d.text(((left + right) / 2 - (tb[2] - tb[0]) / 2, bottom + 30 * S), title, font=font(10), fill=TEXT2)

caption = "横轴：采样间隔 20 ms，每 0.2 s 标注（10 个采样点）  ｜  纵轴：每 1 g 一格"
d.text((left, bottom + 52 * S), caption, font=font(10), fill=TEXT)

out = "D:/develop/ShowData/showData/.piptmp/axis-example-1g.png"
img.resize((W // S, H // S), Image.LANCZOS).save(out)
print("saved", out)
