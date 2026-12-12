# -*- coding: utf-8 -*-
import io
import os

P = os.path.join(os.path.dirname(os.path.abspath(__file__)), "make_diagrams.py")
s = io.open(P, encoding="utf-8").read()

old1 = '("稳定判据", "连续采样波动 ≤ 稳定带宽\\n且持续时间 ≥ 500 ms"),'
new1 = '("稳定判据", "窗口 200 ms 内极差 ≤ 带宽\\n且斜率 ≤ 50 mg/s"),'
if old1 not in s:
    raise SystemExit("card not found")
s = s.replace(old1, new1, 1)

old2 = 'node(1190, 390, "稳定判定", "波动 ≤ 带宽")'
new2 = 'node(1190, 390, "稳定判定", "极差 / 斜率达标")'
if old2 not in s:
    raise SystemExit("node not found")
s = s.replace(old2, new2, 1)

io.open(P, "w", encoding="utf-8").write(s)
print("flow labels patched")
