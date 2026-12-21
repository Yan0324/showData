echo "=== 5570 当前监听(不用 sudo) ==="
ss -tlnp 2>/dev/null | grep 5570 || echo "5570 无监听"
echo
echo "=== GPIO 服务的触发上游端点 ==="
grep -nE 'trigger_request_endpoint|input_event_publish|bind|connect' ~/services/PrintControl.Vision.GPIO/build/config.json | head -20
echo
echo "=== WeighSense 是否已停 ==="
pgrep -af 'WeighSense' || echo "未运行"
echo
echo "=== start.sh 如何启动 ==="
grep -nE 'showData|nohup|&$|exit' ~/win/weighing-verification/start.sh | head -20