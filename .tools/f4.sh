echo "=== 是否在运行 ==="
pgrep -af 'AutoFeeding' || echo "(未运行)"
echo
echo "=== 到 5577 的连接(SUB 证据) ==="
ss -tnp 2>/dev/null | grep 5577 || echo "(无)"
echo
echo "=== cs 目录是什么 ==="
ls -la /home/qt/win/auto-feeding/AutoFeeding/cs 2>/dev/null | head
echo
echo "=== 哪个 DLL 含 gpioInput/5577 ==="
for f in /home/qt/win/auto-feeding/AutoFeeding/*.dll; do
  if grep -qa 'gpioInput' "$f" 2>/dev/null; then echo "HIT gpioInput: $(basename $f)"; fi
  if grep -qa '5577' "$f" 2>/dev/null; then echo "HIT 5577     : $(basename $f)"; fi
done