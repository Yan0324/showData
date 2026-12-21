cd /home/qt/win/auto-feeding
echo "=== 今天(12-12)的启动/GPIO 日志 ==="
grep -a '2026-12-12' start.log | grep -aiE 'GPIO|启动订阅|订阅|模块|AutoFeeding' | tail -20
echo
echo "=== 今天日志最后 12 行 ==="
grep -a '2026-12-12' start.log | tail -12
echo
echo "=== 最近一次“已启动订阅”是什么时候 ==="
grep -a '已启动订阅' start.log | tail -3