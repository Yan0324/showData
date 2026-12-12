# -*- coding: utf-8 -*-
import io
import os

BASE = os.path.dirname(os.path.abspath(__file__))

P = os.path.join(BASE, "make_test_figs.py")
s = io.open(P, encoding="utf-8").read()

pairs = [
    ('text(d, px(1.4) + 4, cy0 + 4, "记录", size=10, color="#B45309")',
     'text(d, px(1.4) + 4, cy0 - 14, "记录", size=10, color="#B45309")'),
    ('text(d, cx, y1 - h - 24, f"{v:.3f}", size=20, color="#374151", anchor="mm")',
     'text(d, cx, y1 - h + 22, f"{v:.3f}", size=20, color="white", anchor="mm")'),
    ('text(d, cx + 90, y0 + 10, "最小稳定重量 = 5 g", size=24, bold=True, color="#065F46")',
     'text(d, cx + 60, y1 - 0.018 / 0.060 * (760 - 150) - 96, "最小稳定重量 = 5 g", size=23, bold=True, color="#065F46")'),
    ('arrow(d, [(cx + 90, y0 + 60), (cx + 6, y1 - 0.018 / ymax * (y1 - y0) - 20)],',
     'arrow(d, [(cx + 62, y1 - 0.018 / ymax * (y1 - y0) - 70), (cx + 40, y1 - 0.018 / ymax * (y1 - y0) - 8)],'),
]
for old, new in pairs:
    if old not in s:
        raise SystemExit("NOT FOUND test: " + old[:60])
    s = s.replace(old, new, 1)
io.open(P, "w", encoding="utf-8").write(s)

P2 = os.path.join(BASE, "make_bag_curve.py")
t = io.open(P2, encoding="utf-8").read()
t = t.replace("目标重量 100.0 g", "标准重量 100.0 g")
t = t.replace('"目标 100.0"', '"标准 100.0"')
t = t.replace("目标 100.0", "标准 100.0")
io.open(P2, "w", encoding="utf-8").write(t)
print("labels patched")
