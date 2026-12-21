LOG=/home/qt/win/weighing-verification/start.log
echo "[watch] 开始监听 GPIO 触发（最长 10 分钟）..."
timeout 600 tail -F -n 0 "$LOG" 2>/dev/null | grep -a --line-buffered -m1 '（SUB）'
rc=$?
if [ "$rc" -ne 0 ]; then
  echo "[watch] 10 分钟内未捕获到 SUB 触发（超时）"
fi
