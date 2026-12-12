# -*- coding: utf-8 -*-
import io
import os

BASE = os.path.dirname(os.path.abspath(__file__))

# 曲线图例
P = os.path.join(BASE, "make_bag_curve.py")
s = io.open(P, encoding="utf-8").read()
s = s.replace('text(d, lx + 244, ly + 1, "目标值", size=22, color=INK)',
              'text(d, lx + 244, ly + 1, "标准重量", size=22, color=INK)')
io.open(P, "w", encoding="utf-8").write(s)

# 封面副标题
P2 = os.path.join(BASE, "build_docx.py")
b = io.open(P2, encoding="utf-8").read()
b = b.replace("数 据 采 集 · 统 计 分 析 · 全 程 追 溯", "精 度 验 证 · 稳 定 性 分 析 · 全 程 追 溯")
io.open(P2, "w", encoding="utf-8").write(b)

# 文档：配置单位说明 + 第 7 章表号
P3 = os.path.join(BASE, "..", "docs", "系统设计文档.md")
d = io.open(P3, encoding="utf-8").read()

old = "校验规则：id 唯一；nominalG > 0；toleranceG ≥ 0；repeatCount 在 1—999；至少保留一个启用项。"
new = ("配置文件以 **g** 为单位（便于人工编辑），加载时统一换算为 **mg** 存储与计算；"
       "界面显示仍按 g 保留三位小数。\n\n"
       "校验规则：id 唯一；nominalG > 0；toleranceG ≥ 0；repeatCount 在 1—999；至少保留一个启用项。")
if old not in d:
    raise SystemExit("config note anchor not found")
d = d.replace(old, new, 1)

d = d.replace("表 7-2　验收标准", "@@T73@@", 1)
d = d.replace("表 7-1　关键测试用例", "表 7-2　关键测试用例", 1)
d = d.replace("@@T73@@", "表 7-3　验收标准", 1)

anchor = "## 7.1 测试策略\n\n"
if anchor not in d:
    raise SystemExit("7.1 anchor not found")
d = d.replace(anchor, anchor + "表 7-1　测试策略\n\n", 1)

io.open(P3, "w", encoding="utf-8").write(d)
print("patched")
