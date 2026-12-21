cd /home/qt/win/auto-feeding/AutoFeeding
echo "=== AutoFeeding 里的订阅 API 字符串 ==="
strings -a QT.IndustrialCP.AutoFeeding.dll 2>/dev/null | grep -aE 'SubscribeToAnyTopic|Subscribe|TryReceiveFrame|ReceiveFrameString|ReceiveMultipart|Connect' | sort -u
echo
echo "=== 是否有 pyzmq 可做旁路抓包 ==="
python3 -c "import zmq; print('pyzmq', zmq.__version__)" 2>&1 | head -3