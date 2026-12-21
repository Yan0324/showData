cd /home/qt/win/weighing-verification/WeighSense
TS=$(date +%Y%m%d-%H%M%S)
cp -p showData.dll "showData.dll.bak-$TS"
cp -p standards.json "standards.json.bak-$TS"
echo "备份: showData.dll.bak-$TS  standards.json.bak-$TS"
# 原子替换（运行中的进程继续用旧 inode，不受影响）
mv -f showData.dll.new showData.dll
echo "新 dll: $(stat -c '%s bytes  %y' showData.dll)"
# 在 maxMeasureMs 之后插入 measureTimeoutMs
if ! grep -q '"measureTimeoutMs"' standards.json; then
  sed -i '/^    "maxMeasureMs": 5000,$/a\    "measureTimeoutMs": 8000,' standards.json
fi
echo
echo "=== 校验 JSON 合法性 + 新判据 ==="
python3 -c "
import json
d=json.load(open('standards.json'))
print('JSON OK, criteria:')
for k,v in d['criteria'].items(): print(' ', k, '=', v)
"