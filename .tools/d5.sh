cd /home/qt/win/weighing-verification
echo "=== 新 dll 已就位 ==="
ls -la WeighSense/showData.dll
echo
export XDG_RUNTIME_DIR=/run/user/1000
export WAYLAND_DISPLAY=wayland-1
export DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/1000/bus
export SWAYSOCK=/run/user/1000/sway-ipc.1000.1274.sock
setsid nohup ./start.sh >/dev/null 2>&1 </dev/null &
echo "launcher pid=$!"
sleep 12
echo
echo "=== 进程 ==="
pgrep -af 'WeighSense/showData|start.sh' | grep -v pgrep
echo
echo "=== 本次启动日志 ==="
tail -30 start.log