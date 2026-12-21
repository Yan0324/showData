cd /home/qt/win/weighing-verification/WeighSense
TS=$(date +%Y%m%d-%H%M%S)
cp -p showData.dll "showData.dll.bak-$TS"
mv -f showData.dll.new showData.dll
mkdir -p export
echo "已部署: $(stat -c '%s bytes  %y' showData.dll)"
echo "备份  : showData.dll.bak-$TS"
echo "导出目录: $(pwd)/export"
echo
echo "=== 运行中的进程(仍是旧版本,重启后生效) ==="
pgrep -af 'WeighSense/showData' | grep -v pgrep || echo "(未运行)"