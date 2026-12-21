cd /home/qt/win/auto-feeding/AutoFeeding
D=QT.IndustrialCP.AutoFeeding.dll
echo "=== 类型/方法名(UTF-8 元数据) ==="
strings -a "$D" 2>/dev/null | grep -iE 'gpio|trigger|subscriber|feeding.*(start|stop|run)' | sort -u | head -40
echo
echo "=== 中文字符串(UTF-16 用户串) ==="
strings -a -el "$D" 2>/dev/null | grep -E '触发|供料|GPIO' | sort -u | head -40