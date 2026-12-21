#!/usr/bin/env python3
import re, datetime

raw = open('/home/qt/win/weighing-verification/start.log', 'rb').read().decode('utf-8', 'replace')
parts = re.split(r'========== weighsense ([^=]+) ==========', raw)
print('sections:', len(parts) // 2)
for i in range(max(0, len(parts) // 2 - 12), len(parts) // 2):
    head = parts[1 + 2 * i].strip()
    body = parts[2 + 2 * i]
    print(f"{head:21s} acc={body.count('已受理'):3d} busy={body.count('触发忙'):2d} ign={body.count('被忽略'):3d} "
          f"readfail={body.count('采集失败'):4d} timeout={body.count('读取超时'):4d} denied={body.count('denied'):3d} "
          f"repfail={body.count('REP 绑定失败'):2d}")

# 最后一段里非触发类的重要行
last = parts[-1]
print('== last section non-trigger info lines (first 15) ==')
n = 0
for l in last.splitlines():
    if l.startswith('info:') and 'GPIO' not in l and '采集' not in l:
        print(l[:160]); n += 1
        if n >= 15: break
print('== last section warn count ==', last.count('warn:'))
