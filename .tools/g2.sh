echo "=== WeighSense 是否还在跑 ==="
ps -eo pid,etime,cmd | grep -iE 'WeighSense|showData' | grep -v grep || echo ">>> WeighSense 未运行 <<<"
echo
echo "=== 5570 端口(REP 上游)归属 ==="
sudo -n ss -tlnp 2>/dev/null | grep 5570 || echo "5570 无监听"
echo
echo "=== start.log 结尾 60 行 ==="
tail -6 ~/win/weighing-verification/start.log
echo
echo "=== 最近一次退出/异常 ==="
grep -inE 'shutting down|Unhandled|FATAL|Address already in use|EADDRINUSE|绑定|bind' ~/win/weighing-verification/start.log | tail -10