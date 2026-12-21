import sqlite3, os, datetime

p = r'D:\develop\ShowData\showData\showData\bin\Debug\net10.0\data\weighsense.db'
print('size', os.path.getsize(p), 'mtime', datetime.datetime.fromtimestamp(os.path.getmtime(p)))
c = sqlite3.connect(p)
c.row_factory = sqlite3.Row
tables = [r[0] for r in c.execute("select name from sqlite_master where type='table'")]
print('tables', tables)
for t in tables:
    sql = c.execute("select sql from sqlite_master where name=?", (t,)).fetchone()[0]
    print('---', t, '---')
    print(sql)
for t in tables:
    n = c.execute(f'select count(*) from {t}').fetchone()[0]
    print(t, 'rows', n)
