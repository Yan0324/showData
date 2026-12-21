echo "=== 触发前后完整上下文 ==="
grep -av '^\[$|^\]$|"success"' /home/qt/win/weighing-verification/start.log | grep -aE 'GPIO|Measurement|测量|记录|等待|采集' | tail -15
echo
echo "=== 是否出现重复触发(去重生效?) ==="
grep -ac 'gpio-1797056840356-48' /home/qt/win/weighing-verification/start.log
echo "（上面是同一 request_id 在日志中出现的次数；SUB 受理应只有 1 条）"
echo
echo "=== 数据库记录数 ==="
python3 -c "
import sqlite3
c=sqlite3.connect('/home/qt/win/weighing-verification/WeighSense/data/weighsense.db')
for t in ('measurements','sessions'):
    try: print(t, c.execute('select count(*) from '+t).fetchone()[0])
    except Exception as e: print(t,'-',e)
" 2>&1