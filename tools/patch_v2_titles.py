# -*- coding: utf-8 -*-
import io
import os

BASE = os.path.dirname(os.path.abspath(__file__))

# 1) 架构图标题
P = os.path.join(BASE, "make_diagrams.py")
s = io.open(P, encoding="utf-8").read()
s = s.replace("PLC 称重数据采集与统计分析系统 · 分层架构",
              "称重传感器精度验证与稳定性分析系统 · 分层架构")
io.open(P, "w", encoding="utf-8").write(s)

# 2) 文档图号顺序
P2 = os.path.join(BASE, "..", "docs", "系统设计文档.md")
d = io.open(P2, encoding="utf-8").read()
pairs = [
    ("![图 5-2 单次测量曲线]", "![图 5-1 单次测量曲线]"),
    ("![图 5-1 采集与稳定判定状态机]", "![图 5-2 采集与稳定判定状态机]"),
    ("![图 5-4 测试运行界面]", "![图 5-3 测试运行界面]"),
    ("![图 5-3 不同标准重量下的稳定性对比]", "![图 5-4 不同标准重量下的稳定性对比]"),
    ("稳定性—克重曲线（图 5-3）", "稳定性—克重曲线（图 5-4）"),
]
for old, new in pairs:
    if old not in d:
        raise SystemExit("NOT FOUND md: " + old)
    d = d.replace(old, new, 1)
io.open(P2, "w", encoding="utf-8").write(d)

# 3) 页眉
P3 = os.path.join(BASE, "build_docx.py")
b = io.open(P3, encoding="utf-8").read()
b = b.replace("袋装食品调料称重数据采集与统计分析系统 · 系统设计文档",
              "称重传感器精度验证与稳定性分析系统 · 系统设计文档")
io.open(P3, "w", encoding="utf-8").write(b)
print("patched")
