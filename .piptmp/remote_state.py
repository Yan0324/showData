#!/usr/bin/env python3
import sqlite3, datetime, os, subprocess, glob, re

print('server time', datetime.datetime.now().isoformat())
print('== processes ==')
subprocess.run("ps -ef | grep -E 'showData|weighing|main-service|auto-feeding|Trigger|modbus' | grep -v grep", shell=True)
print('== tty devices ==')
subprocess.run("ls -l /dev/ttyUSB* /dev/ttyACM* 2>/dev/null; for d in /dev/ttyUSB*; do echo $d; fuser -v $d 2>&1; done", shell=True)

# 最新 DB 快照到 /tmp/wdiag2
os.makedirs('/tmp/wdiag2', exist_ok=True)
for f in glob.glob('/home/qt/win/weighing-verification/WeighSense/data/weighsense.db*'):
    subprocess.run(['cp', f, '/tmp/wdiag2/'])
print('== db mtime ==', datetime.datetime.fromtimestamp(os.path.getmtime('/tmp/wdiag2/weighsense.db')))
c = sqlite3.connect('/tmp/wdiag2/weighsense.db')
c.row_factory = sqlite3.Row
print('== sessions ==')
for s in c.execute("select Id,StandardId,StartedAt,EndedAt,CompletedCount,Passed,MeanMg,StdMg,RangeMg,BiasMg from TestSession order by Id"):
    print(dict(s))
print('== status counts ==')
for r in c.execute("select Status, count(*) n from Measurement group by Status"):
    print(dict(r))
print('== valid records count ==', c.execute("select count(*) from Measurement where Status=0").fetchone()[0])
print('== per session ==')
for r in c.execute("select SessionId, Status, count(*) n from Measurement group by SessionId, Status order by SessionId, Status"):
    print(dict(r))

# 最近 40 条记录
print('== latest 40 ==')
for m in c.execute("select Id,SessionId,MeasuredAt,WeightMg,DeviationMg,Status,StableMs,SampleCount,PeakMg,MinMg from Measurement order by Id desc limit 40"):
    print(m['SessionId'], m['Id'], m['MeasuredAt'][11:23], m['WeightMg'], m['Status'], 'stable', m['StableMs'], 'pts', m['SampleCount'], 'peak', m['PeakMg'], 'min', m['MinMg'])

# 日志分段：按 start.sh 的会话头切分
raw = open('/home/qt/win/weighing-verification/start.log', 'rb').read().decode('utf-8', 'replace')
parts = re.split(r'========== weighsense ([^=]+) ==========', raw)
print('== log sections ==', len(parts)//2)
for i in range(len(parts)//2):
    head = parts[1 + 2*i].strip()
    body = parts[2 + 2*i]
    print(head,
          'accepted', body.count('已受理'),
          'busy', body.count('触发忙'),
          'ignored', body.count('被忽略'),
          '采集失败', body.count('采集失败'))
