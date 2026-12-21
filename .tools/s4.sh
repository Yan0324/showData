cd /home/qt/win/weighing-verification/WeighSense
TS=$(date +%Y%m%d-%H%M%S)
cp -p showData.dll "showData.dll.bak-$TS"
mv -f showData.dll.new showData.dll
echo "新 dll: $(stat -c '%s bytes' showData.dll)"
pkill -TERM -f 'weighing-verification/start.sh' 2>/dev/null || true
pkill -TERM -f 'WeighSense/showData' 2>/dev/null || true
for i in $(seq 1 15); do pgrep -f 'WeighSense/showData' >/dev/null || break; sleep 1; done
pgrep -f 'WeighSense/showData' >/dev/null && { echo "强制结束"; pkill -KILL -f 'WeighSense/showData'; sleep 2; }
pgrep -af 'WeighSense/showData' || echo "已停止"
echo
cd /home/qt/win/weighing-verification
export XDG_RUNTIME_DIR=/run/user/1000 DISPLAY=:0 XDG_SESSION_TYPE=wayland XDG_CURRENT_DESKTOP=sway
export LC_ALL=zh_CN.UTF-8 AVALONIA_DISABLE_DBUS=1 NO_AT_BRIDGE=1 GSETTINGS_BACKEND=memory
export DCONF_PROFILE=/dev/null DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0
[ -f /home/qt/.Xauthority ] && export XAUTHORITY=/home/qt/.Xauthority
export SWAYSOCK=/run/user/1000/sway-ipc.1000.1274.sock
setsid nohup ./start.sh >/dev/null 2>&1 </dev/null &
sleep 14
echo "=== 进程 ==="
ps -o pid,etime,rss,cmd -p $(pgrep -f 'WeighSense/showData' | head -1) 2>/dev/null || echo "(未运行)"
echo
echo "=== 启动日志 ==="
sed -n "$(grep -an '========== weighsense' start.log | tail -1 | cut -d: -f1),\$p" start.log | grep -avE '^\[$|^\]$|"success"|^  \{$|^  \}$' | tail -14