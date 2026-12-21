cd /home/qt/win/auto-feeding
echo "=== 2026-11-05 11:25~11:36 的时间线 ==="
awk '/^2026-11-05 11:2[5-9]|^2026-11-05 11:3[0-6]/' start.log | grep -avE '\[DBG\]' | head -40