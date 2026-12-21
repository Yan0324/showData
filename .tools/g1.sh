echo "=== 5577 端口归属 ==="
sudo -n ss -tlnp 2>/dev/null | grep -E '5577|5571|5578' || ss -tnp 2>/dev/null | grep -E '5577|5571|5578'
echo
echo "=== 到 5577 的已建立连接 ==="
ss -tnp 2>/dev/null | grep 5577 || echo "(无)"
echo
echo "=== GPIOService / WeighSense 进程 ==="
ps -eo pid,ppid,etime,cmd | grep -iE 'GPIOService|WeighSense/showData' | grep -v grep
echo
echo "=== GPIO 服务配置 ==="
find ~/services/PrintControl.Vision.GPIO -maxdepth 3 -name '*.json' 2>/dev/null | head