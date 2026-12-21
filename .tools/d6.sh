echo "=== 历次启动头(display 一列) ==="
grep -a '^display=' /home/qt/win/weighing-verification/start.log | sort | uniq -c
echo
echo "=== Xwayland / kiosk 进程 ==="
pgrep -af 'Xwayland|kiosk-start' | head -5
echo
echo "=== kiosk-start.sh 里的环境 ==="
grep -nE 'DISPLAY|WAYLAND|XDG_RUNTIME|export' /usr/local/bin/kiosk-start.sh 2>/dev/null | head -20
echo
echo "=== 当前 X socket ==="
ls -la /tmp/.X11-unix/ 2>/dev/null