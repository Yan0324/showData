#!/usr/bin/env python3
import re, datetime, collections

LOG = '/home/qt/win/weighing-verification/start.log'
raw = open(LOG, 'rb').read().decode('utf-8', 'replace')
lines = raw.splitlines()
print('lines', len(lines), 'bytes', len(raw))

# 1) 各种日志级别/异常数量
print('== log levels ==')
cnt = collections.Counter(l.split(':')[0].strip() for l in lines if l and not l.startswith(' ') and ':' in l[:10])
print(cnt)
print('== 采集失败 ==', raw.count('采集失败'))
print('== 连续称重被停止 ==', raw.count('连续称重被停止'))
print('== 连续称重运行失败 ==', raw.count('连续称重运行失败'))

# 2) GPIO 触发事件时间线（request_id 里带毫秒时间戳）
pat = re.compile(r'gpio-(\d+)-(\d+)')
ev = []
for l in lines:
    if 'GPIO' not in l:
        continue
    m = pat.search(l)
    if not m:
        continue
    ts = int(m.group(1))
    t = datetime.datetime.fromtimestamp(ts / 1000)
    if '触发已受理' in l:
        kind = 'accepted'
    elif '触发忙' in l:
        kind = 'busy'
    elif '被忽略' in l:
        kind = 'ignored'
    elif '重复触发' in l:
        kind = 'dup'
    else:
        kind = 'other'
    ev.append((t, kind, l))

print('== total events ==', len(ev), collections.Counter(k for _, k, _ in ev))
if ev:
    print('first', ev[0][0], 'last', ev[-1][0])

# 3) 按分钟统计
print('== per minute (accepted/busy/ignored) ==')
buckets = collections.defaultdict(collections.Counter)
for t, k, _ in ev:
    buckets[t.strftime('%H:%M')][k] += 1
for k in sorted(buckets):
    b = buckets[k]
    print(k, dict(b))

# 4) 触发周期分布
acc = [t for t, k, _ in ev if k == 'accepted']
gaps = sorted(round((acc[i] - acc[i - 1]).total_seconds(), 2) for i in range(1, len(acc)))
print('== accepted gap distribution ==')
print('n', len(gaps), 'min', gaps[0] if gaps else None, 'max', gaps[-1] if gaps else None)
print('common', collections.Counter(round(g) for g in gaps).most_common(8))

# 5) 错误行
print('== warnings/errors ==')
for l in lines:
    if l.startswith('warn:') or l.startswith('fail:') or l.startswith('crit:'):
        print(l[:200])
