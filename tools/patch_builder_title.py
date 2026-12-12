# -*- coding: utf-8 -*-
import io

P = r"D:\develop\ShowData\showData\tools\build_docx.py"
s = io.open(P, encoding="utf-8").read()

old1 = '    r = p.add_run(meta.get("title", "PLC 称重数据采集与统计分析系统"))\n' \
       '    set_run_font(r, east="黑体", ascii_="Arial", size=26, bold=True, color=NAVY)'
new1 = '    title = meta.get("title", "PLC 称重数据采集与统计分析系统")\n' \
       '    r = p.add_run(title)\n' \
       '    set_run_font(r, east="黑体", ascii_="Arial", size=26 if len(title) <= 16 else 22,\n' \
       '                 bold=True, color=NAVY)'
assert old1 in s
s = s.replace(old1, new1, 1)

old2 = '("文档名称", "PLC 称重数据采集与统计分析系统 系统设计文档")'
new2 = '("文档名称", f"{meta.get(\'title\', \'\')} 系统设计文档")'
assert old2 in s
s = s.replace(old2, new2, 1)

old3 = '"PLC 称重数据采集与统计分析系统 · 系统设计文档"'
new3 = '"袋装食品调料称重数据采集与统计分析系统 · 系统设计文档"'
assert old3 in s
s = s.replace(old3, new3)

io.open(P, "w", encoding="utf-8").write(s)
print("builder patched")
