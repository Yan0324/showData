L=/home/qt/win/auto-feeding/start.log
echo "=== 日志里 [GPIO] 相关(最近 25 条) ==="
grep -aiE '\[GPIO\]|GPIO endpoint|gpioInput|5577|GPIO 订阅|GPIO 监听' "$L" | tail -25
echo
echo "=== 订阅/连接成败 ==="
grep -aiE '订阅|Subscri|连接失败|Connect' "$L" | tail -15