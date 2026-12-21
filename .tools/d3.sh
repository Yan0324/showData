echo "=== 是否重启过 ==="
uptime -p; uptime -s
echo
echo "=== 服务启动时间 ==="
for u in gpio-service main-service mosquitto; do echo "$u: $(systemctl show -p ActiveEnterTimestamp --value $u)"; done
echo
echo "=== 图形会话 ==="
pgrep -af 'sway$|sway-kiosk' | head -3
ls /run/user/1000/ | grep -E 'wayland|sway'