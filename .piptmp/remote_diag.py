#!/usr/bin/env python3
import sqlite3, datetime, os, sys
p = '/tmp/wdiag/weighsense.db'
c = sqlite3.connect(p)
c.row_factory = sqlite3.Row
print('db mtime', datetime.datetime.fromtimestamp(os.path.getmtime(p)))
print('== sessions ==')
for s in c.execute("select Id,StandardId,StartedAt,EndedAt,CompletedCount,Passed,MeanMg,StdMg,RangeMg,BiasMg from TestSession order by Id"):
    print(dict(s))
print('== status counts ==')
for r in c.execute("select Status, count(*) n from Measurement group by Status"):
    print(dict(r))
print('== total ==', c.execute("select count(*) from Measurement").fetchone()[0])
print('== per-session status ==')
for r in c.execute("select SessionId, Status, count(*) n from Measurement group by SessionId, Status order by SessionId, Status"):
    print(dict(r))
last = [s['Id'] for s in c.execute("select Id from TestSession order by Id desc limit 2")][::-1]
print('== detail of last sessions', last, '==')
for sid in last:
    prev = None
    print(f'--- session {sid} ---')
    for m in c.execute("select Id,MeasuredAt,WeightMg,DeviationMg,Status,StableMs,SampleCount,PeakMg,MinMg,QualityFlags from Measurement where SessionId=? order by Id", (sid,)):
        t = datetime.datetime.fromisoformat(m['MeasuredAt'])
        d = (t - prev).total_seconds() if prev else 0
        print(f"{m['Id']:>4} {t.strftime('%H:%M:%S.%f')[:-3]} d={d:6.2f} w={m['WeightMg']:>6} dev={m['DeviationMg']} st={m['Status']} stable={m['StableMs']} pts={m['SampleCount']} peak={m['PeakMg']} min={m['MinMg']} qf={m['QualityFlags']}")
        prev = t
