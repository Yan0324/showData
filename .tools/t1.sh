echo "=== 服务器 standards.json 判据 ==="
cat /home/qt/win/weighing-verification/WeighSense/standards.json 2>/dev/null | head -40
echo
echo "=== 服务器 appsettings 传感器超时相关 ==="
grep -aE 'readTimeoutMs|pollIntervalMs|baudRate|startAddress|registerCount' /home/qt/win/weighing-verification/WeighSense/appsettings.json