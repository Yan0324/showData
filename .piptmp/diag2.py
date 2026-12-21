import sqlite3, datetime

p = r'D:\develop\ShowData\showData\showData\bin\Debug\net10.0\data\weighsense.db'
c = sqlite3.connect(p)
c.row_factory = sqlite3.Row

print('== sessions ==')
for s in c.execute("select * from TestSession order by Id"):
    print(dict(s))

print('\n== measurement status counts ==')
for r in c.execute("select Status, count(*) n from Measurement group by Status"):
    print(r['Status'], r['n'])

print('\n== last 2 sessions detail ==')
for sid in [s['Id'] for s in c.execute("select Id from TestSession order by Id desc limit 2")][::-1]:
    print(f'--- session {sid} ---')
    prev = None
    for m in c.execute("select Id,MeasuredAt,WeightMg,DeviationMg,Status,StableMs,SampleCount,PeakMg,MinMg from Measurement where SessionId=? order by Id", (sid,)):
        t = datetime.datetime.fromisoformat(m['MeasuredAt'])
        d = (t - prev).total_seconds() if prev else 0
        print(f"{m['Id']:>3} {t.strftime('%H:%M:%S.%f')[:-3]} Δ{d:6.2f}s w={m['WeightMg']:>6} dev={m['DeviationMg']} st={m['Status']} stable={m['StableMs']} pts={m['SampleCount']} peak={m['PeakMg']} min={m['MinMg']}")
        prev = t
