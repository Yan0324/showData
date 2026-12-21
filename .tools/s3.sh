cd /home/qt/win/weighing-verification
export XDG_RUNTIME_DIR=/run/user/1000
export DISPLAY=:0
export XDG_SESSION_TYPE=wayland
export XDG_CURRENT_DESKTOP=sway
export LC_ALL=zh_CN.UTF-8
export AVALONIA_DISABLE_DBUS=1
export NO_AT_BRIDGE=1
export GSETTINGS_BACKEND=memory
export DCONF_PROFILE=/dev/null
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0
[ -f /home/qt/.Xauthority ] && export XAUTHORITY=/home/qt/.Xauthority
export SWAYSOCK=/run/user/1000/sway-ipc.1000.1274.sock
setsid nohup ./start.sh >/dev/null 2>&1 </dev/null &
sleep 14
echo "=== 进程 ==="
ps -o pid,etime,rss,cmd -p $(pgrep -f 'WeighSense/showData' | head -1) 2>/dev/null || echo "(未运行)"
echo
echo "=== 本次启动日志 ==="
awk '/========== weighsense/{n=NR} END{}' /dev/null 2>/dev/null
sed -n "$(grep -an '========== weighsense' start.log | tail -1 | cut -d: -f1),\$p" start.log | grep -avE '^\[$|^\]$|"success"' | tail -22