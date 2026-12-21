cd /home/qt/win/auto-feeding/AutoFeeding
D=QT.IndustrialCP.AutoFeeding.dll
echo "=== 套接字 API 与事件模型标识符 ==="
strings -a "$D" 2>/dev/null | grep -aE '^(Connect|Bind|Subscribe|ReceiveReady|ReceiveFrameString|SubscriberSocket|Poller|GpioInputEvent|GpioInputConfiguration|IGpioInputSubscriber|OnGpioInput|PinName|Endpoint|Topic)$' | sort -u
echo
echo "=== GpioInputEvent 的字段 ==="
strings -a "$D" 2>/dev/null | grep -aE 'RequestId|PinLine|PinName|Value|Timestamp|Topic' | sort -u | head -20