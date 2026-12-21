cd /home/qt/win/auto-feeding/AutoFeeding
echo "=== 含 GpioInput 的程序集 ==="
grep -la 'GpioInput' *.dll *.exe 2>/dev/null | head
echo
echo "=== 含 gpio/input 的程序集 ==="
grep -la 'gpio/input' *.dll *.exe 2>/dev/null | head
echo
echo "=== 含 SubscriberSocket 的程序集 ==="
grep -la 'SubscriberSocket' *.dll *.exe 2>/dev/null | head
echo
echo "=== QT*/Modules* 程序集 ==="
ls -la QT*.dll 2>/dev/null; ls -la *Module*.dll 2>/dev/null