echo "=== 到 5577 的 ZMQ 连接(SUB) ==="
ss -tnp 2>/dev/null | grep 5577 || echo "(无)"
echo
echo "=== 进程稳定性 ==="
ps -o pid,etime,rss,cmd -p $(pgrep -f 'WeighSense/showData' | head -1) 2>/dev/null
echo
echo "=== 最近日志 ==="
tail -6 /home/qt/win/weighing-verification/start.log | grep -avE '^\[$|^\]$|"success"'