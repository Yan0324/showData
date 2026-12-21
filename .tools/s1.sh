cd /home/qt/win/weighing-verification/WeighSense
TS=$(date +%Y%m%d-%H%M%S)
cp -p showData.dll "showData.dll.bak-$TS"
mv -f showData.dll.new showData.dll
echo "新 dll: $(stat -c '%s bytes' showData.dll)  备份: showData.dll.bak-$TS"
echo
echo "=== 停止旧进程 ==="
pkill -TERM -f 'weighing-verification/start.sh' 2>/dev/null || true
pkill -TERM -f 'WeighSense/showData' 2>/dev/null || true
for i in 1 2 3 4 5 6 7 8 9 10; do
  pgrep -f 'WeighSense/showData' >/dev/null || break
  sleep 0.5
done
pgrep -af 'WeighSense/showData' || echo "已停止"