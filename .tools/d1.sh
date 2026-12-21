echo "=== runtime 目录 ==="
ls -la /run/user/1000/ 2>/dev/null | head -15
echo
echo "=== sway 会话 ==="
pgrep -af 'sway$' | head -3
echo "SWAYSOCK(进程环境):"
for p in $(pgrep -x sway); do tr '\0' '\n' < /proc/$p/environ 2>/dev/null | grep -E '^(SWAYSOCK|WAYLAND_DISPLAY|XDG_RUNTIME_DIR)='; done
echo
echo "=== 自动供料进程的显示环境 ==="
tr '\0' '\n' < /proc/157249/environ 2>/dev/null | grep -E '^(DISPLAY|WAYLAND_DISPLAY|XDG_RUNTIME_DIR|SWAYSOCK)=' 