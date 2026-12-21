echo "=== auto-feeding 目录 ==="
ls -la /home/qt/win/auto-feeding/
echo
echo "=== readme.txt ==="
cat /home/qt/win/auto-feeding/readme.txt
echo
echo "=== Modules ==="
ls -la /home/qt/win/auto-feeding/AutoFeeding/Modules/ 2>/dev/null
echo
echo "=== 顶层文件 ==="
ls -la /home/qt/win/auto-feeding/AutoFeeding/ | head -30