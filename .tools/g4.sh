echo "=== start.log 最后 30 行(原始) ==="
tail -30 ~/win/weighing-verification/start.log
echo
echo "=== 是否配了自启 ==="
systemctl list-unit-files 2>/dev/null | grep -i weigh || echo "(无 weigh 相关 systemd 单元)"
echo
echo "=== main-service 是否会释放 5570(看它是否也做 REP) ==="
sudo -n true 2>/dev/null && echo "sudo ok" || echo "sudo 需要密码"