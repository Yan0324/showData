echo "=== 等待退出 ==="
for i in $(seq 1 20); do
  if ! pgrep -f 'WeighSense/showData' >/dev/null; then echo "已退出"; break; fi
  sleep 1
done
if pgrep -f 'WeighSense/showData' >/dev/null; then
  echo "仍在运行，发送 KILL"
  pkill -KILL -f 'WeighSense/showData' 2>/dev/null || true
  sleep 2
fi
pgrep -af 'WeighSense/showData' || echo "确认已停止"
echo
echo "=== 顺便看启动壳是否还在 ==="
pgrep -af 'weighing-verification/start.sh' || echo "启动壳已退出"