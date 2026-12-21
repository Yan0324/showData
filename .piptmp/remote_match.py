#!/usr/bin/env python3
import sqlite3, datetime, re

LOG = '/home/qt/win/weighing-verification/start.log'
raw = open(LOG, 'rb').read().decode('utf-8', 'replace')
pat = re.compile(r'gpio-(\d+)-(\d+)')
ev = []
for l in raw.splitlines():
    if 'GPIO' not in l:
        continue
    m = pat.search(l)
    if not m:
        continue
    t = datetime.datetime.fromtimestamp(int(m.group(1)) / 1000)
    if '触发已受理' in l:
        kind = 'ACC'
    elif '触发忙' in l:
        kind = 'BUSY'
    elif '被忽略' in l:
        kind = 'IGN'
    elif '重复触发' in l:
        kind = 'DUP'
    else:
        kind = 'OTHER'
    ev.append((t, kind, int(m.group(1))))

c = sqlite3.connect('/tmp/wdiag2/weighsense.db')
c.row_factory = sqlite3.Row
recs = [(datetime.datetime.fromisoformat(r['MeasuredAt']).replace(tzinfo=None), r['Id'], r['SessionId'], r['Status'], r['WeightMg'])
        for r in c.execute("select Id,SessionId,MeasuredAt,Status,WeightMg from Measurement order by Id")]

lo = datetime.datetime(2026, 12, 14, 16, 56, 20)
hi = datetime.datetime(2026, 12, 14, 16, 57, 30)
print('== timeline 16:56:20 ~ 16:57:30 (local) ==')
merged = []
for t, k, rawts in ev:
    if lo <= t <= hi:
        merged.append((t, f'{k} trig {t.strftime("%H:%M:%S.%f")[:-3]}'))
for t, rid, sid, st, w in recs:
    if lo <= t <= hi:
        merged.append((t, f'REC  id={rid} s={sid} st={st} w={w} at {t.strftime("%H:%M:%S.%f")[:-3]}'))
for t, text in sorted(merged):
    print(text)

# 每个 accepted 到对应记录（按时间顺序配对）
print('\n== accepted -> record latency (session 2/3) ==')
acc = [t for t, k, _ in ev if k == 'ACC' and t >= datetime.datetime(2026, 12, 14, 16, 48, 0)]
rec_t = [t for t, *_ in recs if t >= datetime.datetime(2026, 12, 14, 16, 48, 0)]
i = 0
for t in acc:
    nxt = [r for r in rec_t if r >= t]
    if nxt:
        d = (min(nxt) - t).total_seconds()
        print(t.strftime('%H:%M:%S.%f')[:-3], '-> +%.2fs' % d)

# 统计每个已受理触发后面是否紧跟 busy/ignored
print('\n== busy in session windows ==')
for t, k, _ in ev:
    if k == 'BUSY' and t >= datetime.datetime(2026, 12, 14, 16, 48, 0):
        print('BUSY', t.strftime('%H:%M:%S.%f')[:-3])
print('\n== ignored in session windows ==')
for t, k, _ in ev:
    if k == 'IGN' and t >= datetime.datetime(2026, 12, 14, 16, 48, 0):
        print('IGN', t.strftime('%H:%M:%S.%f')[:-3])
