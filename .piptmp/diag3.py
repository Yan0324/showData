import sqlite3, datetime

p = r'D:\develop\ShowData\showData\showData\bin\Debug\net10.0\data\weighsense.db'
c = sqlite3.connect(p)
c.row_factory = sqlite3.Row

prev = None
for m in c.execute("select Id,SessionId,StandardId,MeasuredAt,WeightMg,Status,StableMs,SampleCount from Measurement order by Id"):
    t = datetime.datetime.fromisoformat(m['MeasuredAt'])
    d = (t - prev).total_seconds() if prev else 0
    print(f"s={m['SessionId']:<2} id={m['Id']:<3} {t.strftime('%H:%M:%S.%f')[:-3]} Δ{d:6.2f}s {m['StandardId']} w={m['WeightMg']:>5} st={m['Status']} stable={m['StableMs']} pts={m['SampleCount']}")
    prev = t
