echo "=== 文件名/目录含 供料/feed/auto 的 ==="
find /home/qt -maxdepth 3 -iname '*feed*' -o -maxdepth 3 -iname '*供料*' -o -maxdepth 3 -iname '*autofeed*' 2>/dev/null | head -20
echo
echo "=== 文本里含 供料 的文件(限定几个目录) ==="
grep -rIl '供料' /home/qt/services /home/qt/PrinterControlPub /home/qt/win /home/qt/logs /home/qt/run 2>/dev/null | head -20
echo
echo "=== sway 工作区 3 上跑什么 ==="
grep -rInE 'workspace|供料|exec' /home/qt/.config/sway/config 2>/dev/null | head -30