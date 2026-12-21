echo "=== 程序状态 ==="
if P=$(pgrep -f 'WeighSense/showData' | head -1); then
  echo "运行中 pid=$P 启动于 $(ps -o lstart= -p $P)"
  echo "--- 最近日志 ---"
  tail -5 /home/qt/win/weighing-verification/start.log | grep -avE '^\[$|^\]$|"success"'
else
  echo "(未运行)"
fi