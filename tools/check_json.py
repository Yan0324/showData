# -*- coding: utf-8 -*-
import io
import json
import re

s = io.open(r"D:\develop\ShowData\showData\docs\系统设计文档.md", encoding="utf-8").read()
blocks = re.findall(r"```json\n(.*?)\n```", s, re.S)
print("blocks", len(blocks))
for b in blocks:
    json.loads(b)
print("JSON OK")
