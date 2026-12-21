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
echo "DISPLAY=$DISPLAY XAUTHORITY=${XAUTHORITY:-none}"
setsid nohup ./start.sh >/dev/null 2>&1 </dev/null &
sleep 15
echo
echo "=== 进程 ==="
pgrep -af 'WeighSense/showData' | grep -v pgrep || echo "(未运行)"
echo
echo "=== 本次启动日志 ==="
awk '/========== weighsense 2026-12-12 14:2[0-9]/{f=1} f' start.log | grep -avE '^\[$|^\]$|"success"' | tail -25